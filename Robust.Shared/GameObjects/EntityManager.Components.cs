using System;
using System.Buffers;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using Arch.LowLevel.Jagged;
using JetBrains.Annotations;
using Robust.Shared.GameStates;
using Robust.Shared.Log;
using Robust.Shared.Physics.Components;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.Shared.Utility;
#if EXCEPTION_TOLERANCE
using Robust.Shared.Exceptions;
#endif

namespace Robust.Shared.GameObjects
{
    public partial class EntityManager
    {
        [IoC.Dependency] private IComponentFactory _componentFactory = default!;

#if EXCEPTION_TOLERANCE
        [IoC.Dependency] private readonly IRuntimeLog _runtimeLog = default!;
#endif

        public IComponentFactory ComponentFactory => _componentFactory;

        private const int TypeCapacity = 32;
        private const int ComponentCollectionCapacity = 1024;
        private const int EntityCapacity = 1024;
        private const int NetComponentCapacity = 8;
        private const int DenseBucketSize = 256;

        private FrozenDictionary<Type, Dictionary<EntityUid, IComponent>> _entTraitDict
            = FrozenDictionary<Type, Dictionary<EntityUid, IComponent>>.Empty;

        private Dictionary<EntityUid, IComponent>[] _entTraitArray
            = Array.Empty<Dictionary<EntityUid, IComponent>>();

        private SparseJaggedArray<IComponent>[] _entTraitJaggedArray = Array.Empty<SparseJaggedArray<IComponent>>();

        private readonly HashSet<IComponent> _deleteSet = new(TypeCapacity);


        /// <summary>
        /// Dense storage index for each <see cref="CompIdx"/>.
        /// </summary>
        private int[] _denseIndexByComp = [];

        /// <inheritdoc />
        public event Action<AddedComponentEventArgs>? ComponentAdded;

        /// <inheritdoc />
        public event Action<RemovedComponentEventArgs>? ComponentRemoved;

        public void InitializeComponents()
        {
            if (Initialized)
                throw new InvalidOperationException("Already initialized.");

            FillComponentDict();
            _componentFactory.ComponentsAdded += OnComponentsAdded;
        }

        /// <summary>
        ///     Instantly clears all components from the manager. This will NOT shut them down gracefully.
        ///     Any entities relying on existing components will be broken.
        /// </summary>
        public void ClearComponents()
        {
            _deleteSet.Clear();
            foreach (var dict in _entTraitDict.Values)
            {
                dict.Clear();
            }

            foreach (var array in _entTraitJaggedArray)
            {
                array.Clear();
            }
        }

        private void SetDenseIndex(CompIdx idx, int denseIndex)
        {
            var old = _denseIndexByComp.Length;
            if (old <= idx.Value)
            {
                Array.Resize(ref _denseIndexByComp, Math.Max(idx.Value + 1, old * 2));
                _denseIndexByComp.AsSpan(old).Fill(-1);
            }

            _denseIndexByComp[idx.Value] = denseIndex;
        }

        /// <summary>
        /// Gets the dense storage index for a component type, or -1 if it isn't stored densely.
        /// </summary>
        internal int GetDenseIndex(CompIdx idx)
        {
            return (uint) idx.Value < (uint) _denseIndexByComp.Length ? _denseIndexByComp[idx.Value] : -1;
        }

        private void RegisterComponents(IEnumerable<ComponentRegistration> components)
        {
            var traitDict = _entTraitDict.ToDictionary();
            foreach (var reg in components)
            {
                var dict = new Dictionary<EntityUid, IComponent>();
                traitDict.Add(reg.Type, dict);
                CompIdx.AssignArray(ref _entTraitArray, reg.Idx, dict);

                if (!reg.Dense)
                    continue;

                var type = typeof(DenseComponent<>).MakeGenericType(reg.Type);
                var field = type.GetField(nameof(DenseComponent<>.Index), BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null);
                if (field is not int denseIndex)
                    throw new UnreachableException($"Couldn't get index for archetypal component type {reg.Type}");

                SetDenseIndex(reg.Idx, denseIndex);

                var newSize = denseIndex + 1;
                if (_entTraitJaggedArray.Length <= newSize)
                    Array.Resize(ref _entTraitJaggedArray, newSize);

                foreach (ref var array in _entTraitJaggedArray.AsSpan())
                {
                    // ReSharper disable once NullCoalescingConditionIsAlwaysNotNullAccordingToAPIContract
                    array ??= new SparseJaggedArray<IComponent>(DenseBucketSize);
                }
            }
            _entTraitDict = traitDict.ToFrozenDictionary();
        }

        private void OnComponentsAdded(ComponentRegistration[] components)
        {
            RegisterComponents(components);
        }

        #region Component Management

        /// <inheritdoc />
        public int Count<T>() where T : IComponent
        {
            var dict = _entTraitDict[typeof(T)];
            return dict.Count;
        }

        /// <inheritdoc />
        public int Count(Type component)
        {
            DebugTools.Assert(component.IsAssignableTo(typeof(IComponent)));
            var dict = _entTraitDict[component];
            return dict.Count;
        }

        [Obsolete("Use InitializeEntity")]
        public void InitializeComponents(EntityUid uid, MetaDataComponent? metadata = null)
        {
            DebugTools.AssertOwner(uid, metadata);
            metadata ??= MetaQuery.GetComponent(uid);
            DebugTools.Assert(metadata.EntityLifeStage == EntityLifeStage.PreInit);
            SetLifeStage(metadata, EntityLifeStage.Initializing);

            // Initialize() can modify the collection of components. Copy them.
            FixedArray32<IComponent?> compsFixed = default;
            var comps = CopyComponents(uid, compsFixed.AsSpan, out var types, out var rented);
            try
            {
                for (var i = 0; i < comps.Length; i++)
                {
                    if (comps[i] is {LifeStage: ComponentLifeStage.Added} comp)
                        LifeInitialize(uid, comp, types[i]);
                }
            }
            finally
            {
                ReturnComponents(rented);
            }

#if DEBUG
            // Second integrity check in case of.
            foreach (var t in GetComponentsSnapshot(uid))
            {
                if (!t.Deleted && !t.Initialized)
                {
                    DebugTools.Assert(
                        $"Component {t.GetType()} was not initialized at the end of {nameof(InitializeComponents)}.");
                }
            }

#endif
            DebugTools.Assert(metadata.EntityLifeStage == EntityLifeStage.Initializing);
            SetLifeStage(metadata, EntityLifeStage.Initialized);
        }

        [Obsolete("Use StartEntity")]
        public void StartComponents(EntityUid uid)
        {
            // Startup() can modify _components
            // This code can only handle additions to the list. Is there a better way? Probably not.
            FixedArray32<IComponent?> compsFixed = default;
            var comps = CopyComponents(uid, compsFixed.AsSpan, out var types, out var rented);

            try
            {
                for (var i = 0; i < comps.Length; i++)
                {
                    if (comps[i] is { LifeStage: ComponentLifeStage.Initialized } comp)
                        LifeStartup(uid, comp, types[i]);
                }
            }
            finally
            {
                ReturnComponents(rented);
            }
        }

        /// <inheritdoc />
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void AddComponents(EntityUid target, EntityPrototype prototype, bool removeExisting = true)
        {
            AddComponents(target, prototype.Components, removeExisting);
        }

        /// <inheritdoc />
        public void AddComponents(EntityUid target, ComponentRegistry registry, bool removeExisting = true)
        {
            if (registry.Count == 0)
                return;

            var metadata = MetaQuery.GetComponent(target);

            foreach (var (name, entry) in registry)
            {
                var reg = _componentFactory.GetRegistration(name);

                if (removeExisting)
                {
                    var comp = _componentFactory.GetComponent(reg);
                    _serManager.CopyTo(entry.Component, ref comp, notNullableOverride: true);
                    AddComponentInternal(target, comp, reg, overwrite: true, metadata: metadata);
                }
                else
                {
                    if (HasComponent(target, reg))
                    {
                        continue;
                    }

                    var comp = _componentFactory.GetComponent(reg);
                    _serManager.CopyTo(entry.Component, ref comp, notNullableOverride: true);
                    AddComponentInternal(target, comp, reg, overwrite: false, metadata: metadata);
                }
            }
        }

        /// <inheritdoc />
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void RemoveComponents(EntityUid target, EntityPrototype prototype)
        {
            RemoveComponents(target, prototype.Components);
        }

        /// <inheritdoc />
        public void RemoveComponents(EntityUid target, ComponentRegistry registry)
        {
            if (registry.Count == 0)
                return;

            var metadata = MetaQuery.GetComponent(target);

            foreach (var entry in registry.Values)
            {
                RemoveComponent(target, entry.Component.GetType(), metadata);
            }
        }

        public IComponent AddComponent(EntityUid uid, ushort netId, MetaDataComponent? meta = null)
        {
            var newComponent = _componentFactory.GetComponent(netId);
            AddComponent(uid, newComponent, metadata: meta);
            return newComponent;
        }

        public T AddComponent<T>(EntityUid uid) where T : IComponent, new()
        {
            var newComponent = _componentFactory.GetComponent<T>();
            AddComponent(uid, newComponent);
            return newComponent;
        }

        public readonly struct CompInitializeHandle<T> : IDisposable
            where T : IComponent
        {
            private readonly IEntityManager _entMan;
            private readonly EntityUid _owner;
            public readonly CompIdx CompType;
            public readonly T Comp;

            public CompInitializeHandle(IEntityManager entityManager, EntityUid owner, T comp, CompIdx compType)
            {
                _entMan = entityManager;
                _owner = owner;
                Comp = comp;
                CompType = compType;
            }

            public void Dispose()
            {
                var metadata = _entMan.GetComponent<MetaDataComponent>(_owner);

                if (!metadata.EntityInitialized && !metadata.EntityInitializing)
                    return;

                if (!Comp.Initialized)
                    ((EntityManager) _entMan).LifeInitialize(_owner, Comp, CompType);

                if (metadata.EntityInitialized && !Comp.Running)
                    ((EntityManager) _entMan).LifeStartup(_owner, Comp, CompType);
            }

            public static implicit operator T(CompInitializeHandle<T> handle)
            {
                return handle.Comp;
            }
        }

        public void AddComponent(
            EntityUid uid,
            EntityPrototype.ComponentRegistryEntry entry,
            bool overwrite = false,
            MetaDataComponent? metadata = null)
        {
            var copy = _componentFactory.GetComponent(entry);
            AddComponent(uid, copy, overwrite, metadata);
        }

        /// <inheritdoc />
        public void AddComponent<T>(EntityUid uid, T component, bool overwrite = false, MetaDataComponent? metadata = null) where T : IComponent
        {
            if (!MetaQuery.Resolve(uid, ref metadata, false))
                throw new ArgumentException($"Entity {uid} is not valid.", nameof(uid));

            if (component == null)
                throw new ArgumentNullException(nameof(component));

#pragma warning disable CS0618 // Type or member is obsolete
            if (component.Owner == default)
            {
                component.Owner = uid;
            }
            else if (component.Owner != uid)
            {
                throw new InvalidOperationException("Component is not owned by entity.");
            }
#pragma warning restore CS0618 // Type or member is obsolete

            AddComponentInternal(uid, component, overwrite, false, metadata);
        }

        /// <summary>
        /// Adds a new component when its registration is already known. The component's owner must already be set.
        /// </summary>
        internal void AddComponentFromPlan(
            EntityUid uid,
            IComponent component,
            ComponentRegistration reg,
            MetaDataComponent metadata,
            int archetype = NoArchetype)
        {
#pragma warning disable CS0618 // Type or member is obsolete
            DebugTools.Assert(component.Owner == uid);
#pragma warning restore CS0618 // Type or member is obsolete
            AddComponentInternal(uid, component, reg, false, false, metadata, archetype);
        }

        private void AddComponentInternal<T>(
            EntityUid uid,
            T component,
            ComponentRegistration compReg,
            bool overwrite = false,
            MetaDataComponent? metadata = null) where T : IComponent
        {
            if (!MetaQuery.Resolve(uid, ref metadata, false))
                throw new ArgumentException($"Entity {uid} is not valid.", nameof(uid));

            DebugTools.Assert(component.Owner == default);
            component.Owner = uid;

            AddComponentInternal(uid, component, compReg, overwrite, skipInit: false, metadata);
        }

        private void AddComponentInternal<T>(EntityUid uid, T component, bool overwrite, bool skipInit, MetaDataComponent? metadata) where T : IComponent
        {
            if (!MetaQuery.ResolveInternal(uid, ref metadata, false))
                throw new ArgumentException($"Entity {uid} is not valid.", nameof(uid));

            // get interface aliases for mapping
            var reg = _componentFactory.GetRegistration(component);
            AddComponentInternal(uid, component, reg, overwrite, skipInit, metadata);
        }

        private void AddComponentInternal<T>(
            EntityUid uid,
            T component,
            ComponentRegistration reg,
            bool overwrite,
            bool skipInit,
            MetaDataComponent metadata,
            int archetype = NoArchetype) where T : IComponent
        {
            ThreadCheck();

            // We can't use typeof(T) here in case T is just Component
            DebugTools.Assert(component is MetaDataComponent ||
                              (metadata ?? MetaQuery.GetComponent(uid)).EntityLifeStage < EntityLifeStage.Terminating,
                $"Attempted to add a {component.GetType().Name} component to an entity ({ToPrettyString(uid)}) while it is terminating");

            // Check that there is no existing component.
            var type = reg.Idx;
            var dict = _entTraitArray[type.Value];
            DebugTools.Assert(dict != null);

            // Code block to restrict access to ref comp.
            {
                ref var comp = ref CollectionsMarshal.GetValueRefOrAddDefault(dict, uid, out var exists);
                if (exists)
                {
                    if (!overwrite && !comp!.Deleted)
                    {
                        throw new InvalidOperationException(
                            $"Component reference type {reg.Name} already occupied by {comp}");
                    }

                    // This will invalidate the comp ref as it removes the key from the dictionary.
                    // This is inefficient, but component overriding rarely ever happens.
                    RemoveComponentImmediate(uid, comp!, type, false, metadata);
                    dict.Add(uid, component);
                }
                else
                {
                    comp = component;
                }
            }

            // Use the registration rather than T, as T may just be IComponent (prototype / map loading).
            var denseIndex = GetDenseIndex(reg.Idx);
            if (denseIndex >= 0)
            {
                var array = _entTraitJaggedArray[denseIndex];
                array.EnsureCapacity(uid.Id);
                array.Add(uid.Id, component);
            }


            // add the component to the netId grid
            if (reg.NetID != null && component.NetSyncEnabled)
            {
                // the main comp grid keeps this in sync
                var netId = reg.NetID.Value;
                metadata ??= MetaQuery.GetComponentInternal(uid);
                metadata.NetComponents.Add(netId, component);
            }

            if (component is IComponentDelta delta)
            {
                var curTick = _gameTiming.CurTick;
                delta.LastUnclassifiedDirty = curTick;
                delta.LastModifiedFields = new GameTick[reg.NetworkedFields.Length];
                DebugTools.Assert(
                    delta.LastModifiedFields.Length == reg.NetworkedFields.Length,
                    $"Component {reg.Name} has {delta.LastModifiedFields.Length} modified field slots, expected {reg.NetworkedFields.Length}.");
                Array.Fill(delta.LastModifiedFields, curTick);
            }

            component.Networked = reg.Networked;

            var eventArgs = new AddedComponentEventArgs(new ComponentEventArgs(component, uid), reg);

            // Set a known archetype before anything else can add components.
            if (archetype != NoArchetype)
            {
                DebugTools.Assert(GetArchetype(GetArchetypeIndex(uid)).AddEdges.TryGetValue(reg.Idx.Value, out var next) && next == archetype);
                _entArchetypes[uid.Id] = archetype;
            }

            ComponentAdded?.Invoke(eventArgs);

            if (archetype == NoArchetype)
                EventBusInternal.OnComponentAdded(eventArgs);

            LifeAddToEntity(uid, component, reg.Idx);

            if (skipInit)
                return;

            metadata ??= MetaQuery.GetComponentInternal(uid);

            if (!metadata.EntityInitialized && !metadata.EntityInitializing)
                return;

            if (component.Networked)
                DirtyEntity(uid, metadata);

            LifeInitialize(uid, component, reg.Idx);

            if (metadata.EntityInitialized)
                LifeStartup(uid, component, reg.Idx);

            if (metadata.EntityLifeStage >= EntityLifeStage.MapInitialized)
                EventBusInternal.RaiseComponentEvent(uid, component, reg.Idx, MapInitEventInstance);
        }

