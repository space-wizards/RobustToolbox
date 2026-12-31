using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Robust.Shared.Collections;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.GameStates;
using Robust.Shared.IoC;
using Robust.Shared.Map;
using Robust.Shared.Utility;
using static Robust.Shared.Containers.ContainerManagerComponent;

namespace Robust.Client.GameObjects;

public sealed partial class ContainerSystem : SharedContainerSystem
{
    [Dependency] private IDynamicTypeFactoryInternal _dynFactory = default!;
    [Dependency] private PointLightSystem _lightSys = default!;
    [Dependency] private SpriteSystem _sprite = default!;
    [Dependency] private SharedTransformSystem _xformSys = default!;

    [Dependency] private EntityQuery<PointLightComponent> _pointLightQuery = default!;
    [Dependency] private EntityQuery<SpriteComponent> _spriteQuery = default!;

    private readonly HashSet<EntityUid> _updateQueue = new();

    public readonly Dictionary<NetEntity, BaseContainer> PvsDetachedEntities = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ContainerManagerComponent, ComponentHandleState>(HandleComponentState);

        UpdatesBefore.Add(typeof(SpriteSystem));
    }

    protected override void ValidateMissingEntity(EntityUid uid, BaseContainer cont, EntityUid missing)
    {
        var netEntity = GetNetEntity(missing);
        DebugTools.Assert(PvsDetachedEntities.TryGetValue(netEntity, out var expectedContainer) && expectedContainer == cont && cont.PvsDetachedEntities.Contains(netEntity));
    }

    public override void ShutdownContainer(BaseContainer container)
    {
        foreach (var ent in container.PvsDetachedEntities)
        {
            if (PvsDetachedEntities.Remove(ent, out var c))
                DebugTools.Assert(c == container);
        }

        var contained = new ValueList<EntityUid>(container.ContainedEntities);
        base.ShutdownContainer(container);

        foreach (var entity in contained.Span)
        {
            DetachIfOutOfPvs(entity);
        }
    }

    private void HandleComponentState(EntityUid uid, ContainerManagerComponent component, ref ComponentHandleState args)
    {
        if (args.Current is not ContainerManagerComponentState cast)
            return;

        var xform = TransformQuery.GetComponent(uid);

        // Delete now-gone containers.
        var toDelete = new ValueList<string>();
        foreach (var (id, container) in component.Containers)
        {
            if (cast.Containers.TryGetValue(id, out var castContainer))
            {
                DebugTools.Assert(castContainer.ContainerType == container.GetType().Name);
                continue;
            }

            foreach (var entity in container.ContainedEntities.ToArray())
            {
                RemoveFromState(entity, container);
            }

            ShutdownContainer(container);
            toDelete.Add(id);
        }

        foreach (var dead in toDelete.Span)
        {
            component.Containers.Remove(dead);
        }

        // Add new containers and update existing contents.

        foreach (var (id, data) in cast.Containers)
        {
            if (!component.Containers.TryGetValue(id, out var container))
            {
                var type = data.ContainerType switch
                {
                    nameof(Container) => typeof(Container),
                    nameof(ContainerSlot) => typeof(ContainerSlot),
                    _ => null,
                };
                container = _dynFactory.CreateInstanceUnchecked<BaseContainer>(type!, inject: false);
                container.Init(this, id, (uid, component));
                component.Containers.Add(id, container);
            }

            DebugTools.Assert(container.ID == id);
            container.ShowContents = data.ShowContents;
            container.OccludesLight = data.OccludesLight;

            // Remove gone entities.
            var toRemove = new ValueList<EntityUid>();

            DebugTools.Assert(!container.Contains(EntityUid.Invalid));

            var stateNetEnts = data.ContainedEntities;
            var stateEnts = GetEntityArray(stateNetEnts); // No need to ensure entities.

            foreach (var entity in container.ContainedEntities)
            {
                if (!stateEnts.Contains(entity))
                    toRemove.Add(entity);
            }

            foreach (var entity in toRemove.Span)
            {
                RemoveFromState(entity, container);
            }

            // Remove PVS-detached entities that have been removed from the container.
            var removedDetached = new ValueList<NetEntity>();
            foreach (var netEntity in container.PvsDetachedEntities)
            {
                if (!stateNetEnts.Contains(netEntity))
                    removedDetached.Add(netEntity);
            }

            foreach (var entityUid in removedDetached.Span)
            {
                RemovePvsDetachedEntity(entityUid, out _);
            }

            // Add new entities.
            for (var i = 0; i < stateNetEnts.Length; i++)
            {
                var entity = stateEnts[i];
                var netEnt = stateNetEnts[i];
                if (!entity.IsValid())
                {
                    DebugTools.Assert(netEnt.IsValid());
                    EnsureEntity<ContainerManagerComponent>(netEnt, uid);
                    continue;
                }

                var meta = MetaData(entity);
                DebugTools.Assert(meta.NetEntity == netEnt);

                // If an entity is currently in the shadow realm, it means we probably left PVS and are now getting
                // back into range. We do not want to directly insert this entity, as IF the container and entity
                // transform states did not get sent simultaneously, the entity's transform will be modified by the
                // insert operation. This means it will then be reset to the shadow realm, causing it to be ejected
                // from the container. It would then subsequently be parented to the container without ever being
                // re-inserted, leading to the client seeing what should be hidden entities attached to
                // containers/players.
                if ((meta.Flags & MetaDataFlags.Detached) != 0)
                {
                    // Contained entities stay in their containers when they leave PVS.
                    if (!container.Contains(entity))
                        AddPvsDetachedEntity(netEnt, container);

                    continue;
                }

                if (container.Contains(entity))
                    continue;

                RemovePvsDetachedEntity(netEnt, out _);
                Insert(
                    (entity, TransformQuery.GetComponent(entity), MetaQuery.GetComponent(entity), null),
                    container,
                    xform,
                    force: true
                );

                DebugTools.Assert(container.Contains(entity));
            }
        }
    }

    /// <summary>
    /// Removes an entity that the server's container state no longer has in the container.
    /// </summary>
    private void RemoveFromState(EntityUid entity, BaseContainer container)
    {
        var xform = TransformQuery.GetComponent(entity);
        var meta = MetaQuery.GetComponent(entity);
        Remove((entity, xform, meta), container, force: true, reparent: false);
        DebugTools.Assert(!container.Contains(entity));
        DetachIfOutOfPvs(entity);
    }

    /// <summary>
    /// Sends an entity that left PVS inside of a container to null-space once it's been removed from that container, as
    /// we don't know where it is now.
    /// </summary>
    private void DetachIfOutOfPvs(EntityUid entity)
    {
        if (TerminatingOrDeleted(entity))
            return;

        var meta = MetaQuery.GetComponent(entity);
        if ((meta.Flags & MetaDataFlags.Detached) == 0)
            return;

        var xform = TransformQuery.GetComponent(entity);
        _xformSys.DetachEntity(entity, xform, meta, TransformQuery.CompOrNull(xform.ParentUid));
    }

    /// <summary>
    /// Updates whether the entity and its children are hidden by containers, e.g. when a contained entity leaves or
    /// re-enters PVS.
    /// </summary>
    internal void QueueOcclusionUpdate(EntityUid uid)
    {
        _updateQueue.Add(uid);
    }

    protected override void OnParentChanged(ref EntParentChangedMessage message)
    {
        base.OnParentChanged(ref message);

        var xform = message.Transform;

        if (xform.MapID != MapId.Nullspace)
            _updateQueue.Add(message.Entity);

        // Still out of PVS.
        if (!xform.ParentUid.IsValid())
            return;

        // If an entity re-entered PVS and got attached to a container do the same checks as for newly initialized entities.
        // The old parent may be valid as contained entities keep their parent when they leave PVS.
        if (!RemovePvsDetachedEntity(GetNetEntity(message.Entity), out var container))
            return;

        if (xform.ParentUid != container.Owner)
        {
            // This container is expecting an entity... but it got parented to some other entity???
            // Ah well, the sever should send a new container state that updates expected entities so just ignore it for now.
            return;
        }

        Insert(message.Entity, container, force: true);
    }

    public void AddPvsDetachedEntity(NetEntity netEntity, BaseContainer container)
    {
#if DEBUG
        var uid = GetEntity(netEntity);

        if (TryComp(uid, out MetaDataComponent? meta))
        {
            // It may still be in its old container if that container's state hasn't been applied yet.
            DebugTools.Assert((meta.Flags & MetaDataFlags.Detached) != 0 && !container.Contains(uid),
                $"Adding entity {ToPrettyString(uid)} to list of PVS-detached entities for container {container.ID} in {ToPrettyString(container.Owner)}, despite it being in PVS or already in that container.");
        }
#endif

        if (!PvsDetachedEntities.TryAdd(netEntity, container))
        {
            // It is possible that we were expecting this entity in one container, but it has now moved to another
            // container, and this entity's state is just being applied before the old container is getting updated.
            var oldContainer = PvsDetachedEntities[netEntity];
            PvsDetachedEntities[netEntity] = container;
            DebugTools.Assert(oldContainer.PvsDetachedEntities.Contains(netEntity),
                $"Entity {netEntity} is PVS-detached, but not tracked in the given container? Container: {oldContainer.ID} in {ToPrettyString(oldContainer.Owner)}");
            oldContainer.PvsDetachedEntities.Remove(netEntity);
        }

        DebugTools.Assert(!container.PvsDetachedEntities.Contains(netEntity),
            $"Contained entity {netEntity} was not yet PVS-detached according to the system, but was already tracked by the container: {container.ID} in {ToPrettyString(container.Owner)}");
        container.PvsDetachedEntities.Add(netEntity);
    }

    public bool RemovePvsDetachedEntity(NetEntity netEntity, [NotNullWhen(true)] out BaseContainer? container)
    {
        if (!PvsDetachedEntities.Remove(netEntity, out container))
            return false;

        DebugTools.Assert(container.PvsDetachedEntities.Contains(netEntity),
            $"While removing PVS-detached contained entity {ToPrettyString(netEntity)}, the entity was missing from the container detached set. Container: {container.ID} in {ToPrettyString(container.Owner)}");
        container.PvsDetachedEntities.Remove(netEntity);
        return true;
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        foreach (var toUpdate in _updateQueue)
        {
            if (Deleted(toUpdate))
                continue;

            UpdateEntityRecursively(toUpdate);
        }

        _updateQueue.Clear();
    }

    private void UpdateEntityRecursively(EntityUid entity)
    {
        // Recursively go up parents and containers to see whether both sprites and lights need to be occluded
        // Could maybe optimise this more by checking nearest parent that has sprite / light and whether it's container
        // occluded but this probably isn't a big perf issue.
        var xform = TransformQuery.GetComponent(entity);
        var parent = xform.ParentUid;
        var child = entity;
        var spriteOccluded = false;
        var lightOccluded = false;

        while (parent.IsValid() && (!spriteOccluded || !lightOccluded))
        {
            var parentXform = TransformQuery.GetComponent(parent);
            if (TryComp<ContainerManagerComponent>(parent, out var manager) && TryGetContainingContainer(parent, child, out var container, manager))
            {
                spriteOccluded = spriteOccluded || !container.ShowContents;
                lightOccluded = lightOccluded || container.OccludesLight;
            }

            child = parent;
            parent = parentXform.ParentUid;
        }

        // Alright so
        // This is the CBT bit.
        // The issue is we need to go through the children and re-check whether they are or are not contained.
        // if they are contained then the occlusion values may need updating for all those children
        UpdateEntity(entity, xform, spriteOccluded, lightOccluded);
    }

    private void UpdateEntity(
        EntityUid entity,
        TransformComponent xform,
        bool spriteOccluded,
        bool lightOccluded)
    {
        // Contained entities that left PVS stay in their containers, but shouldn't be shown until they re-enter.
        if ((!spriteOccluded || !lightOccluded) &&
            (MetaQuery.GetComponent(entity).Flags & MetaDataFlags.Detached) != 0)
        {
            spriteOccluded = true;
            lightOccluded = true;
        }

        if (_spriteQuery.TryGetComponent(entity, out var sprite))
        {
            _sprite.SetContainerOccluded((entity, sprite), spriteOccluded);
        }

        if (_pointLightQuery.TryGetComponent(entity, out var light))
            _lightSys.SetContainerOccluded(entity, lightOccluded, light);

        // Try to avoid TryComp if we already know stuff is occluded.
        if ((!spriteOccluded || !lightOccluded) && TryComp<ContainerManagerComponent>(entity, out var manager))
        {
            foreach (var child in xform._children)
            {
                // Thank god it's by value and not by ref.
                var childSpriteOccluded = spriteOccluded;
                var childLightOccluded = lightOccluded;

                // We already know either sprite or light is not occluding so need to check container.
                if (TryGetContainingContainer(entity, child, out var container, manager))
                {
                    childSpriteOccluded = childSpriteOccluded || !container.ShowContents;
                    childLightOccluded = childLightOccluded || container.OccludesLight;
                }

                UpdateEntity(child, TransformQuery.GetComponent(child), childSpriteOccluded, childLightOccluded);
            }
        }
        else
        {
            foreach (var child in xform._children)
            {
                UpdateEntity(child, TransformQuery.GetComponent(child), spriteOccluded, lightOccluded);
            }
        }
    }
}
