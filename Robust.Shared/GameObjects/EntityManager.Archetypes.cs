using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Arch.LowLevel.Jagged;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Robust.Shared.GameObjects;

public abstract partial class EntityManager
{
    /*
     * Arch when
     */

    private const int ArchetypeBucketSize = 256;

    internal const int NoArchetype = -1;

    /// <summary>
    /// Archetype index of each entity, by <see cref="EntityUid.Id"/>.
    /// </summary>
    private readonly JaggedArray<int> _entArchetypes = new(ArchetypeBucketSize, NoArchetype, ArchetypeBucketSize);

    /// <summary>
    /// Archetypes by index. Index 0 is the empty archetype.
    /// </summary>
    private JaggedArray<Archetype> _archetypes = new(ArchetypeBucketSize, ArchetypeBucketSize);

    private readonly List<EntitySpawnPlan> _cachedSpawnPlans = [];

    private float _archetypeTrimInterval;
    private float _archetypeTrimAccumulator;

    private readonly Stack<int> _freeArchetypes = new();
    private readonly Stack<int> _freeDispatchIndices = new();

    private readonly List<int> _removedDispatchIndices = [];

    internal int ArchetypeCount => _archetypeLookup.Count;

    private int _nextArchetype;

    /// <summary>
    /// Upper bound of every <see cref="Archetype.DispatchIndex"/>.
    /// </summary>
    internal int DispatchArchetypeCount { get; private set; }

    /// <summary>
    /// Gets the index of an archetype in event dispatch tables.
    /// </summary>
    /// Lazy-loaded . This is a memory saver until we kill the intermediate archetypes for entity spawns but that will
    /// very likely break MANY things.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal int GetDispatchIndex(int archetype)
    {
        var arch = _archetypes[archetype];
        var index = arch.DispatchIndex;
        if (index < 0)
            index = arch.DispatchIndex = _freeDispatchIndices.TryPop(out var free) ? free : DispatchArchetypeCount++;

        return index;
    }

    private readonly Dictionary<ulong[], int> _archetypeLookup = new(ArchetypeMaskComparer.Instance);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Archetype GetArchetype(int index) => _archetypes[index];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal int GetArchetypeIndex(EntityUid uid)
    {
        return uid.Id < _entArchetypes.Capacity ? _entArchetypes[uid.Id] : NoArchetype;
    }

    /// <summary>
    /// Component lookup for event dispatch.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool TryGetComponentForEvent(EntityUid uid, CompIdx idx, int denseIndex, [NotNullWhen(true)] out IComponent? component)
    {
        if (denseIndex >= 0)
        {
            _entTraitJaggedArray[denseIndex].TryGetValue(uid.Id, out IComponent? dense);
            component = dense is { Deleted: false } ? dense : null;
            return component != null;
        }

        return _entTraitArray[idx.Value].TryGetValue(uid, out component) && !component.Deleted;
    }

    /// <summary>
    /// The entity's components in <see cref="CompIdx"/> order.
    /// </summary>
    internal IComponent[] GetComponentsSnapshot(EntityUid uid)
    {
        var archetype = GetArchetypeIndex(uid);
        if (archetype == NoArchetype)
            return [];

        var types = _archetypes[archetype].Components;
        var result = new IComponent[types.Length];
        var count = 0;
        foreach (var idx in types)
        {
            if (_entTraitArray[idx.Value].TryGetValue(uid, out var comp))
                result[count++] = comp;
        }

        return count == result.Length ? result : result[..count];
    }

    internal void ArchetypeAddEntity(EntityUid uid)
    {
        EnsureEmptyArchetype();
        _entArchetypes.EnsureCapacity(uid.Id + 1);
        SetArchetype(uid, 0);
    }

    internal void ArchetypeRemoveEntity(EntityUid uid)
    {
        if (uid.Id < _entArchetypes.Capacity)
            SetArchetype(uid, NoArchetype);
    }

    private void SetArchetype(EntityUid uid, int next)
    {
        var current = _entArchetypes[uid.Id];
        if (current == next)
            return;

        _entArchetypes[uid.Id] = next;

        if (next != NoArchetype)
            _archetypes[next].EntityCount++;

        if (current == NoArchetype)
            return;

        var old = _archetypes[current];
        old.EntityCount--;
        DebugTools.Assert(old.EntityCount >= 0);
    }

    private void EnsureEmptyArchetype()
    {
        if (_nextArchetype == 0)
            _archetypes[InternArchetype([])].Pinned = true;
    }

    private void UpdateArchetypeTrim(float frameTime)
    {
        if (_archetypeTrimInterval <= 0f)
            return;

        _archetypeTrimAccumulator += frameTime;
        if (_archetypeTrimAccumulator < _archetypeTrimInterval)
            return;

        _archetypeTrimAccumulator = 0f;
        TrimArchetypes();
    }