        /// <inheritdoc />
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool RemoveComponent<T>(EntityUid uid, MetaDataComponent? meta = null) where T : IComponent
        {
            if (!TryGetComponent(uid, out T? comp))
                return false;

            RemoveComponentImmediate(uid, comp, CompIdx.Index<T>(), false, meta);
            return true;
        }

        /// <inheritdoc />
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool RemoveComponent(EntityUid uid, Type type, MetaDataComponent? meta = null)
        {
            if (!TryGetComponent(uid, type, out var comp))
                return false;

            RemoveComponentImmediate(uid, comp, _componentFactory.GetIndex(type), false, meta);
            return true;
        }

        /// <inheritdoc />
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool RemoveComponent(EntityUid uid, ushort netId, MetaDataComponent? meta = null)
        {
            if (!MetaQuery.Resolve(uid, ref meta))
                return false;

            if (!TryGetComponent(uid, netId, out var comp, meta))
                return false;

            var idx = _componentFactory.GetIndex(comp.GetType());
            RemoveComponentImmediate(uid, comp, idx, false, meta);
            return true;
        }

        /// <inheritdoc />
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void RemoveComponent(EntityUid uid, IComponent component, MetaDataComponent? meta = null)
        {
            var idx = _componentFactory.GetIndex(component.GetType());
            RemoveComponentImmediate(uid, component, idx, false, meta);
        }

        /// <inheritdoc />
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool RemoveComponentDeferred<T>(EntityUid uid)
        {
            return RemoveComponentDeferred(uid, typeof(T));
        }

        /// <inheritdoc />
        public bool RemoveComponentDeferred(EntityUid uid, Type type)
        {
            if (!TryGetComponent(uid, type, out var comp))
                return false;

            RemoveComponentDeferred(comp, uid, false, null);
            return true;
        }

        /// <inheritdoc />
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool RemoveComponentDeferred(EntityUid uid, ushort netId, MetaDataComponent? meta = null)
        {
            if (!MetaQuery.Resolve(uid, ref meta))
                return false;

            if (!TryGetComponent(uid, netId, out var comp, meta))
                return false;

            RemoveComponentDeferred(comp, uid, false, meta);
            return true;
        }

        /// <inheritdoc />
        public void RemoveComponentDeferred(EntityUid owner, IComponent component)
        {
            RemoveComponentDeferred(component, owner, false, null);
        }

        /// <inheritdoc />
        public void RemoveComponentDeferred(EntityUid owner, Component component)
        {
            RemoveComponentDeferred(component, owner, false, null);
        }

        /// <summary>
        /// Returns whether a component is being removed or is queued for deferred removal.
        /// </summary>
        internal bool IsComponentPendingRemoval(IComponent component)
        {
            return component.LifeStage >= ComponentLifeStage.Stopping || _deleteSet.Contains(component);
        }

        private static IEnumerable<IComponent> InSafeOrder(IEnumerable<IComponent> comps, bool forCreation = false)
        {
            static int Sequence(IComponent x)
                => x switch
                {
                    MetaDataComponent _ => 0,
                    TransformComponent _ => 1,
                    PhysicsComponent _ => 2,
                    _ => int.MaxValue
                };

            return forCreation
                ? comps.OrderBy(Sequence)
                : comps.OrderByDescending(Sequence);
        }

        /// <inheritdoc />
        public void RemoveComponents(EntityUid uid, MetaDataComponent? meta = null)
        {
            if (!MetaQuery.Resolve(uid, ref meta))
                return;

            // Reverse CompIdx order.
            FixedArray32<IComponent?> compsFixed = default;
            var comps = CopyComponents(uid, compsFixed.AsSpan, out var types, out var rented);
            try
            {
                for (var i = comps.Length - 1; i >= 0; i--)
                {
                    if (comps[i] is not { } comp)
                        continue;

                    RemoveComponentImmediate(uid, comp, types[i], false, meta);
                }
            }
            finally
            {
                ReturnComponents(rented);
            }
        }

        /// <inheritdoc />
        public void DisposeComponents(EntityUid uid, MetaDataComponent? meta = null)
        {
            if (!MetaQuery.Resolve(uid, ref meta))
                return;

            // Reverse CompIdx order.
            FixedArray32<IComponent?> compsFixed = default;
            var comps = CopyComponents(uid, compsFixed.AsSpan, out var types, out var rented);
            try
            {
                for (var i = comps.Length - 1; i >= 0; i--)
                {
                    if (comps[i] is not { } comp)
                        continue;

                    try
                    {
                        RemoveComponentImmediate(uid, comp, types[i], true, meta);
                    }
                    catch (Exception)
                    {
                        _sawmill.Error($"Caught exception while trying to remove component {_componentFactory.GetComponentName(comp.GetType())} from entity '{ToPrettyString(uid)}'");
                    }
                }
            }
            finally
            {
                ReturnComponents(rented);
            }

        }

        private void RemoveComponentDeferred(
            IComponent component,
            EntityUid uid,
            bool terminating,
            MetaDataComponent? meta)
        {
            if (component == null)
                throw new ArgumentNullException(nameof(component));

#pragma warning disable CS0618 // Type or member is obsolete
            if (component.Owner != uid)
#pragma warning restore CS0618 // Type or member is obsolete
                throw new InvalidOperationException("Component is not owned by entity.");

            if (component.Deleted)
                return;

#if EXCEPTION_TOLERANCE
            try
            {
#endif
            // these two components are required on all entities and cannot be removed normally.
            if (!terminating && component is TransformComponent or MetaDataComponent)
            {
                DebugTools.Assert("Tried to remove a protected component.");
                return;
            }

            if (!_deleteSet.Add(component))
            {
                // Already deferring deletion
                DebugTools.Assert(component.LifeStage >= ComponentLifeStage.Stopped);
                return;
            }

            DebugTools.Assert(component.LifeStage >= ComponentLifeStage.Added);

            if (component.LifeStage is >= ComponentLifeStage.Initialized and < ComponentLifeStage.Stopping)
            {
                meta ??= MetaQuery.GetComponentInternal(uid);
                LifeShutdown(uid, component, meta, _componentFactory.GetIndex(component.GetType()));
            }
            else if (component.LifeStage == ComponentLifeStage.Added)
            {
                // The component was added, but never initialized or started. It's kinda weird to add and then
                // immediately defer-remove a component, but oh well. Let's just set the life stage directly and not
                // raise shutdown events? The removal events will still get called later.
                // This is also what LifeShutdown() would also do, albeit behind a DebugAssert.
                component.LifeStage = ComponentLifeStage.Stopped;
            }
#if EXCEPTION_TOLERANCE
            }
            catch (Exception e)
            {
                _sawmill.Error($"Caught exception while queuing deferred component removal. Entity={ToPrettyString(component.Owner)}, type={component.GetType()}");
                _runtimeLog.LogException(e, nameof(RemoveComponentDeferred));
            }
#endif
        }

        private void ThrowPreAddRemovalException(EntityUid target, IComponent component)
        {
            throw new InvalidOperationException(
                $"Removing a component, {component.GetType()} before it has been added is probably not what you wanted to do. Target entity was {ToPrettyString(target)}.");
        }

        private void RemoveComponentImmediate(
            EntityUid uid,
            IComponent component,
            CompIdx idx,
            bool terminating,
            MetaDataComponent? meta)
        {
            ThreadCheck();
            DebugTools.AssertOwner(uid, component);

            if (component.LifeStage == ComponentLifeStage.PreAdd)
            {
                ThrowPreAddRemovalException(uid, component);
            }

            if (component.Deleted)
            {
                _sawmill.Warning($"Deleting an already deleted component. Entity: {ToPrettyString(uid)}, Component: {_componentFactory.GetComponentName(component.GetType())}.");
                return;
            }

            // these two components are required on all entities and cannot be removed.
            if (!terminating && component is TransformComponent or MetaDataComponent)
            {
                DebugTools.Assert("Tried to remove a protected component.");
                return;
            }

            if (!MetaQuery.ResolveInternal(uid, ref meta))
            {
                return;
            }

#if EXCEPTION_TOLERANCE
            try
            {
#endif
            if (component.Running)
                LifeShutdown(uid, component, meta, idx);

            if (component.LifeStage != ComponentLifeStage.PreAdd)
                LifeRemoveFromEntity(uid, component, idx); // Sets delete

#if EXCEPTION_TOLERANCE
            }
            catch (Exception e)
            {
                _sawmill.Error($"Caught exception during immediate component removal. Entity={ToPrettyString(component.Owner)}, type={component.GetType()}");
                _runtimeLog.LogException(e, nameof(RemoveComponentImmediate));
            }
#endif
            DeleteComponent(uid, component, idx, terminating, meta);
        }

        /// <inheritdoc />
        public void CullRemovedComponents()
        {
            foreach (var component in InSafeOrder(_deleteSet))
            {
                if (component.Deleted)
                    continue;
                var uid = component.Owner;
                var idx = _componentFactory.GetIndex(component.GetType());
                var meta = MetaQuery.GetComponent(uid);

#if EXCEPTION_TOLERANCE
            try
            {
#endif
                // The component may have been restarted sometime after removal was deferred.
                if (component.Running)
                {
                    // TODO add options to cancel deferred deletion?
                    _sawmill.Warning($"Found a running component while culling deferred deletions, owner={ToPrettyString(uid)}, type={component.GetType()}");
                    LifeShutdown(uid, component, meta, idx);
                }

                if (component.LifeStage != ComponentLifeStage.PreAdd)
                    LifeRemoveFromEntity(uid, component, idx);

#if EXCEPTION_TOLERANCE
            }
            catch (Exception e)
            {
                _sawmill.Error($"Caught exception  while processing deferred component removal. Entity={ToPrettyString(component.Owner)}, type={component.GetType()}");
                _runtimeLog.LogException(e, nameof(CullRemovedComponents));
            }
#endif
                DeleteComponent(uid, component, idx, false, meta);
            }

            _deleteSet.Clear();
        }

        private void DeleteComponent(
            EntityUid entityUid,
            IComponent component,
            CompIdx idx,
            bool terminating,
            MetaDataComponent metadata)
        {
            var eventArgs = new RemovedComponentEventArgs(new ComponentEventArgs(component, entityUid), false, metadata, idx);
            ComponentRemoved?.Invoke(eventArgs);
            EventBusInternal.OnComponentRemoved(eventArgs);

            if (!terminating)
            {
                var reg = _componentFactory.GetRegistration(component);
                DebugTools.Assert(component.Networked == reg.Networked);
                if (reg.NetID != null)
                {
                    if (!metadata.NetComponents.Remove(reg.NetID.Value))
                        _sawmill.Error($"Entity {ToPrettyString(entityUid, metadata)} did not have {component.GetType().Name} in its networked component dictionary during component deletion.");

                    if (component.NetSyncEnabled)
                    {
                        DirtyEntity(entityUid, metadata);
                        metadata.LastComponentRemoved = _gameTiming.CurTick;
                    }
                }
            }

            _entTraitArray[idx.Value].Remove(entityUid);

            var denseIndex = GetDenseIndex(idx);
            if (denseIndex >= 0)
            {
                var array = _entTraitJaggedArray[denseIndex];
                array.Remove(entityUid.Id);
            }


            DebugTools.Assert(_netMan.IsClient // Client side prediction can set LastComponentRemoved to some future tick,
                              || metadata.EntityLastModifiedTick >= metadata.LastComponentRemoved);
        }

        /// <inheritdoc />
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        [Pure]
        public bool HasComponent<T>(EntityUid uid) where T : IComponent
        {
            if (CompIdx.GetDense<T>())
                return _entTraitJaggedArray[DenseComponent<T>.Index].ContainsKey(uid.Id);

            var dict = _entTraitArray[CompIdx.ArrayIndex<T>()];
            DebugTools.Assert(dict != null, $"Unknown component: {typeof(T).Name}");
            return dict.TryGetValue(uid, out var comp) && !comp.Deleted;
        }