    /// <summary>
    /// Removes archetypes that no longer have any entities, along with their event tables.
    /// </summary>
    internal void TrimArchetypes()
    {
        for (var i = 0; i < _nextArchetype; i++)
        {
            if (_archetypes[i] is { EntityCount: 0, Pinned: false } archetype)
                RemoveArchetype(i, archetype);
        }

        if (_removedDispatchIndices.Count == 0)
            return;

        EventBusInternal.ClearDispatchIndices(_removedDispatchIndices);
        foreach (var index in _removedDispatchIndices)
        {
            _freeDispatchIndices.Push(index);
        }

        _removedDispatchIndices.Clear();
    }

    private void RemoveArchetype(int index, Archetype archetype)
    {
        foreach (var (comp, other) in archetype.AddEdges)
        {
            _archetypes[other].RemoveEdges.Remove(comp);
        }

        foreach (var (comp, other) in archetype.RemoveEdges)
        {
            _archetypes[other].AddEdges.Remove(comp);
        }

        if (archetype.DispatchIndex >= 0)
            _removedDispatchIndices.Add(archetype.DispatchIndex);

        _archetypeLookup.Remove(archetype.Mask);
        _archetypes[index] = null!;
        _freeArchetypes.Push(index);
    }

    internal void ArchetypeAddComponent(EntityUid uid, CompIdx idx)
    {
        var current = GetArchetypeIndex(uid);
        if (current == NoArchetype)
            return;

        SetArchetype(uid, ArchetypeAddTransition(current, idx));
    }

    /// <summary>
    /// Returns the archetype an entity moves to from <paramref name="current"/> when <paramref name="idx"/> is added.
    /// </summary>
    private int ArchetypeAddTransition(int current, CompIdx idx)
    {
        var archetype = _archetypes[current];
        if (archetype.AddEdges.TryGetValue(idx.Value, out var next))
            return next;

        if (archetype.Has(idx))
            return current;

        next = InternArchetype(Archetype.WithBit(archetype.Mask, idx, true));
        archetype.AddEdges[idx.Value] = next;
        _archetypes[next].RemoveEdges[idx.Value] = current;
        return next;
    }

    /// <summary>
    /// Works out the archetype changes for spawning <paramref name="plan"/>'s prototype on a new entity.
    /// </summary>
    /// Mostly a temporary measure until we get better batching.
    internal void EnsureArchetypeChain(EntitySpawnPlan plan)
    {
        if (plan.ArchetypeFrom != null)
            return;

        EnsureEmptyArchetype();
        var current = ArchetypeAddTransition(ArchetypeAddTransition(0, _metaReg.Idx), _xformReg.Idx);
        _archetypes[current].Pinned = true;

        var regs = plan.Registrations;
        var from = new int[regs.Length];
        var to = new int[regs.Length];
        for (var i = 0; i < regs.Length; i++)
        {
            var idx = regs[i].Idx;
            if (idx == _metaReg.Idx || idx == _xformReg.Idx)
            {
                from[i] = NoArchetype;
                to[i] = NoArchetype;
                continue;
            }

            from[i] = current;
            current = ArchetypeAddTransition(current, idx);
            to[i] = current;
            _archetypes[current].Pinned = true;
        }

        plan.ArchetypeFrom = from;
        plan.ArchetypeTo = to;
        _cachedSpawnPlans.Add(plan);
    }

    internal void ArchetypeRemoveComponent(EntityUid uid, CompIdx idx)
    {
        var current = GetArchetypeIndex(uid);
        if (current == NoArchetype)
            return;

        var archetype = _archetypes[current];
        if (!archetype.RemoveEdges.TryGetValue(idx.Value, out var next))
        {
            if (!archetype.Has(idx))
                return;

            next = InternArchetype(Archetype.WithBit(archetype.Mask, idx, false));
            archetype.RemoveEdges[idx.Value] = next;
            _archetypes[next].AddEdges[idx.Value] = current;
        }

        SetArchetype(uid, next);
    }

    private int InternArchetype(ulong[] mask)
    {
        if (_archetypeLookup.TryGetValue(mask, out var existing))
            return existing;

        var index = _freeArchetypes.TryPop(out var free) ? free : _nextArchetype++;
        _archetypes.EnsureCapacity(index + 1);
        _archetypes[index] = new Archetype(mask);
        _archetypeLookup.Add(mask, index);
        return index;
    }

    internal void ResetArchetypes()
    {
        foreach (var plan in _cachedSpawnPlans)
        {
            plan.ArchetypeFrom = null;
            plan.ArchetypeTo = null;
        }

        _cachedSpawnPlans.Clear();
        _archetypes = new JaggedArray<Archetype>(ArchetypeBucketSize, ArchetypeBucketSize);
        _archetypeLookup.Clear();
        _archetypeLookup.TrimExcess();
        _freeArchetypes.Clear();
        _freeDispatchIndices.Clear();
        _nextArchetype = 0;
        DispatchArchetypeCount = 0;
    }
}