        /// <inheritdoc />
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        [Pure]
        public bool HasComponent<T>([NotNullWhen(true)] EntityUid? uid) where T : IComponent
        {
            return uid.HasValue && HasComponent<T>(uid.Value);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        [Pure]
        public bool HasComponent(EntityUid uid, ComponentRegistration reg)
        {
            var dict = _entTraitArray[reg.Idx.Value];
            return dict.TryGetValue(uid, out var comp) && !comp.Deleted;
        }

        /// <inheritdoc />
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        [Pure]
        public bool HasComponent(EntityUid uid, Type type)
        {
            var dict = _entTraitDict[type];
            return dict.TryGetValue(uid, out var comp) && !comp.Deleted;
        }

        /// <inheritdoc />
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        [Pure]
        public bool HasComponent([NotNullWhen(true)] EntityUid? uid, Type type)
        {
            if (!uid.HasValue)
            {
                return false;
            }

            var dict = _entTraitDict[type];
            return dict.TryGetValue(uid.Value, out var comp) && !comp.Deleted;
        }

        /// <inheritdoc />
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        [Pure]
        public bool HasComponent(EntityUid uid, ushort netId, MetaDataComponent? meta = null)
        {
            if (!MetaQuery.Resolve(uid, ref meta))
                return false;

            return meta.NetComponents.ContainsKey(netId);
        }

        /// <inheritdoc />
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        [Pure]
        public bool HasComponent([NotNullWhen(true)] EntityUid? uid, ushort netId, MetaDataComponent? meta = null)
        {
            if (!uid.HasValue)
            {
                DebugTools.AssertNull(meta);
                return false;
            }

            return HasComponent(uid.Value, netId, meta);
        }

        /// <inheritdoc />
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public T EnsureComponent<T>(EntityUid uid) where T : IComponent, new()
        {
            if (TryGetComponent<T>(uid, out var component))
            {
                // Check for deferred component removal.
                if (component.LifeStage <= ComponentLifeStage.Running)
                    return component;
                RemoveComponent(uid, component);
            }

            return AddComponent<T>(uid);
        }

        /// <inheritdoc />
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool EnsureComponent<T>(ref Entity<T?> entity) where T : IComponent, new()
        {
            if (entity.Comp == null)
                return EnsureComponent<T>(entity.Owner, out entity.Comp);

            DebugTools.AssertOwner(entity, entity.Comp);

            // Check for deferred component removal.
            if (entity.Comp.LifeStage <= ComponentLifeStage.Running)
                return true;

            RemoveComponent(entity, entity.Comp);
            entity.Comp = AddComponent<T>(entity);
            return false;
        }

        /// <inheritdoc />
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool EnsureComponent<T>(EntityUid entity, out T component) where T : IComponent, new()
        {
            if (TryGetComponent<T>(entity, out var comp))
            {
                // Check for deferred component removal.
                if (comp.LifeStage <= ComponentLifeStage.Running)
                {
                    component = comp;
                    return true;
                }

                RemoveComponent(entity, comp);
            }

            component = AddComponent<T>(entity);
            return false;
        }

        /// <inheritdoc />
        [Pure]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public T GetComponent<T>(EntityUid uid) where T : IComponent
        {
            if (CompIdx.GetDense<T>())
                return (T) _entTraitJaggedArray[DenseComponent<T>.Index][uid.Id];

            var dict = _entTraitArray[CompIdx.ArrayIndex<T>()];
            DebugTools.Assert(dict != null, $"Unknown component: {typeof(T).Name}");
            if (dict.TryGetValue(uid, out var comp))
            {
                if (!comp.Deleted)
                {
                    return (T)comp;
                }
            }

            throw new KeyNotFoundException($"Entity {uid} does not have a component of type {typeof(T)}");
        }

        [Pure]
        public IComponent GetComponent(EntityUid uid, CompIdx type)
        {
            var dict = _entTraitArray[type.Value];
            if (dict.TryGetValue(uid, out var comp))
            {
                if (!comp.Deleted)
                    return comp;
            }

            throw new KeyNotFoundException($"Entity {uid} does not have a component of type {_componentFactory.IdxToType(type)}");
        }

        /// <inheritdoc />
        [Pure]
        public IComponent GetComponent(EntityUid uid, Type type)
        {
            // ReSharper disable once InvertIf
            var dict = _entTraitDict[type];
            if (dict.TryGetValue(uid, out var comp))
            {
                if (!comp.Deleted)
                {
                    return comp;
                }
            }

            throw new KeyNotFoundException($"Entity {uid} does not have a component of type {type}");
        }

        /// <inheritdoc />
        [Pure]
        public IComponent GetComponent(EntityUid uid, ushort netId, MetaDataComponent? meta = null)
        {
            return (meta ?? MetaQuery.GetComponentInternal(uid)).NetComponents[netId];
        }

        /// <inheritdoc />
        [Pure]
        public IComponent GetComponentInternal(EntityUid uid, CompIdx type)
        {
            var dict = _entTraitArray[type.Value];
            if (dict.TryGetValue(uid, out var comp))
            {
                return comp;
            }

            throw new KeyNotFoundException($"Entity {uid} does not have a component of type {type}");
        }

        /// <inheritdoc />
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryGetComponent<T>(EntityUid uid, [NotNullWhen(true)] out T? component) where T : IComponent?
        {
            if (CompIdx.GetDense<T>())
            {
                if (_entTraitJaggedArray[DenseComponent<T>.Index].TryGetValue(uid.Id, out IComponent denseComp))
                {
                    if (!denseComp.Deleted)
                    {
                        component = (T)denseComp;
                        return true;
                    }
                }

                component = default;
                return false;
            }

            var dict = _entTraitArray[CompIdx.ArrayIndex<T>()];
            DebugTools.Assert(dict != null, $"Unknown component: {typeof(T).Name}");
            if (dict.TryGetValue(uid, out var comp))
            {
                if (!comp.Deleted)
                {
                    component = (T)comp;
                    return true;
                }
            }

            component = default;
            return false;
        }

        /// <inheritdoc />
        public bool TryGetComponent<T>([NotNullWhen(true)] EntityUid? uid, [NotNullWhen(true)] out T? component) where T : IComponent?
        {
            if (!uid.HasValue)
            {
                component = default!;
                return false;
            }

            if (TryGetComponent(uid.Value, typeof(T), out var comp))
            {
                if (!comp.Deleted)
                {
                    component = (T)comp;
                    return true;
                }
            }

            component = default;
            return false;
        }

        /// <inheritdoc />
        public bool TryGetComponent(EntityUid uid, ComponentRegistration reg, [NotNullWhen(true)] out IComponent? component)
        {
            var dict = _entTraitArray[reg.Idx.Value];
            if (dict.TryGetValue(uid, out var comp))
            {
                if (!comp.Deleted)
                {
                    component = comp;
                    return true;
                }
            }

            component = null;
            return false;
        }

        /// <inheritdoc />
        public bool TryGetComponent(EntityUid uid, Type type, [NotNullWhen(true)] out IComponent? component)
        {
            var dict = _entTraitDict[type];
            if (dict.TryGetValue(uid, out var comp))
            {
                if (!comp.Deleted)
                {
                    component = comp;
                    return true;
                }
            }

            component = null;
            return false;
        }

        public bool TryGetComponent(EntityUid uid, CompIdx type, [NotNullWhen(true)] out IComponent? component)
        {
            var dict = _entTraitArray[type.Value];
            if (dict.TryGetValue(uid, out var comp))
            {
                if (!comp.Deleted)
                {
                    component = comp;
                    return true;
                }
            }

            component = null;
            return false;
        }

        /// <inheritdoc />
        public bool TryGetComponent([NotNullWhen(true)] EntityUid? uid, Type type,
            [NotNullWhen(true)] out IComponent? component)
        {
            if (!uid.HasValue)
            {
                component = null;
                return false;
            }

            var dict = _entTraitDict[type];
            if (dict.TryGetValue(uid.Value, out var comp))
            {
                if (!comp.Deleted)
                {
                    component = comp;
                    return true;
                }
            }

            component = null;
            return false;
        }

        /// <inheritdoc />
        public bool TryGetComponent(EntityUid uid, ushort netId, [MaybeNullWhen(false)] out IComponent component, MetaDataComponent? meta = null)
        {
            if (MetaQuery.TryGetComponentInternal(uid, out var metadata)
                && metadata.NetComponents.TryGetValue(netId, out var comp))
            {
                component = comp;
                return true;
            }

            component = default;
            return false;
        }

        /// <inheritdoc />
        public bool TryGetComponent([NotNullWhen(true)] EntityUid? uid, ushort netId,
            [MaybeNullWhen(false)] out IComponent component, MetaDataComponent? meta = null)
        {
            if (!uid.HasValue)
            {
                DebugTools.AssertNull(meta);
                component = default;
                return false;
            }

            return TryGetComponent(uid.Value, netId, out component, meta);
        }

        /// <inheritdoc/>
        [Pure]
        public bool TryEnt<T>(EntityUid? uid, out Entity<T> ent) where T : IComponent?
        {
            if (TryGetComponent(uid, out T? comp))
            {
                ent = (uid.Value, comp);
                return true;
            }

            ent = default;
            return false;
        }

        /// <inheritdoc/>
        [Pure]
        public bool TryEnt<T1, T2>(EntityUid? uid, out Entity<T1, T2> ent)
            where T1 : IComponent?
            where T2 : IComponent?
        {
            if (TryGetComponent(uid, out T1? comp1) &&
                TryGetComponent(uid, out T2? comp2))
            {
                ent = (uid.Value, comp1, comp2);
                return true;
            }

            ent = default;
            return false;
        }

        /// <inheritdoc/>
        [Pure]
        public bool TryEnt<T1, T2, T3>(EntityUid? uid, out Entity<T1, T2, T3> ent)
            where T1 : IComponent?
            where T2 : IComponent?
            where T3 : IComponent?
        {
            if (TryGetComponent(uid, out T1? comp1) &&
                TryGetComponent(uid, out T2? comp2) &&
                TryGetComponent(uid, out T3? comp3))
            {
                ent = (uid.Value, comp1, comp2, comp3);
                return true;
            }

            ent = default;
            return false;
        }

        /// <inheritdoc/>
        [Pure]
        public bool TryEnt<T1, T2, T3, T4>(EntityUid? uid, out Entity<T1, T2, T3, T4> ent)
            where T1 : IComponent?
            where T2 : IComponent?
            where T3 : IComponent?
            where T4 : IComponent?
        {
            if (TryGetComponent(uid, out T1? comp1) &&
                TryGetComponent(uid, out T2? comp2) &&
                TryGetComponent(uid, out T3? comp3) &&
                TryGetComponent(uid, out T4? comp4))
            {
                ent = (uid.Value, comp1, comp2, comp3, comp4);
                return true;
            }

            ent = default;
            return false;
        }

        /// <inheritdoc/>
        public bool TryCopyComponent<T>(EntityUid source, EntityUid target, ref T? sourceComponent, [NotNullWhen(true)] out T? targetComp, MetaDataComponent? meta = null) where T : IComponent
        {
            if (!MetaQuery.Resolve(target, ref meta))
            {
                targetComp = default;
                return false;
            }

            if (sourceComponent == null && !TryGetComponent(source, out sourceComponent))
            {
                targetComp = default;
                return false;
            }

            targetComp = CopyComponentInternal(source, target, sourceComponent, meta);
            return true;
        }

        /// <inheritdoc/>
        public bool TryCopyComponents(
            EntityUid source,
            EntityUid target,
            MetaDataComponent? meta = null,
            params Type[] sourceComponents)
        {
            if (!MetaQuery.TryGetComponent(target, out meta))
                return false;

            var allCopied = true;

            foreach (var type in sourceComponents)
            {
                if (!TryGetComponent(source, type, out var srcComp))
                {
                    allCopied = false;
                    continue;
                }

                CopyComponent(source, target, srcComp, meta: meta);
            }

            return allCopied;
        }

        /// <inheritdoc/>
        public IComponent CopyComponent(EntityUid source, EntityUid target, IComponent sourceComponent, MetaDataComponent? meta = null)
        {
            if (!MetaQuery.Resolve(target, ref meta))
            {
                throw new InvalidOperationException();
            }

            return CopyComponentInternal(source, target, sourceComponent, meta);
        }

        /// <inheritdoc/>
        public T CopyComponent<T>(EntityUid source, EntityUid target, T sourceComponent,MetaDataComponent? meta = null) where T : IComponent
        {
            if (!MetaQuery.Resolve(target, ref meta))
            {
                throw new InvalidOperationException();
            }

            return CopyComponentInternal(source, target, sourceComponent, meta);
        }

        /// <inheritdoc/>
        public void CopyComponents(EntityUid source, EntityUid target, MetaDataComponent? meta = null, params IComponent[] sourceComponents)
        {
            if (!MetaQuery.Resolve(target, ref meta))
                return;

            foreach (var comp in sourceComponents)
            {
                CopyComponentInternal(source, target, comp, meta);
            }
        }

        private T CopyComponentInternal<T>(EntityUid source, EntityUid target, T sourceComponent, MetaDataComponent meta) where T : IComponent
        {
            var compReg = ComponentFactory.GetRegistration(sourceComponent.GetType());
            var component = (T)ComponentFactory.GetComponent(compReg);

            _serManager.CopyTo(sourceComponent, ref component, notNullableOverride: true);
            component.Owner = target;

            AddComponentInternal(target, component, compReg, true, false, meta);
            return component;
        }

        public EntityQuery<TComp1> GetEntityQuery<TComp1>() where TComp1 : IComponent
        {
            var comps = _entTraitArray[CompIdx.ArrayIndex<TComp1>()];
            DebugTools.Assert(comps != null, $"Unknown component: {typeof(TComp1).Name}");

            SparseJaggedArray<IComponent>? jaggedArray = null;
            if (CompIdx.GetDense<TComp1>())
                jaggedArray = _entTraitJaggedArray[DenseComponent<TComp1>.Index];

            return new EntityQuery<TComp1>(this, comps, jaggedArray);
        }

        // this literally just exists to handle SharedLightComponent and is pretty hacky
        // just move point light to shared and kill this.
        // TODO LIGHT
        internal EntityQuery<TCompShared> GetEntityQuery<TCompShared, TComp>()
            where TCompShared : IComponent
            where TComp : TCompShared
        {
            var comps = _entTraitArray[CompIdx.ArrayIndex<TComp>()];
            DebugTools.Assert(comps != null, $"Unknown component: {typeof(TComp).Name}");

            SparseJaggedArray<IComponent>? jaggedArray = null;
            if (CompIdx.GetDense<TComp>())
                jaggedArray = _entTraitJaggedArray[DenseComponent<TComp>.Index];

            return new EntityQuery<TCompShared>(this, comps, jaggedArray);
        }

        public EntityQuery<IComponent> GetEntityQuery(Type type)
        {
            var comps = _entTraitDict[type];
            DebugTools.Assert(comps != null, $"Unknown component: {type.Name}");
            return new EntityQuery<IComponent>(this, comps, null);
        }

        /// <inheritdoc />
        public IEnumerable<IComponent> GetComponents(EntityUid uid)
        {
            // ReSharper disable once LoopCanBeConvertedToQuery
            foreach (var comp in GetComponentsSnapshot(uid))
            {
                if (comp.Deleted) continue;

                yield return comp;
            }
        }

        /// <summary>
        /// Internal variant of <see cref="GetComponents"/> that directly returns the actual component set.
        /// </summary>
        internal IReadOnlyCollection<IComponent> GetComponentsInternal(EntityUid uid) => GetComponentsSnapshot(uid);

        /// <inheritdoc />
        [Pure]
        public int ComponentCount(EntityUid uid)
        {
            // Includes components mid-removal, as the old index did.
            var archetype = GetArchetypeIndex(uid);
            return archetype == NoArchetype ? 0 : _archetypes[archetype].Components.Length;
        }

        /// <summary>
        /// Copies the entity's components in <see cref="CompIdx"/> order. Each slot lines up with the same slot in
        /// <paramref name="types"/>, and is null if the entity doesn't have that component.
        /// Always pass <paramref name="rented"/> to <see cref="ReturnComponents"/> afterwards.
        /// </summary>
        private Span<IComponent?> CopyComponents(
            EntityUid uid,
            Span<IComponent?> buffer,
            out CompIdx[] types,
            out IComponent?[]? rented)
        {
            rented = null;
            var archetype = GetArchetypeIndex(uid);
            if (archetype == NoArchetype)
            {
                types = Array.Empty<CompIdx>();
                return buffer[..0];
            }

            types = _archetypes[archetype].Components;
            if (types.Length > buffer.Length)
                buffer = rented = ArrayPool<IComponent?>.Shared.Rent(types.Length);

            for (var i = 0; i < types.Length; i++)
            {
                buffer[i] = _entTraitArray[types[i].Value].TryGetValue(uid, out var comp) ? comp : null;
            }

            return buffer[..types.Length];
        }

        private static void ReturnComponents(IComponent?[]? rented)
        {
            if (rented != null)
                ArrayPool<IComponent?>.Shared.Return(rented, clearArray: true);
        }

        /// <inheritdoc />
        public IEnumerable<T> GetComponents<T>(EntityUid uid)
        {
            var comps = GetComponentsSnapshot(uid);
            foreach (var comp in comps)
            {
                if (comp.Deleted || comp is not T tComp) continue;

                yield return tComp;
            }
        }

        /// <inheritdoc />
        public NetComponentEnumerable GetNetComponents(EntityUid uid, MetaDataComponent? meta = null)
        {
            meta ??= MetaQuery.GetComponentInternal(uid);
            return new NetComponentEnumerable(meta.NetComponents);
        }

        /// <inheritdoc />
        public NetComponentEnumerable? GetNetComponentsOrNull(EntityUid uid, MetaDataComponent? meta = null)
        {
            return MetaQuery.Resolve(uid, ref meta)
                ? new NetComponentEnumerable(meta.NetComponents)
                : null;
        }

        #region Join Functions

        public (EntityUid Uid, T Component)[] AllComponents<T>() where T : IComponent
        {
            var query = AllEntityQueryEnumerator<T>();
            var comps = new (EntityUid Uid, T Component)[Count<T>()];
            var i = 0;

            while (query.MoveNext(out var uid, out var comp))
            {
                comps[i] = (uid, comp);
                i++;
            }

            // Count<T> includes "deleted" components that are not returned by MoveNext()
            // This ensures that we dont return an array with empty/invalid entries
            Array.Resize(ref comps, i);
            return comps;
        }

        public Entity<T>[] AllEntities<T>() where T : IComponent
        {
            var query = AllEntityQueryEnumerator<T>();
            var comps = new Entity<T>[Count<T>()];
            var i = 0;

            while (query.MoveNext(out var uid, out var comp))
            {
                comps[i++] = (uid, comp);
            }

            // Count<T> includes "deleted" components that are not returned by MoveNext()
            // This ensures that we dont return an array with empty/invalid entries
            Array.Resize(ref comps, i);
            return comps;
        }

        public Entity<IComponent>[] AllEntities(Type tComp)
        {
            var query = AllEntityQueryEnumerator(tComp);
            var comps = new Entity<IComponent>[Count(tComp)];
            var i = 0;

            while (query.MoveNext(out var uid, out var comp))
            {
                comps[i++] = (uid, comp);
            }

            // Count() includes "deleted" components that are not returned by MoveNext()
            // This ensures that we dont return an array with empty/invalid entries
            Array.Resize(ref comps, i);
            return comps;
        }


        public EntityUid[] AllEntityUids<T>() where T : IComponent
        {
            var query = AllEntityQueryEnumerator<T>();
            var comps = new EntityUid[Count<T>()];
            var i = 0;

            while (query.MoveNext(out var uid, out _))
            {
                comps[i++] = uid;
            }

            // Count<T> includes "deleted" components that are not returned by MoveNext()
            // This ensures that we dont return an array with empty/invalid entries
            Array.Resize(ref comps, i);
            return comps;
        }

        public EntityUid[] AllEntityUids(Type tComp)
        {
            var query = AllEntityQueryEnumerator(tComp);
            var comps = new EntityUid[Count(tComp)];
            var i = 0;

            while (query.MoveNext(out var uid, out _))
            {
                comps[i++] = uid;
            }

            // Count() includes "deleted" components that are not returned by MoveNext()
            // This ensures that we dont return an array with empty/invalid entries
            Array.Resize(ref comps, i);
            return comps;
        }

        public List<(EntityUid Uid, T Component)> AllComponentsList<T>() where T : IComponent
        {
            var query = AllEntityQueryEnumerator<T>();
            var comps = new List<(EntityUid Uid, T Component)>(Count<T>());

            while (query.MoveNext(out var uid, out var comp))
            {
                comps.Add((uid, comp));
            }

            return comps;
        }

        /// <inheritdoc />
        public ComponentQueryEnumerator ComponentQueryEnumerator(ComponentRegistry registry)
        {
            if (registry.Count == 0)
            {
                return new ComponentQueryEnumerator(new Dictionary<EntityUid, IComponent>());
            }

            var comp1 = registry.First().Value;
            var trait1 = _entTraitArray[_componentFactory.GetArrayIndex(comp1.Component.GetType())];

            return new ComponentQueryEnumerator(trait1);
        }

        /// <inheritdoc />
        public CompRegistryEntityEnumerator CompRegistryQueryEnumerator(ComponentRegistry registry)
        {
            if (registry.Count == 0)
            {
                return new CompRegistryEntityEnumerator(this, new Dictionary<EntityUid, IComponent>(), registry);
            }

            var comp1 = registry.First().Value;
            var trait1 = _entTraitArray[_componentFactory.GetArrayIndex(comp1.Component.GetType())];

            return new CompRegistryEntityEnumerator(this, trait1, registry);
        }

        public AllEntityQueryEnumerator<IComponent> AllEntityQueryEnumerator(Type comp)
        {
            DebugTools.Assert(comp.IsAssignableTo(typeof(IComponent)));
            var trait = _entTraitArray[_componentFactory.GetIndex(comp).Value];
            return new AllEntityQueryEnumerator<IComponent>(trait);
        }

        public AllEntityQueryEnumerator<TComp1> AllEntityQueryEnumerator<TComp1>()
        where TComp1 : IComponent
        {
            var trait1 = _entTraitArray[CompIdx.ArrayIndex<TComp1>()];

            SparseJaggedArray<IComponent>? jaggedArray = null;
            if (CompIdx.GetDense<TComp1>())
                jaggedArray = _entTraitJaggedArray[DenseComponent<TComp1>.Index];

            return new AllEntityQueryEnumerator<TComp1>(trait1, jaggedArray);
        }

        public AllEntityQueryEnumerator<TComp1, TComp2> AllEntityQueryEnumerator<TComp1, TComp2>()
            where TComp1 : IComponent
            where TComp2 : IComponent
        {
            var trait1 = _entTraitArray[CompIdx.ArrayIndex<TComp1>()];
            var trait2 = _entTraitArray[CompIdx.ArrayIndex<TComp2>()];

            SparseJaggedArray<IComponent>? jaggedArray1 = null;
            if (CompIdx.GetDense<TComp1>())
                jaggedArray1 = _entTraitJaggedArray[DenseComponent<TComp1>.Index];

            SparseJaggedArray<IComponent>? jaggedArray2 = null;
            if (CompIdx.GetDense<TComp2>())
                jaggedArray2 = _entTraitJaggedArray[DenseComponent<TComp2>.Index];

            return new AllEntityQueryEnumerator<TComp1, TComp2>(trait1, trait2, jaggedArray1, jaggedArray2);
        }

        public AllEntityQueryEnumerator<TComp1, TComp2, TComp3> AllEntityQueryEnumerator<TComp1, TComp2, TComp3>()
            where TComp1 : IComponent
            where TComp2 : IComponent
            where TComp3 : IComponent
        {
            var trait1 = _entTraitArray[CompIdx.ArrayIndex<TComp1>()];
            var trait2 = _entTraitArray[CompIdx.ArrayIndex<TComp2>()];
            var trait3 = _entTraitArray[CompIdx.ArrayIndex<TComp3>()];

            SparseJaggedArray<IComponent>? jaggedArray1 = null;
            if (CompIdx.GetDense<TComp1>())
                jaggedArray1 = _entTraitJaggedArray[DenseComponent<TComp1>.Index];

            SparseJaggedArray<IComponent>? jaggedArray2 = null;
            if (CompIdx.GetDense<TComp2>())
                jaggedArray2 = _entTraitJaggedArray[DenseComponent<TComp2>.Index];

            SparseJaggedArray<IComponent>? jaggedArray3 = null;
            if (CompIdx.GetDense<TComp3>())
                jaggedArray3 = _entTraitJaggedArray[DenseComponent<TComp3>.Index];

            return new AllEntityQueryEnumerator<TComp1, TComp2, TComp3>(trait1, trait2, trait3, jaggedArray1, jaggedArray2, jaggedArray3);
        }

        public AllEntityQueryEnumerator<TComp1, TComp2, TComp3, TComp4> AllEntityQueryEnumerator<TComp1, TComp2, TComp3, TComp4>()
            where TComp1 : IComponent
            where TComp2 : IComponent
            where TComp3 : IComponent
            where TComp4 : IComponent
        {
            var trait1 = _entTraitArray[CompIdx.ArrayIndex<TComp1>()];
            var trait2 = _entTraitArray[CompIdx.ArrayIndex<TComp2>()];
            var trait3 = _entTraitArray[CompIdx.ArrayIndex<TComp3>()];
            var trait4 = _entTraitArray[CompIdx.ArrayIndex<TComp4>()];

            SparseJaggedArray<IComponent>? jaggedArray1 = null;
            if (CompIdx.GetDense<TComp1>())
                jaggedArray1 = _entTraitJaggedArray[DenseComponent<TComp1>.Index];

            SparseJaggedArray<IComponent>? jaggedArray2 = null;
            if (CompIdx.GetDense<TComp2>())
                jaggedArray2 = _entTraitJaggedArray[DenseComponent<TComp2>.Index];

            SparseJaggedArray<IComponent>? jaggedArray3 = null;
            if (CompIdx.GetDense<TComp3>())
                jaggedArray3 = _entTraitJaggedArray[DenseComponent<TComp3>.Index];

            SparseJaggedArray<IComponent>? jaggedArray4 = null;
            if (CompIdx.GetDense<TComp4>())
                jaggedArray4 = _entTraitJaggedArray[DenseComponent<TComp4>.Index];

            return new AllEntityQueryEnumerator<TComp1, TComp2, TComp3, TComp4>(trait1, trait2, trait3, trait4, jaggedArray1, jaggedArray2, jaggedArray3, jaggedArray4);
        }

        public EntityQueryEnumerator<TComp1> EntityQueryEnumerator<TComp1>()
            where TComp1 : IComponent
        {
            var trait1 = _entTraitArray[CompIdx.ArrayIndex<TComp1>()];

            SparseJaggedArray<IComponent>? jaggedArray = null;
            if (CompIdx.GetDense<TComp1>())
                jaggedArray = _entTraitJaggedArray[DenseComponent<TComp1>.Index];

            return new EntityQueryEnumerator<TComp1>(trait1, MetaQuery, jaggedArray);
        }

        public EntityQueryEnumerator<TComp1, TComp2> EntityQueryEnumerator<TComp1, TComp2>()
            where TComp1 : IComponent
            where TComp2 : IComponent
        {
            var trait1 = _entTraitArray[CompIdx.ArrayIndex<TComp1>()];
            var trait2 = _entTraitArray[CompIdx.ArrayIndex<TComp2>()];

            SparseJaggedArray<IComponent>? jaggedArray1 = null;
            if (CompIdx.GetDense<TComp1>())
                jaggedArray1 = _entTraitJaggedArray[DenseComponent<TComp1>.Index];

            SparseJaggedArray<IComponent>? jaggedArray2 = null;
            if (CompIdx.GetDense<TComp2>())
                jaggedArray2 = _entTraitJaggedArray[DenseComponent<TComp2>.Index];

            return new EntityQueryEnumerator<TComp1, TComp2>(trait1, trait2, MetaQuery, jaggedArray1, jaggedArray2);
        }

        public EntityQueryEnumerator<TComp1, TComp2, TComp3> EntityQueryEnumerator<TComp1, TComp2, TComp3>()
            where TComp1 : IComponent
            where TComp2 : IComponent
            where TComp3 : IComponent
        {
            var trait1 = _entTraitArray[CompIdx.ArrayIndex<TComp1>()];
            var trait2 = _entTraitArray[CompIdx.ArrayIndex<TComp2>()];
            var trait3 = _entTraitArray[CompIdx.ArrayIndex<TComp3>()];

            SparseJaggedArray<IComponent>? jaggedArray1 = null;
            if (CompIdx.GetDense<TComp1>())
                jaggedArray1 = _entTraitJaggedArray[DenseComponent<TComp1>.Index];

            SparseJaggedArray<IComponent>? jaggedArray2 = null;
            if (CompIdx.GetDense<TComp2>())
                jaggedArray2 = _entTraitJaggedArray[DenseComponent<TComp2>.Index];

            SparseJaggedArray<IComponent>? jaggedArray3 = null;
            if (CompIdx.GetDense<TComp3>())
                jaggedArray3 = _entTraitJaggedArray[DenseComponent<TComp3>.Index];

            return new EntityQueryEnumerator<TComp1, TComp2, TComp3>(trait1, trait2, trait3, MetaQuery, jaggedArray1, jaggedArray2, jaggedArray3);
        }

        public EntityQueryEnumerator<TComp1, TComp2, TComp3, TComp4> EntityQueryEnumerator<TComp1, TComp2, TComp3, TComp4>()
            where TComp1 : IComponent
            where TComp2 : IComponent
            where TComp3 : IComponent
            where TComp4 : IComponent
        {
            var trait1 = _entTraitArray[CompIdx.ArrayIndex<TComp1>()];
            var trait2 = _entTraitArray[CompIdx.ArrayIndex<TComp2>()];
            var trait3 = _entTraitArray[CompIdx.ArrayIndex<TComp3>()];
            var trait4 = _entTraitArray[CompIdx.ArrayIndex<TComp4>()];

            SparseJaggedArray<IComponent>? jaggedArray1 = null;
            if (CompIdx.GetDense<TComp1>())
                jaggedArray1 = _entTraitJaggedArray[DenseComponent<TComp1>.Index];

            SparseJaggedArray<IComponent>? jaggedArray2 = null;
            if (CompIdx.GetDense<TComp2>())
                jaggedArray2 = _entTraitJaggedArray[DenseComponent<TComp2>.Index];

            SparseJaggedArray<IComponent>? jaggedArray3 = null;
            if (CompIdx.GetDense<TComp3>())
                jaggedArray3 = _entTraitJaggedArray[DenseComponent<TComp3>.Index];

            SparseJaggedArray<IComponent>? jaggedArray4 = null;
            if (CompIdx.GetDense<TComp4>())
                jaggedArray4 = _entTraitJaggedArray[DenseComponent<TComp4>.Index];

            return new EntityQueryEnumerator<TComp1, TComp2, TComp3, TComp4>(trait1, trait2, trait3, trait4, MetaQuery, jaggedArray1, jaggedArray2, jaggedArray3, jaggedArray4);
        }

        /// <inheritdoc />
        public IEnumerable<T> EntityQuery<T>(bool includePaused = false) where T : IComponent
        {
            var comps = _entTraitArray[CompIdx.ArrayIndex<T>()];
            DebugTools.Assert(comps != null, $"Unknown component: {typeof(T).Name}");

            if (includePaused)
            {
                foreach (var t1Comp in comps.Values)
                {
                    if (t1Comp.Deleted) continue;

                    yield return (T)t1Comp;
                }
            }
            else
            {
                foreach (var (uid, t1Comp) in comps)
                {
                    if (t1Comp.Deleted || !MetaQuery.TryGetComponentInternal(uid, out var metaComp)) continue;

                    if (metaComp.EntityPaused) continue;

                    yield return (T)t1Comp;
                }
            }
        }

        /// <inheritdoc />
        public IEnumerable<(TComp1, TComp2)> EntityQuery<TComp1, TComp2>(bool includePaused = false)
            where TComp1 : IComponent
            where TComp2 : IComponent
        {
            // this would prob be faster if trait1 was a list (or an array of structs hue).
            var trait1 = _entTraitArray[CompIdx.ArrayIndex<TComp1>()];
            var trait2 = _entTraitArray[CompIdx.ArrayIndex<TComp2>()];

            // you really want trait1 to be the smaller set of components
            if (includePaused)
            {
                foreach (var (uid, t1Comp) in trait1)
                {
                    if (!trait2.TryGetValue(uid, out var t2Comp) || t2Comp.Deleted)
                        continue;

                    yield return (
                        (TComp1) t1Comp,
                        (TComp2) t2Comp);
                }
            }
            else
            {
                var metaComps = _entTraitArray[CompIdx.ArrayIndex<MetaDataComponent>()];

                foreach (var (uid, t1Comp) in trait1)
                {
                    // Check paused last because 90% of the time the component's likely not gonna be paused.
                    if (!trait2.TryGetValue(uid, out var t2Comp) || t2Comp.Deleted)
                        continue;

                    if (t1Comp.Deleted || !metaComps.TryGetValue(uid, out var metaComp)) continue;

                    var meta = (MetaDataComponent)metaComp;

                    if (meta.EntityPaused) continue;

                    yield return (
                        (TComp1) t1Comp,
                        (TComp2) t2Comp);
                }
            }
        }

        /// <inheritdoc />
        public IEnumerable<(TComp1, TComp2, TComp3)> EntityQuery<TComp1, TComp2, TComp3>(bool includePaused = false)
            where TComp1 : IComponent
            where TComp2 : IComponent
            where TComp3 : IComponent
        {
            var trait1 = _entTraitArray[CompIdx.ArrayIndex<TComp1>()];
            var trait2 = _entTraitArray[CompIdx.ArrayIndex<TComp2>()];
            var trait3 = _entTraitArray[CompIdx.ArrayIndex<TComp3>()];

            if (includePaused)
            {
                foreach (var (uid, t1Comp) in trait1)
                {
                    if (!trait2.TryGetValue(uid, out var t2Comp) || t2Comp.Deleted)
                        continue;

                    if (!trait3.TryGetValue(uid, out var t3Comp) || t3Comp.Deleted)
                        continue;

                    yield return (
                        (TComp1) t1Comp,
                        (TComp2) t2Comp,
                        (TComp3) t3Comp);
                }
            }
            else
            {
                var metaComps = _entTraitArray[CompIdx.ArrayIndex<MetaDataComponent>()];

                foreach (var (uid, t1Comp) in trait1)
                {
                    // Check paused last because 90% of the time the component's likely not gonna be paused.
                    if (!trait2.TryGetValue(uid, out var t2Comp) || t2Comp.Deleted)
                        continue;

                    if (!trait3.TryGetValue(uid, out var t3Comp) || t3Comp.Deleted)
                        continue;

                    if (t1Comp.Deleted || !metaComps.TryGetValue(uid, out var metaComp)) continue;

                    var meta = (MetaDataComponent)metaComp;

                    if (meta.EntityPaused) continue;

                    yield return (
                        (TComp1) t1Comp,
                        (TComp2) t2Comp,
                        (TComp3) t3Comp);
                }
            }
        }

        /// <inheritdoc />
        public IEnumerable<(TComp1, TComp2, TComp3, TComp4)> EntityQuery<TComp1, TComp2, TComp3, TComp4>(
            bool includePaused = false)
            where TComp1 : IComponent
            where TComp2 : IComponent
            where TComp3 : IComponent
            where TComp4 : IComponent
        {
            var trait1 = _entTraitArray[CompIdx.ArrayIndex<TComp1>()];
            var trait2 = _entTraitArray[CompIdx.ArrayIndex<TComp2>()];
            var trait3 = _entTraitArray[CompIdx.ArrayIndex<TComp3>()];
            var trait4 = _entTraitArray[CompIdx.ArrayIndex<TComp4>()];

            if (includePaused)
            {
                foreach (var (uid, t1Comp) in trait1)
                {
                    if (!trait2.TryGetValue(uid, out var t2Comp) || t2Comp.Deleted)
                        continue;

                    if (!trait3.TryGetValue(uid, out var t3Comp) || t3Comp.Deleted)
                        continue;

                    if (!trait4.TryGetValue(uid, out var t4Comp) || t4Comp.Deleted)
                        continue;

                    yield return (
                        (TComp1) t1Comp,
                        (TComp2) t2Comp,
                        (TComp3) t3Comp,
                        (TComp4) t4Comp);
                }
            }
            else
            {
                var metaComps = _entTraitArray[CompIdx.ArrayIndex<MetaDataComponent>()];

                foreach (var (uid, t1Comp) in trait1)
                {
                    // Check paused last because 90% of the time the component's likely not gonna be paused.
                    if (!trait2.TryGetValue(uid, out var t2Comp) || t2Comp.Deleted)
                        continue;

                    if (!trait3.TryGetValue(uid, out var t3Comp) || t3Comp.Deleted)
                        continue;

                    if (!trait4.TryGetValue(uid, out var t4Comp) || t4Comp.Deleted)
                        continue;

                    if (t1Comp.Deleted || !metaComps.TryGetValue(uid, out var metaComp)) continue;

                    var meta = (MetaDataComponent)metaComp;

                    if (meta.EntityPaused) continue;

                    yield return (
                        (TComp1) t1Comp,
                        (TComp2) t2Comp,
                        (TComp3) t3Comp,
                        (TComp4) t4Comp);
                }
            }
        }

        #endregion

        /// <inheritdoc />
        public IEnumerable<(EntityUid Uid, IComponent Component)> GetAllComponents(Type type, bool includePaused = false)
        {
            var comps = _entTraitDict[type];

            if (includePaused)
            {
                foreach (var (uid, comp) in comps)
                {
                    if (comp.Deleted) continue;

                    yield return (uid, comp);
                }
            }
            else
            {
                foreach (var (uid, comp) in comps)
                {
                    if (comp.Deleted || !MetaQuery.TryGetComponent(uid, out var meta) || meta.EntityPaused) continue;

                    yield return (uid, comp);
                }
            }
        }

        /// <inheritdoc />
        [Pure]
        public IComponentState? GetComponentState(IEventBus eventBus, IComponent component, ICommonSession? session, GameTick fromTick)
        {
            DebugTools.Assert(component.NetSyncEnabled, $"Attempting to get component state for an un-synced component: {component.GetType()}");
            var getState = new ComponentGetState(session, fromTick);
            eventBus.RaiseComponentEvent(component.Owner, component, ref getState);

            return getState.State;
        }

        public bool CanGetComponentState(IEventBus eventBus, IComponent component, ICommonSession player)
            => CanGetComponentState(component, player);

        public bool CanGetComponentState(IComponent component, ICommonSession player)
        {
            var attempt = new ComponentGetStateAttemptEvent(player);
            EventBusInternal.RaiseComponentEvent(component.Owner, component, ref attempt);
            return !attempt.Cancelled;
        }

        #endregion

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void FillComponentDict()
        {
            _entTraitDict = FrozenDictionary<Type, Dictionary<EntityUid, IComponent>>.Empty;
            Array.Fill(_entTraitArray, null);
            RegisterComponents(_componentFactory.GetAllRegistrations());
        }
    }

    public readonly struct NetComponentEnumerable
    {
        private readonly Dictionary<ushort, IComponent> _dictionary;

        public NetComponentEnumerable(Dictionary<ushort, IComponent> dictionary) => _dictionary = dictionary;
        public NetComponentEnumerator GetEnumerator() => new(_dictionary);
    }

    public struct NetComponentEnumerator
    {
        // DO NOT MAKE THIS READONLY
        private Dictionary<ushort, IComponent>.Enumerator _dictEnum;

        public NetComponentEnumerator(Dictionary<ushort, IComponent> dictionary) =>
            _dictEnum = dictionary.GetEnumerator();

        public bool MoveNext() => _dictEnum.MoveNext();

        public (ushort netId, IComponent component) Current
        {
            get
            {
                var val = _dictEnum.Current;
                return (val.Key, val.Value);
            }
        }
    }

    /// <summary>
    ///     An index of all entities with a given component, avoiding looking up the component's storage every time.
    ///     Using these saves on dictionary lookups, making your code slightly more efficient, and ties in nicely with
    ///     <see cref="Entity{T}"/>.
    /// </summary>
    /// <typeparam name="TComp1">Any component type.</typeparam>
    /// <example>
    ///     <code>
    ///         public sealed class MySystem : EntitySystem
    ///         {
    ///             private EntityQuery&lt;TransformComponent&gt; _transforms = default!;
    ///             <br/>
    ///             public override void Initialize()
    ///             {
    ///                 _transforms = GetEntityQuery&lt;TransformComponent&gt;();
    ///             }
    ///             <br/>
    ///             public void DoThings(EntityUid myEnt)
    ///             {
    ///                 var ent = _transforms.Get(myEnt);
    ///                 // ...
    ///             }
    ///         }
    ///     </code>
    /// </example>
    /// <remarks>
    ///     Queries hold references to <see cref="IEntityManager"/> internals, and are always up to date with the world.
    ///     They can not however perform mutation, if you need to add or remove components you must use
    ///     <see cref="EntitySystem"/> or <see cref="IEntityManager"/> methods.
    /// </remarks>
    /// <seealso cref="M:Robust.Shared.GameObjects.EntitySystem.GetEntityQuery``1">EntitySystem.GetEntityQuery()</seealso>
    /// <seealso cref="M:Robust.Shared.GameObjects.EntityManager.GetEntityQuery``1">EntityManager.GetEntityQuery()</seealso>
    public readonly struct EntityQuery<TComp1> where TComp1 : IComponent
    {
        private readonly EntityManager _entMan;
        private readonly Dictionary<EntityUid, IComponent> _traitDict;
        private readonly SparseJaggedArray<IComponent>? _jaggedArray;

        internal EntityQuery(EntityManager entMan, Dictionary<EntityUid, IComponent> traitDict, SparseJaggedArray<IComponent>? jaggedArray)
        {
            _entMan = entMan;
            _traitDict = traitDict;
            _jaggedArray = jaggedArray;
        }

        /// <summary>
        ///     Gets <typeparamref name="TComp1"/> for an entity, throwing if it can't find it.
        /// </summary>
        /// <param name="uid">The entity to do a lookup for.</param>
        /// <returns>The located component.</returns>
        /// <exception cref="KeyNotFoundException">Thrown if the entity does not have a component of type <typeparamref name="TComp1"/>.</exception>
        /// <seealso cref="M:Robust.Shared.GameObjects.IEntityManager.GetComponent``1(Robust.Shared.GameObjects.EntityUid)">
        ///     IEntityManager.GetComponent&lt;T&gt;(EntityUid)
        /// </seealso>
        /// <seealso cref="M:Robust.Shared.GameObjects.EntitySystem.Comp``1(Robust.Shared.GameObjects.EntityUid)">
        ///     EntitySystem.Comp&lt;T&gt;(EntityUid)
        /// </seealso>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        [Pure]
        public TComp1 GetComponent(EntityUid uid)
        {
            if (_jaggedArray != null)
                return (TComp1) _jaggedArray[uid.Id];

            if (_traitDict.TryGetValue(uid, out var comp) && !comp.Deleted)
                return (TComp1) comp;

            throw new KeyNotFoundException($"Entity {uid} does not have a component of type {typeof(TComp1)}");
        }

        /// <inheritdoc cref="GetComponent"/>
        [MethodImpl(MethodImplOptions.AggressiveInlining), Pure]
        public Entity<TComp1> Get(EntityUid uid)
        {
            if (_jaggedArray != null)
                return new Entity<TComp1>(uid, (TComp1) _jaggedArray[uid.Id]);

            if (_traitDict.TryGetValue(uid, out var comp) && !comp.Deleted)
                return new Entity<TComp1>(uid, (TComp1) comp);

            throw new KeyNotFoundException($"Entity {uid} does not have a component of type {typeof(TComp1)}");
        }

        /// <summary>
        ///     Gets <typeparamref name="TComp1"/> for an entity, if it's present.
        /// </summary>
        /// <remarks>
        ///     If it is strictly errorenous for a component to not be present, you may want to use
        ///     <see cref="Resolve(Robust.Shared.GameObjects.EntityUid,ref TComp1?,bool)"/> instead.
        /// </remarks>
        /// <param name="uid">The entity to do a lookup for.</param>
        /// <param name="component">The located component, if any.</param>
        /// <returns>Whether the component was found.</returns>
        /// <seealso cref="M:Robust.Shared.GameObjects.IEntityManager.TryGetComponent``1(Robust.Shared.GameObjects.EntityUid,``0@)">
        ///     IEntityManager.TryGetComponent&lt;T&gt;(EntityUid, out T?)
        /// </seealso>
        /// <seealso cref="M:Robust.Shared.GameObjects.EntitySystem.TryComp``1(Robust.Shared.GameObjects.EntityUid,``0@)">
        ///     EntitySystem.TryComp&lt;T&gt;(EntityUid, out T?)
        /// </seealso>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        [Pure]
        public bool TryGetComponent([NotNullWhen(true)] EntityUid? uid, [NotNullWhen(true)] out TComp1? component)
        {
            if (uid == null)
            {
                component = default;
                return false;
            }

            return TryGetComponent(uid.Value, out component);
        }

        /// <inheritdoc cref="TryGetComponent(Robust.Shared.GameObjects.EntityUid?,out TComp1?)"/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        [Pure]
        public bool TryGetComponent(EntityUid uid, [NotNullWhen(true)] out TComp1? component)
        {
            if (_jaggedArray != null)
            {
                if (_jaggedArray.TryGetValue(uid.Id, out IComponent denseComp) && !denseComp.Deleted)
                {
                    component = (TComp1) denseComp;
                    return true;
                }
            }

            if (_traitDict.TryGetValue(uid, out var comp) && !comp.Deleted)
            {
                component = (TComp1) comp;
                return true;
            }

            component = default;
            return false;
        }

        /// <inheritdoc cref="TryGetComponent(Robust.Shared.GameObjects.EntityUid?,out TComp1?)"/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        [Pure]
        public bool TryComp(EntityUid uid, [NotNullWhen(true)] out TComp1? component)
            => TryGetComponent(uid, out component);

        /// <inheritdoc cref="TryGetComponent(Robust.Shared.GameObjects.EntityUid?,out TComp1?)"/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        [Pure]
        public bool TryComp([NotNullWhen(true)] EntityUid? uid, [NotNullWhen(true)] out TComp1? component)
            => TryGetComponent(uid, out component);

        /// <inheritdoc cref="IEntityManager.TryEnt&lt;T&gt;"/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        [Pure]
        public bool TryEnt(EntityUid? uid, out Entity<TComp1> ent)
        {
            if (TryGetComponent(uid, out var comp))
            {
                ent = (uid.Value, comp);
                return true;
            }

            ent = default;
            return false;
        }

        /// <summary>
        ///     Tests if the given entity has <typeparamref name="TComp1"/>.
        /// </summary>
        /// <param name="uid">The entity to do a lookup for.</param>
        /// <returns>Whether the component exists for that entity.</returns>
        /// <remarks>If you immediately need to then look up that component, it's more efficient to use <see cref="TryComp(Robust.Shared.GameObjects.EntityUid,out TComp1?)"/>.</remarks>
        /// <seealso cref="M:Robust.Shared.GameObjects.IEntityManager.HasComponent``1(Robust.Shared.GameObjects.EntityUid)">
        ///     IEntityManager.HasComponent&lt;T&gt;(EntityUid)
        /// </seealso>
        /// <seealso cref="M:Robust.Shared.GameObjects.EntitySystem.HasComp``1(Robust.Shared.GameObjects.EntityUid)">
        ///     EntitySystem.HasComp&lt;T&gt;(EntityUid)
        /// </seealso>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        [Pure]
        public bool HasComp(EntityUid uid) => HasComponent(uid);

        /// <inheritdoc cref="HasComp(Robust.Shared.GameObjects.EntityUid)"/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        [Pure]
        public bool HasComp([NotNullWhen(true)] EntityUid? uid) => HasComponent(uid);

        /// <inheritdoc cref="HasComp(Robust.Shared.GameObjects.EntityUid)"/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        [Pure]
        public bool HasComponent(EntityUid uid)
        {
            if (_jaggedArray != null)
            {
                return _jaggedArray.TryGetValue(uid.Id, out IComponent denseComp) && !denseComp.Deleted;
            }

            return _traitDict.TryGetValue(uid, out var comp) && !comp.Deleted;
        }

        /// <inheritdoc cref="HasComp(Robust.Shared.GameObjects.EntityUid)"/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        [Pure]
        public bool HasComponent([NotNullWhen(true)] EntityUid? uid)
        {
            return uid != null && HasComponent(uid.Value);
        }

        /// <include file='Docs.xml' path='entries/entry[@name="EntityQueryResolve"]/*'/>
        /// <param name="uid">The entity to do a lookup for.</param>
        /// <param name="component">The space to write the component into if found.</param>
        /// <param name="logMissing">Whether to log if the component is missing, for diagnostics.</param>
        /// <returns>Whether the component was found.</returns>
        /// <seealso cref="M:Robust.Shared.GameObjects.EntitySystem.Resolve``1(Robust.Shared.GameObjects.EntityUid,``0@,System.Boolean)">
        ///     EntitySystem.Resolve&lt;T&gt;(EntityUid, out T?)
        /// </seealso>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Resolve(EntityUid uid, [NotNullWhen(true)] ref TComp1? component, bool logMissing = true)
        {
            if (component != null)
            {
                DebugTools.AssertOwner(uid, component);
                return true;
            }

            if (_jaggedArray != null)
            {
                if (_jaggedArray.TryGetValue(uid.Id, out IComponent denseComp) && !denseComp.Deleted)
                {
                    component = (TComp1)denseComp;
                    return true;
                }
            }

            if (_traitDict.TryGetValue(uid, out var comp) && !comp.Deleted)
            {
                component = (TComp1)comp;
                return true;
            }

            if (logMissing)
                _entMan.ResolveSawmill.Error($"Can't resolve \"{typeof(TComp1)}\" on entity {_entMan.ToPrettyString(uid)}!\n{Environment.StackTrace}");

            return false;
        }

        /// <include file='Docs.xml' path='entries/entry[@name="EntityQueryResolve"]/*'/>
        /// <param name="entity">The space to write the component into if found.</param>
        /// <param name="logMissing">Whether to log if the component is missing, for diagnostics.</param>
        /// <returns>Whether the component was found.</returns>
        /// <seealso cref="M:Robust.Shared.GameObjects.EntitySystem.Resolve``1(Robust.Shared.GameObjects.EntityUid,``0@,System.Boolean)">
        ///     EntitySystem.Resolve&lt;T&gt;(EntityUid, out T?)
        /// </seealso>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Resolve(ref Entity<TComp1?> entity, bool logMissing = true)
        {
            return Resolve(entity.Owner, ref entity.Comp, logMissing);
        }

        /// <summary>
        ///     Gets <typeparamref name="TComp1"/> for an entity if it's present, or null if it's not.
        /// </summary>
        /// <param name="uid">The entity to do the lookup on.</param>
        /// <returns>The component, if it exists.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        [Pure]
        public TComp1? CompOrNull(EntityUid uid)
        {
            if (TryGetComponent(uid, out var comp))
                return comp;

            return default;
        }

        /// <inheritdoc cref="GetComponent"/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        [Pure]
        public TComp1 Comp(EntityUid uid)
        {
            return GetComponent(uid);
        }

        /// <summary>
        /// This method will always return <typeparamref name="TComp1"/> for a certain entity, adding it if it's not there already.
        /// </summary>
        /// <param name="uid">Entity to modify.</param>
        /// <returns>The component in question</returns>
        public TComp1 EnsureComp(EntityUid uid)
        {
            if (TryComp(uid, out var component))
            {
                // Check for deferred component removal.
                if (component.LifeStage <= ComponentLifeStage.Running)
                    return component;

                _entMan.RemoveComponent(uid, component);
            }

            return AddComp(uid);
        }

        /// <summary>
        /// This method will always return <typeparamref name="TComp1"/> for a certain entity, adding it if it's not there already.
        /// </summary>
        /// <param name="uid">Entity to modify.</param>
        /// <param name="comp">The output component after being ensured.</param>
        /// <returns>True if the component already existed</returns>
        public bool EnsureComp(EntityUid uid, out TComp1 comp)
        {
            if (TryComp(uid, out var currentComp))
            {
                // Check for deferred component removal.
                if (currentComp.LifeStage <= ComponentLifeStage.Running)
                {
                    comp = currentComp;
                    return true;
                }

                _entMan.RemoveComponent(uid, currentComp);
            }

            comp = AddComp(uid);
            return false;
        }

        /// <summary>
        /// This method will always return <typeparamref name="TComp1"/> for a certain entity, adding it if it's not there already.
        /// </summary>
        /// <param name="ent">Entity to modify.</param>
        /// <returns>True if the component already existed</returns>
        public bool EnsureComp(ref Entity<TComp1?> ent)
        {
            if (ent.Comp == null)
                return EnsureComp(ent.Owner, out ent.Comp);

            DebugTools.AssertOwner(ent, ent.Comp);

            // Check for deferred component removal.
            if (ent.Comp.LifeStage <= ComponentLifeStage.Running)
                return true;

            _entMan.RemoveComponent(ent, ent.Comp); // The non-query version doesn't do this for some reason, don't ask me why.
            ent.Comp = AddComp(ent);
            return false;
        }

        /// <summary>
        /// Removes the component with the specified reference type,
        /// Without needing to have the component itself.
        /// </summary>
        /// <param name="uid">Entity UID to modify.</param>
        public bool RemComp(EntityUid uid)
        {
            if (!TryComp(uid, out var comp))
                return false;

            _entMan.RemoveComponent(uid, comp);
            return true;
        }

        /// <summary>
        /// Immediately shuts down a component, but defers the removal and deletion until the end of the tick.
        /// Without needing to have the component itself.
        /// </summary>
        /// <param name="uid">Entity UID to modify.</param>
        public bool RemCompDeferred(EntityUid uid)
        {
            if (!TryComp(uid, out var comp))
                return false;

            _entMan.RemoveComponentDeferred(uid, comp);
            return true;
        }

        #region Internal

        /// <summary>
        /// Elides the component.Deleted check of <see cref="GetComponent"/>
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        [Pure]
        internal TComp1 GetComponentInternal(EntityUid uid)
        {
            if (_jaggedArray != null)
            {
                if (_jaggedArray.TryGetValue(uid.Id, out IComponent denseComp))
                    return (TComp1) denseComp;
            }
            else if (_traitDict.TryGetValue(uid, out var comp))
                return (TComp1) comp;

            throw new KeyNotFoundException($"Entity {uid} does not have a component of type {typeof(TComp1)}");
        }

        /// <summary>
        /// Elides the component.Deleted check of <see cref="TryGetComponent(System.Nullable{Robust.Shared.GameObjects.EntityUid},out TComp1?)"/>
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        [Pure]
        internal bool TryGetComponentInternal([NotNullWhen(true)] EntityUid? uid, [NotNullWhen(true)] out TComp1? component)
        {
            if (uid == null)
            {
                component = default;
                return false;
            }

            return TryGetComponentInternal(uid.Value, out component);
        }

        /// <summary>
        /// Elides the component.Deleted check of <see cref="TryGetComponent(System.Nullable{Robust.Shared.GameObjects.EntityUid},out TComp1?)"/>
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        [Pure]
        internal bool TryGetComponentInternal(EntityUid uid, [NotNullWhen(true)] out TComp1? component)
        {
            if (_jaggedArray != null)
            {
                if (_jaggedArray.TryGetValue(uid.Id, out IComponent denseComp))
                {
                    component = (TComp1) denseComp;
                    return true;
                }

                component = default;
                return false;
            }

            if (_traitDict.TryGetValue(uid, out var comp))
            {
                component = (TComp1) comp;
                return true;
            }

            component = default;
            return false;
        }

        /// <summary>
        /// Elides the component.Deleted check of <see cref="HasComponent(EntityUid)"/>
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        [Pure]
        internal bool HasComponentInternal(EntityUid uid)
        {
            if (_jaggedArray != null)
            {
                return _jaggedArray.TryGetValue(uid.Id, out IComponent denseComp) && !denseComp.Deleted;
            }

            return _traitDict.TryGetValue(uid, out var comp) && !comp.Deleted;
        }

        /// <summary>
        /// Elides the component.Deleted check of <see cref="Resolve(EntityUid,ref TComp1,bool)"/>
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        [Pure]
        internal bool ResolveInternal(EntityUid uid, [NotNullWhen(true)] ref TComp1? component, bool logMissing = true)
        {
            if (component != null)
            {
                DebugTools.AssertOwner(uid, component);
                return true;
            }

            if (_jaggedArray != null)
            {
                if (_jaggedArray.TryGetValue(uid.Id, out IComponent denseComp))
                {
                    component = (TComp1)denseComp;
                    return true;
                }
            }
            else if (_traitDict.TryGetValue(uid, out var comp))
            {
                component = (TComp1)comp;
                return true;
            }

            if (logMissing)
                _entMan.ResolveSawmill.Error($"Can't resolve \"{typeof(TComp1)}\" on entity {_entMan.ToPrettyString(uid)}!\n{new StackTrace(1, true)}");

            return false;
        }
        /// <summary>
        /// Elides the component.Deleted check of <see cref="CompOrNull"/>
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        [Pure]
        internal TComp1? CompOrNullInternal(EntityUid uid)
        {
            if (TryGetComponent(uid, out var comp))
                return comp;

            return default;
        }

        #endregion

        private TComp1 AddComp(EntityUid uid) // Convenience function for query methods, shouldn't be used by consumers since they can use proper AddComponent.
        {
            var comp = _entMan.ComponentFactory.GetComponent(CompIdx.Index<TComp1>());
            _entMan.AddComponent(uid, comp);
            return (TComp1)comp;
        }
    }

    #region ComponentRegistry Query

    /// <summary>
    /// Returns entities that match the ComponentRegistry.
    /// </summary>
    public struct CompRegistryEntityEnumerator : IDisposable
    {
        private IEntityManager _entManager;

        private Dictionary<EntityUid, IComponent>.Enumerator _traitDict;
        private ComponentRegistry _registry;

        public CompRegistryEntityEnumerator(
            IEntityManager entManager,
            Dictionary<EntityUid, IComponent> traitDict, ComponentRegistry registry)
        {
            _entManager = entManager;
            _traitDict = traitDict.GetEnumerator();
            _registry = registry;
        }

        public bool MoveNext(out EntityUid uid)
        {
            while (true)
            {
                if (!_traitDict.MoveNext())
                {
                    uid = default;
                    return false;
                }

                var current = _traitDict.Current;

                if (current.Value.Deleted)
                {
                    continue;
                }

                var idx = -1;
                var found = true;

                foreach (var comp in _registry)
                {
                    idx++;

                    // First one is us
                    if (idx == 0)
                        continue;

                    if (!_entManager.TryGetComponent(current.Key, comp.Value.Component.GetType(), out var nextComp) ||
                        nextComp.Deleted)
                    {
                        found = false;
                        break;
                    }
                }

                if (!found)
                    continue;

                uid = current.Key;
                return true;
            }
        }

        public void Dispose()
        {
            _traitDict.Dispose();
        }
    }

    /// <summary>
    /// Non-generic version of <see cref="AllEntityQueryEnumerator{TComp1}"/>
    /// </summary>
    public struct ComponentQueryEnumerator : IDisposable
    {
        private Dictionary<EntityUid, IComponent>.Enumerator _traitDict;

        public ComponentQueryEnumerator(
            Dictionary<EntityUid, IComponent> traitDict)
        {
            _traitDict = traitDict.GetEnumerator();
        }

        public bool MoveNext(out EntityUid uid, [NotNullWhen(true)] out IComponent? comp1)
        {
            while (true)
            {
                if (!_traitDict.MoveNext())
                {
                    uid = default;
                    comp1 = default;
                    return false;
                }

                var current = _traitDict.Current;

                if (current.Value.Deleted)
                {
                    continue;
                }

                uid = current.Key;
                comp1 = current.Value;
                return true;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool MoveNext([NotNullWhen(true)] out IComponent? comp1)
        {
            return MoveNext(out _, out comp1);
        }

        public void Dispose()
        {
            _traitDict.Dispose();
        }
    }
    #endregion

    #region Query

    /// <summary>
    ///     Iterates all entities that have the given components, including the components themselves, but only if
    ///     the entity they're on is not <see cref="EntitySystem.Paused">Paused</see>.
    /// </summary>
    /// <remarks>
    /// <para>
    ///     Internally, checks for what components exist are done in the order of the generics, so the least frequently
    ///     occurring component should always be the first argument, and so on.
    /// </para>
    /// <para>
    ///     This type exists for <b>up to</b> four components, TComp1 through TComp4, as generic arguments.
    /// </para>
    /// </remarks>
    /// <example>
    ///     <code>
    ///         // within a system.
    ///         var enumerator = EntityQueryEnumerator&lt;TransformComponent&gt;();
    ///         <br/>
    ///         while (enumerator.MoveNext(out var ent, out var xform))
    ///         {
    ///             // ... do work with the entity we just found.
    ///         }
    ///     </code>
    /// </example>
    /// <seealso cref="M:Robust.Shared.GameObjects.EntitySystem.EntityQueryEnumerator``1">
    ///     EntitySystem.EntityQueryEnumerator&lt;TComp1, ...&gt;()
    /// </seealso>
    /// <seealso cref="M:Robust.Shared.GameObjects.IEntityManager.EntityQueryEnumerator``1">
    ///     IEntityManager.EntityQueryEnumerator&lt;TComp1, ...&gt;()
    /// </seealso>
    public struct EntityQueryEnumerator<TComp1> : IDisposable
        where TComp1 : IComponent
    {
        private Dictionary<EntityUid, IComponent>.Enumerator _traitDict;
        private readonly EntityQuery<MetaDataComponent> _metaQuery;
        private readonly SparseJaggedArray<IComponent>? _jaggedArray;

        public EntityQueryEnumerator(
            Dictionary<EntityUid, IComponent> traitDict,
            EntityQuery<MetaDataComponent> metaQuery,
            SparseJaggedArray<IComponent>? jaggedArray = null)
        {
            _traitDict = traitDict.GetEnumerator();
            _metaQuery = metaQuery;
            _jaggedArray = jaggedArray;
        }

        /// <summary>
        ///     Provides the next entity and component in the enumerator, if there are still more to iterate through.
        /// </summary>
        /// <param name="uid">The found entity, if any.</param>
        /// <param name="comp1">A component on the found entity.</param>
        /// <returns>Whether the enumerator was empty (and as such no entity nor component were returned)</returns>
        public bool MoveNext(out EntityUid uid, [NotNullWhen(true)] out TComp1? comp1)
        {
            while (true)
            {
                if (!_traitDict.MoveNext())
                {
                    uid = default;
                    comp1 = default;
                    return false;
                }

                var current = _traitDict.Current;

                if (current.Value.Deleted)
                {
                    continue;
                }

                if (!_metaQuery.TryGetComponentInternal(current.Key, out var metaComp) || metaComp.EntityPaused)
                {
                    continue;
                }

                uid = current.Key;
                comp1 = (TComp1)current.Value;
                return true;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool MoveNext([NotNullWhen(true)] out TComp1? comp1)
        {
            return MoveNext(out _, out comp1);
        }

        public void Dispose()
        {
            _traitDict.Dispose();
        }

        public Enumerator GetEnumerator()
        {
            return new Enumerator(this);
        }

        public struct Enumerator(EntityQueryEnumerator<TComp1> enumerator)
        {
            private EntityQueryEnumerator<TComp1> _enumerator = enumerator;

            public Entity<TComp1> Current { get; private set; }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public bool MoveNext()
            {
                if (!_enumerator.MoveNext(out var id, out var comp))
                    return false;

                Current = (id, comp);
                return true;
            }
        }
    }

    /// <inheritdoc cref="EntityQueryEnumerator{TComp1}"/>
    public struct EntityQueryEnumerator<TComp1, TComp2> : IDisposable
        where TComp1 : IComponent
        where TComp2 : IComponent
    {
        private Dictionary<EntityUid, IComponent>.Enumerator _traitDict;
        private readonly Dictionary<EntityUid, IComponent> _traitDict2;
        private readonly EntityQuery<MetaDataComponent> _metaQuery;
        private readonly SparseJaggedArray<IComponent>? _jaggedArray1;
        private readonly SparseJaggedArray<IComponent>? _jaggedArray2;

        public EntityQueryEnumerator(
            Dictionary<EntityUid, IComponent> traitDict,
            Dictionary<EntityUid, IComponent> traitDict2,
            EntityQuery<MetaDataComponent> metaQuery,
            SparseJaggedArray<IComponent>? jaggedArray1 = null,
            SparseJaggedArray<IComponent>? jaggedArray2 = null)
        {
            _traitDict = traitDict.GetEnumerator();
            _traitDict2 = traitDict2;
            _metaQuery = metaQuery;
            _jaggedArray1 = jaggedArray1;
            _jaggedArray2 = jaggedArray2;
        }

        /// <inheritdoc cref="M:Robust.Shared.GameObjects.EntityQueryEnumerator`1.MoveNext(Robust.Shared.GameObjects.EntityUid@,`0@)"/>
        /// <param name="comp2">A component on the found entity.</param>
        public bool MoveNext(out EntityUid uid, [NotNullWhen(true)] out TComp1? comp1, [NotNullWhen(true)] out TComp2? comp2)
        {
            while (true)
            {
                if (!_traitDict.MoveNext())
                {
                    uid = default;
                    comp1 = default;
                    comp2 = default;
                    return false;
                }

                var current = _traitDict.Current;

                if (current.Value.Deleted)
                {
                    continue;
                }

                if (!_metaQuery.TryGetComponentInternal(current.Key, out var metaComp) || metaComp.EntityPaused)
                {
                    continue;
                }

                if (!_traitDict2.TryGetValue(current.Key, out var comp2Obj) || comp2Obj.Deleted)
                {
                    continue;
                }

                uid = current.Key;
                comp1 = (TComp1)current.Value;
                comp2 = (TComp2)comp2Obj;
                return true;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool MoveNext([NotNullWhen(true)] out TComp1? comp1, [NotNullWhen(true)] out TComp2? comp2)
        {
            return MoveNext(out _, out comp1, out comp2);
        }

        public void Dispose()
        {
            _traitDict.Dispose();
        }

        public Enumerator GetEnumerator()
        {
            return new Enumerator(this);
        }

        public struct Enumerator(EntityQueryEnumerator<TComp1, TComp2> enumerator)
        {
            private EntityQueryEnumerator<TComp1, TComp2> _enumerator = enumerator;

            public Entity<TComp1, TComp2> Current { get; private set; }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public bool MoveNext()
            {
                if (!_enumerator.MoveNext(out var id, out var comp1, out var comp2))
                    return false;

                Current = (id, comp1, comp2);
                return true;
            }
        }
    }

    /// <inheritdoc cref="EntityQueryEnumerator{TComp1}"/>
    public struct EntityQueryEnumerator<TComp1, TComp2, TComp3> : IDisposable
        where TComp1 : IComponent
        where TComp2 : IComponent
        where TComp3 : IComponent
    {
        private Dictionary<EntityUid, IComponent>.Enumerator _traitDict;
        private readonly Dictionary<EntityUid, IComponent> _traitDict2;
        private readonly Dictionary<EntityUid, IComponent> _traitDict3;
        private readonly EntityQuery<MetaDataComponent> _metaQuery;
        private readonly SparseJaggedArray<IComponent>? _jaggedArray1;
        private readonly SparseJaggedArray<IComponent>? _jaggedArray2;
        private readonly SparseJaggedArray<IComponent>? _jaggedArray3;

        public EntityQueryEnumerator(
            Dictionary<EntityUid, IComponent> traitDict,
            Dictionary<EntityUid, IComponent> traitDict2,
            Dictionary<EntityUid, IComponent> traitDict3,
            EntityQuery<MetaDataComponent> metaQuery,
            SparseJaggedArray<IComponent>? jaggedArray1 = null,
            SparseJaggedArray<IComponent>? jaggedArray2 = null,
            SparseJaggedArray<IComponent>? jaggedArray3 = null)
        {
            _traitDict = traitDict.GetEnumerator();
            _traitDict2 = traitDict2;
            _traitDict3 = traitDict3;
            _metaQuery = metaQuery;
            _jaggedArray1 = jaggedArray1;
            _jaggedArray2 = jaggedArray2;
            _jaggedArray3 = jaggedArray3;
        }

        /// <inheritdoc cref="M:Robust.Shared.GameObjects.EntityQueryEnumerator`1.MoveNext(Robust.Shared.GameObjects.EntityUid@,`0@)"/>
        /// <param name="comp2">A component on the found entity.</param>
        /// <param name="comp3">A component on the found entity.</param>
        public bool MoveNext(out EntityUid uid, [NotNullWhen(true)] out TComp1? comp1, [NotNullWhen(true)] out TComp2? comp2, [NotNullWhen(true)] out TComp3? comp3)
        {
            while (true)
            {
                if (!_traitDict.MoveNext())
                {
                    uid = default;
                    comp1 = default;
                    comp2 = default;
                    comp3 = default;
                    return false;
                }

                var current = _traitDict.Current;

                if (current.Value.Deleted)
                {
                    continue;
                }

                if (!_metaQuery.TryGetComponentInternal(current.Key, out var metaComp) || metaComp.EntityPaused)
                {
                    continue;
                }

                if (!_traitDict2.TryGetValue(current.Key, out var comp2Obj) || comp2Obj.Deleted)
                {
                    continue;
                }

                if (!_traitDict3.TryGetValue(current.Key, out var comp3Obj) || comp3Obj.Deleted)
                {
                    continue;
                }

                uid = current.Key;
                comp1 = (TComp1)current.Value;
                comp2 = (TComp2)comp2Obj;
                comp3 = (TComp3)comp3Obj;
                return true;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool MoveNext(
            [NotNullWhen(true)] out TComp1? comp1,
            [NotNullWhen(true)] out TComp2? comp2,
            [NotNullWhen(true)] out TComp3? comp3)
        {
            return MoveNext(out _, out comp1, out comp2, out comp3);
        }

        public void Dispose()
        {
            _traitDict.Dispose();
        }

        public Enumerator GetEnumerator()
        {
            return new Enumerator(this);
        }

        public struct Enumerator(EntityQueryEnumerator<TComp1, TComp2, TComp3> enumerator)
        {
            private EntityQueryEnumerator<TComp1, TComp2, TComp3> _enumerator = enumerator;

            public Entity<TComp1, TComp2, TComp3> Current { get; private set; }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public bool MoveNext()
            {
                if (!_enumerator.MoveNext(out var id, out var comp1, out var comp2, out var comp3))
                    return false;

                Current = (id, comp1, comp2, comp3);
                return true;
            }
        }
    }

    /// <inheritdoc cref="EntityQueryEnumerator{TComp1}"/>
    public struct EntityQueryEnumerator<TComp1, TComp2, TComp3, TComp4> : IDisposable
        where TComp1 : IComponent
        where TComp2 : IComponent
        where TComp3 : IComponent
        where TComp4 : IComponent
    {
        private Dictionary<EntityUid, IComponent>.Enumerator _traitDict;
        private readonly Dictionary<EntityUid, IComponent> _traitDict2;
        private readonly Dictionary<EntityUid, IComponent> _traitDict3;
        private readonly Dictionary<EntityUid, IComponent> _traitDict4;
        private readonly EntityQuery<MetaDataComponent> _metaQuery;
        private readonly SparseJaggedArray<IComponent>? _jaggedArray1;
        private readonly SparseJaggedArray<IComponent>? _jaggedArray2;
        private readonly SparseJaggedArray<IComponent>? _jaggedArray3;
        private readonly SparseJaggedArray<IComponent>? _jaggedArray4;

        public EntityQueryEnumerator(
            Dictionary<EntityUid, IComponent> traitDict,
            Dictionary<EntityUid, IComponent> traitDict2,
            Dictionary<EntityUid, IComponent> traitDict3,
            Dictionary<EntityUid, IComponent> traitDict4,
            EntityQuery<MetaDataComponent> metaQuery,
            SparseJaggedArray<IComponent>? jaggedArray1 = null,
            SparseJaggedArray<IComponent>? jaggedArray2 = null,
            SparseJaggedArray<IComponent>? jaggedArray3 = null,
            SparseJaggedArray<IComponent>? jaggedArray4 = null)
        {
            _traitDict = traitDict.GetEnumerator();
            _traitDict2 = traitDict2;
            _traitDict3 = traitDict3;
            _traitDict4 = traitDict4;
            _metaQuery = metaQuery;
            _jaggedArray1 = jaggedArray1;
            _jaggedArray2 = jaggedArray2;
            _jaggedArray3 = jaggedArray3;
            _jaggedArray4 = jaggedArray4;
        }

        /// <inheritdoc cref="M:Robust.Shared.GameObjects.EntityQueryEnumerator`1.MoveNext(Robust.Shared.GameObjects.EntityUid@,`0@)"/>
        /// <param name="comp2">A component on the found entity.</param>
        /// <param name="comp3">A component on the found entity.</param>
        /// <param name="comp4">A component on the found entity.</param>
        public bool MoveNext(out EntityUid uid, [NotNullWhen(true)] out TComp1? comp1, [NotNullWhen(true)] out TComp2? comp2, [NotNullWhen(true)] out TComp3? comp3, [NotNullWhen(true)] out TComp4? comp4)
        {
            while (true)
            {
                if (!_traitDict.MoveNext())
                {
                    uid = default;
                    comp1 = default;
                    comp2 = default;
                    comp3 = default;
                    comp4 = default;
                    return false;
                }

                var current = _traitDict.Current;

                if (current.Value.Deleted)
                {
                    continue;
                }

                if (!_metaQuery.TryGetComponentInternal(current.Key, out var metaComp) || metaComp.EntityPaused)
                {
                    continue;
                }

                if (!_traitDict2.TryGetValue(current.Key, out var comp2Obj) || comp2Obj.Deleted)
                {
                    continue;
                }

                if (!_traitDict3.TryGetValue(current.Key, out var comp3Obj) || comp3Obj.Deleted)
                {
                    continue;
                }

                if (!_traitDict4.TryGetValue(current.Key, out var comp4Obj) || comp4Obj.Deleted)
                {
                    continue;
                }

                uid = current.Key;
                comp1 = (TComp1)current.Value;
                comp2 = (TComp2)comp2Obj;
                comp3 = (TComp3)comp3Obj;
                comp4 = (TComp4)comp4Obj;
                return true;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool MoveNext(
            [NotNullWhen(true)] out TComp1? comp1,
            [NotNullWhen(true)] out TComp2? comp2,
            [NotNullWhen(true)] out TComp3? comp3,
            [NotNullWhen(true)] out TComp4? comp4)
        {
            return MoveNext(out _, out comp1, out comp2, out comp3, out comp4);
        }

        public void Dispose()
        {
            _traitDict.Dispose();
        }

        public Enumerator GetEnumerator()
        {
            return new Enumerator(this);
        }

        public struct Enumerator(EntityQueryEnumerator<TComp1, TComp2, TComp3, TComp4> enumerator)
        {
            private EntityQueryEnumerator<TComp1, TComp2, TComp3, TComp4> _enumerator = enumerator;

            public Entity<TComp1, TComp2, TComp3, TComp4> Current { get; private set; }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public bool MoveNext()
            {
                if (!_enumerator.MoveNext(out var id, out var comp1, out var comp2, out var comp3, out var comp4))
                    return false;

                Current = (id, comp1, comp2, comp3, comp4);
                return true;
            }
        }
    }

    #endregion

    #region All query

    /// <summary>
    ///     Iterates all entities that have the given components, including the components themselves, regardless
    ///     of if the entity is <see cref="EntitySystem.Paused">Paused</see>.
    /// </summary>
    /// <remarks>
    /// <para>
    ///     Internally, checks for what components exist are done in the order of the generics, so the least frequently
    ///     occurring component should always be the first argument, and so on.
    /// </para>
    /// <para>
    ///     This type exists for <b>up to</b> four components, TComp1 through TComp4, as generic arguments.
    /// </para>
    /// </remarks>
    /// <example>
    ///     <code>
    ///         // within a system.
    ///         var enumerator = AllEntityQueryEnumerator&lt;TransformComponent&gt;();
    ///         <br/>
    ///         while (enumerator.MoveNext(out var ent, out var xform))
    ///         {
    ///             // ... do work with the entity we just found.
    ///         }
    ///     </code>
    /// </example>
    /// <seealso cref="M:Robust.Shared.GameObjects.EntitySystem.AllEntityQuery``1">
    ///     EntitySystem.AllEntityQuery&lt;TComp1, ...&gt;()
    /// </seealso>
    /// <seealso cref="M:Robust.Shared.GameObjects.IEntityManager.AllEntityQueryEnumerator``1">
    ///     IEntityManager.AllEntityQueryEnumerator&lt;TComp1, ...&gt;()
    /// </seealso>
    public struct AllEntityQueryEnumerator<TComp1> : IDisposable
        where TComp1 : IComponent
    {
        private Dictionary<EntityUid, IComponent>.Enumerator _traitDict;
        private readonly SparseJaggedArray<IComponent>? _jaggedArray;

        public AllEntityQueryEnumerator(
            Dictionary<EntityUid, IComponent> traitDict,
            SparseJaggedArray<IComponent>? jaggedArray = null)
        {
            _traitDict = traitDict.GetEnumerator();
            _jaggedArray = jaggedArray;
        }

        /// <inheritdoc cref="M:Robust.Shared.GameObjects.EntityQueryEnumerator`1.MoveNext(Robust.Shared.GameObjects.EntityUid@,`0@)"/>
        public bool MoveNext(out EntityUid uid, [NotNullWhen(true)] out TComp1? comp1)
        {
            while (true)
            {
                if (!_traitDict.MoveNext())
                {
                    uid = default;
                    comp1 = default;
                    return false;
                }

                var current = _traitDict.Current;

                if (current.Value.Deleted)
                {
                    continue;
                }

                uid = current.Key;
                comp1 = (TComp1)current.Value;
                return true;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool MoveNext([NotNullWhen(true)] out TComp1? comp1)
        {
            return MoveNext(out _, out comp1);
        }

        public void Dispose()
        {
            _traitDict.Dispose();
        }

        public Enumerator GetEnumerator()
        {
            return new Enumerator(this);
        }

        public struct Enumerator(AllEntityQueryEnumerator<TComp1> enumerator)
        {
            private AllEntityQueryEnumerator<TComp1> _enumerator = enumerator;

            public Entity<TComp1> Current { get; private set; }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public bool MoveNext()
            {
                if (!_enumerator.MoveNext(out var id, out var comp))
                    return false;

                Current = (id, comp);
                return true;
            }
        }
    }

    /// <inheritdoc cref="AllEntityQueryEnumerator{TComp1}"/>
    public struct AllEntityQueryEnumerator<TComp1, TComp2> : IDisposable
        where TComp1 : IComponent
        where TComp2 : IComponent
    {
        private Dictionary<EntityUid, IComponent>.Enumerator _traitDict;
        private readonly Dictionary<EntityUid, IComponent> _traitDict2;
        private readonly SparseJaggedArray<IComponent>? _jaggedArray1;
        private readonly SparseJaggedArray<IComponent>? _jaggedArray2;

        public AllEntityQueryEnumerator(
            Dictionary<EntityUid, IComponent> traitDict,
            Dictionary<EntityUid, IComponent> traitDict2,
            SparseJaggedArray<IComponent>? jaggedArray1 = null,
            SparseJaggedArray<IComponent>? jaggedArray2 = null)
        {
            _traitDict = traitDict.GetEnumerator();
            _traitDict2 = traitDict2;
            _jaggedArray1 = jaggedArray1;
            _jaggedArray2 = jaggedArray2;
        }

        /// <inheritdoc cref="M:Robust.Shared.GameObjects.EntityQueryEnumerator`2.MoveNext(Robust.Shared.GameObjects.EntityUid@,`0@,`1@)"/>
        public bool MoveNext(out EntityUid uid, [NotNullWhen(true)] out TComp1? comp1, [NotNullWhen(true)] out TComp2? comp2)
        {
            while (true)
            {
                if (!_traitDict.MoveNext())
                {
                    uid = default;
                    comp1 = default;
                    comp2 = default;
                    return false;
                }

                var current = _traitDict.Current;

                if (current.Value.Deleted)
                {
                    continue;
                }

                if (!_traitDict2.TryGetValue(current.Key, out var comp2Obj) || comp2Obj.Deleted)
                {
                    continue;
                }

                uid = current.Key;
                comp1 = (TComp1)current.Value;
                comp2 = (TComp2)comp2Obj;
                return true;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool MoveNext([NotNullWhen(true)] out TComp1? comp1, [NotNullWhen(true)] out TComp2? comp2)
        {
            return MoveNext(out _, out comp1, out comp2);
        }

        public void Dispose()
        {
            _traitDict.Dispose();
        }

        public Enumerator GetEnumerator()
        {
            return new Enumerator(this);
        }

        public struct Enumerator(AllEntityQueryEnumerator<TComp1, TComp2> enumerator)
        {
            private AllEntityQueryEnumerator<TComp1, TComp2> _enumerator = enumerator;

            public Entity<TComp1, TComp2> Current { get; private set; }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public bool MoveNext()
            {
                if (!_enumerator.MoveNext(out var id, out var comp1, out var comp2))
                    return false;

                Current = (id, comp1, comp2);
                return true;
            }
        }
    }

    /// <inheritdoc cref="AllEntityQueryEnumerator{TComp1}"/>
    public struct AllEntityQueryEnumerator<TComp1, TComp2, TComp3> : IDisposable
        where TComp1 : IComponent
        where TComp2 : IComponent
        where TComp3 : IComponent
    {
        private Dictionary<EntityUid, IComponent>.Enumerator _traitDict;
        private readonly Dictionary<EntityUid, IComponent> _traitDict2;
        private readonly Dictionary<EntityUid, IComponent> _traitDict3;
        private readonly SparseJaggedArray<IComponent>? _jaggedArray1;
        private readonly SparseJaggedArray<IComponent>? _jaggedArray2;
        private readonly SparseJaggedArray<IComponent>? _jaggedArray3;

        public AllEntityQueryEnumerator(
            Dictionary<EntityUid, IComponent> traitDict,
            Dictionary<EntityUid, IComponent> traitDict2,
            Dictionary<EntityUid, IComponent> traitDict3,
            SparseJaggedArray<IComponent>? jaggedArray1 = null,
            SparseJaggedArray<IComponent>? jaggedArray2 = null,
            SparseJaggedArray<IComponent>? jaggedArray3 = null)
        {
            _traitDict = traitDict.GetEnumerator();
            _traitDict2 = traitDict2;
            _traitDict3 = traitDict3;
            _jaggedArray1 = jaggedArray1;
            _jaggedArray2 = jaggedArray2;
            _jaggedArray3 = jaggedArray3;
        }

        /// <inheritdoc cref="M:Robust.Shared.GameObjects.EntityQueryEnumerator`3.MoveNext(Robust.Shared.GameObjects.EntityUid@,`0@,`1@,`2@)"/>
        public bool MoveNext(out EntityUid uid, [NotNullWhen(true)] out TComp1? comp1, [NotNullWhen(true)] out TComp2? comp2, [NotNullWhen(true)] out TComp3? comp3)
        {
            while (true)
            {
                if (!_traitDict.MoveNext())
                {
                    uid = default;
                    comp1 = default;
                    comp2 = default;
                    comp3 = default;
                    return false;
                }

                var current = _traitDict.Current;

                if (current.Value.Deleted)
                {
                    continue;
                }

                if (!_traitDict2.TryGetValue(current.Key, out var comp2Obj) || comp2Obj.Deleted)
                {
                    continue;
                }

                if (!_traitDict3.TryGetValue(current.Key, out var comp3Obj) || comp3Obj.Deleted)
                {
                    continue;
                }

                uid = current.Key;
                comp1 = (TComp1)current.Value;
                comp2 = (TComp2)comp2Obj;
                comp3 = (TComp3)comp3Obj;
                return true;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool MoveNext(
            [NotNullWhen(true)] out TComp1? comp1,
            [NotNullWhen(true)] out TComp2? comp2,
            [NotNullWhen(true)] out TComp3? comp3)
        {
            return MoveNext(out _, out comp1, out comp2, out comp3);
        }

        public void Dispose()
        {
            _traitDict.Dispose();
        }

        public Enumerator GetEnumerator()
        {
            return new Enumerator(this);
        }

        public struct Enumerator(AllEntityQueryEnumerator<TComp1, TComp2, TComp3> enumerator)
        {
            private AllEntityQueryEnumerator<TComp1, TComp2, TComp3> _enumerator = enumerator;

            public Entity<TComp1, TComp2, TComp3> Current { get; private set; }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public bool MoveNext()
            {
                if (!_enumerator.MoveNext(out var id, out var comp1, out var comp2, out var comp3))
                    return false;

                Current = (id, comp1, comp2, comp3);
                return true;
            }
        }
    }

    /// <inheritdoc cref="AllEntityQueryEnumerator{TComp1}"/>
    public struct AllEntityQueryEnumerator<TComp1, TComp2, TComp3, TComp4> : IDisposable
        where TComp1 : IComponent
        where TComp2 : IComponent
        where TComp3 : IComponent
        where TComp4 : IComponent
    {
        private Dictionary<EntityUid, IComponent>.Enumerator _traitDict;
        private readonly Dictionary<EntityUid, IComponent> _traitDict2;
        private readonly Dictionary<EntityUid, IComponent> _traitDict3;
        private readonly Dictionary<EntityUid, IComponent> _traitDict4;
        private readonly SparseJaggedArray<IComponent>? _jaggedArray1;
        private readonly SparseJaggedArray<IComponent>? _jaggedArray2;
        private readonly SparseJaggedArray<IComponent>? _jaggedArray3;
        private readonly SparseJaggedArray<IComponent>? _jaggedArray4;

        public AllEntityQueryEnumerator(
            Dictionary<EntityUid, IComponent> traitDict,
            Dictionary<EntityUid, IComponent> traitDict2,
            Dictionary<EntityUid, IComponent> traitDict3,
            Dictionary<EntityUid, IComponent> traitDict4,
            SparseJaggedArray<IComponent>? jaggedArray1 = null,
            SparseJaggedArray<IComponent>? jaggedArray2 = null,
            SparseJaggedArray<IComponent>? jaggedArray3 = null,
            SparseJaggedArray<IComponent>? jaggedArray4 = null)
        {
            _traitDict = traitDict.GetEnumerator();
            _traitDict2 = traitDict2;
            _traitDict3 = traitDict3;
            _traitDict4 = traitDict4;
            _jaggedArray1 = jaggedArray1;
            _jaggedArray2 = jaggedArray2;
            _jaggedArray3 = jaggedArray3;
            _jaggedArray4 = jaggedArray4;
        }

        /// <inheritdoc cref="M:Robust.Shared.GameObjects.EntityQueryEnumerator`4.MoveNext(Robust.Shared.GameObjects.EntityUid@,`0@,`1@,`2@,`3@)"/>
        public bool MoveNext(out EntityUid uid, [NotNullWhen(true)] out TComp1? comp1, [NotNullWhen(true)] out TComp2? comp2, [NotNullWhen(true)] out TComp3? comp3, [NotNullWhen(true)] out TComp4? comp4)
        {
            while (true)
            {
                if (!_traitDict.MoveNext())
                {
                    uid = default;
                    comp1 = default;
                    comp2 = default;
                    comp3 = default;
                    comp4 = default;
                    return false;
                }

                var current = _traitDict.Current;

                if (current.Value.Deleted)
                {
                    continue;
                }

                if (!_traitDict2.TryGetValue(current.Key, out var comp2Obj) || comp2Obj.Deleted)
                {
                    continue;
                }

                if (!_traitDict3.TryGetValue(current.Key, out var comp3Obj) || comp3Obj.Deleted)
                {
                    continue;
                }

                if (!_traitDict4.TryGetValue(current.Key, out var comp4Obj) || comp4Obj.Deleted)
                {
                    continue;
                }

                uid = current.Key;
                comp1 = (TComp1)current.Value;
                comp2 = (TComp2)comp2Obj;
                comp3 = (TComp3)comp3Obj;
                comp4 = (TComp4)comp4Obj;
                return true;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool MoveNext(
            [NotNullWhen(true)] out TComp1? comp1,
            [NotNullWhen(true)] out TComp2? comp2,
            [NotNullWhen(true)] out TComp3? comp3,
            [NotNullWhen(true)] out TComp4? comp4)
        {
            return MoveNext(out _, out comp1, out comp2, out comp3, out comp4);
        }

        public void Dispose()
        {
            _traitDict.Dispose();
        }

        public Enumerator GetEnumerator()
        {
            return new Enumerator(this);
        }

        public struct Enumerator(AllEntityQueryEnumerator<TComp1, TComp2, TComp3, TComp4> enumerator)
        {
            private AllEntityQueryEnumerator<TComp1, TComp2, TComp3, TComp4> _enumerator = enumerator;

            public Entity<TComp1, TComp2, TComp3, TComp4> Current { get; private set; }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public bool MoveNext()
            {
                if (!_enumerator.MoveNext(out var id, out var comp1, out var comp2, out var comp3, out var comp4))
                    return false;

                Current = (id, comp1, comp2, comp3, comp4);
                return true;
            }
        }
    }

    #endregion
}
