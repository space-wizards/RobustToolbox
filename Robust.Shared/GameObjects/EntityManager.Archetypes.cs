using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Threading;
using Robust.Shared.Utility;
using Arch.LowLevel.Jagged;
using Robust.Shared.Prototypes;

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
    private readonly JaggedArray<Archetype> _archetypes = new(ArchetypeBucketSize, ArchetypeBucketSize);

    internal int ArchetypeCount { get; private set; }

    private readonly Dictionary<ulong[], int> _archetypeLookup = new(ArchetypeMaskComparer.Instance);

    private readonly Dictionary<ushort[], NetComponentLayout> _netLayouts = new(NetIdsComparer.Instance);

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

    /// <summary>
    /// The entity's networked components.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal NetComponentView NetComponents(MetaDataComponent meta) => new(this, meta);

    /// <summary>
    /// The networked component layout of an archetype.
    /// </summary>
    internal NetComponentLayout GetNetLayout(int archetypeIndex)
    {
        if (archetypeIndex == NoArchetype)
            return NetComponentLayout.Empty;

        var archetype = _archetypes[archetypeIndex];
        if (archetype.NetLayout is { } cached)
            return cached;

        var result = new List<(ushort NetId, CompIdx Idx)>();
        foreach (var idx in archetype.Components)
        {
            if (_componentFactory.GetRegistration(idx).NetID is { } netId)
                result.Add((netId, idx));
        }

        result.Sort((x, y) => x.NetId.CompareTo(y.NetId));
        var netIds = result.ConvertAll(x => x.NetId).ToArray();

        // Just here because PVS can slam it in parallel.
        lock (_netLayouts)
        {
            if (!_netLayouts.TryGetValue(netIds, out var layout))
            {
                layout = netIds.Length == 0
                    ? NetComponentLayout.Empty
                    : new NetComponentLayout(netIds, result.ConvertAll(x => x.Idx).ToArray());
                _netLayouts[netIds] = layout;
            }

            archetype.NetLayout = layout;
            return layout;
        }
    }

    /// <summary>
    /// Gets the entity's networked component instances in the order of layout.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal IComponent?[] GetNetSlots(MetaDataComponent meta, out NetComponentLayout layout)
    {
        // Just here because it's lazy + PVS is parallel. The only requirement isn't the entity isn't being mutated or this is exploding.
        if (Volatile.Read(ref meta.NetLayout) is { } current)
        {
            layout = current;
#if DEBUG
            AssertNetSlots(meta, current);
#endif
            return meta.NetSlots;
        }

        return BuildNetSlots(meta, out layout);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private IComponent?[] BuildNetSlots(MetaDataComponent meta, out NetComponentLayout layout)
    {
#pragma warning disable CS0618
        var uid = meta.Owner;
#pragma warning restore CS0618
        layout = GetNetLayout(GetArchetypeIndex(uid));

        var types = layout.Types;
        var slots = types.Length == 0 ? [] : new IComponent?[types.Length];
        for (var i = 0; i < types.Length; i++)
        {
            _entTraitArray[types[i].Value].TryGetValue(uid, out var comp);
            slots[i] = comp is { NetSyncEnabled: true } ? comp : null;
        }

        meta.NetSlots = slots;
        Volatile.Write(ref meta.NetLayout, layout);
        return slots;
    }

    /// <summary>
    /// Marks the entity's networked components as changed so they get rebuilt the next time they are read.
    /// </summary>
    internal static void InvalidateNetSlots(MetaDataComponent meta)
    {
        meta.NetLayout = null;
    }

#if DEBUG
    private void AssertNetSlots(MetaDataComponent meta, NetComponentLayout layout)
    {
#pragma warning disable CS0618
        var uid = meta.Owner;
#pragma warning restore CS0618
        var expected = GetNetLayout(GetArchetypeIndex(uid));
        DebugTools.Assert(ReferenceEquals(expected, layout),
            $"Networked components of {uid} are out of date: the cached layout doesn't match the entity's archetype");
    }
#endif

    internal void ArchetypeAddEntity(EntityUid uid)
    {
        if (ArchetypeCount == 0)
            InternArchetype([]);

        _entArchetypes.EnsureCapacity(uid.Id + 1);
        _entArchetypes[uid.Id] = 0;
    }

    internal void ArchetypeRemoveEntity(EntityUid uid)
    {
        if (uid.Id < _entArchetypes.Capacity)
            _entArchetypes[uid.Id] = NoArchetype;
    }

    internal void ArchetypeAddComponent(EntityUid uid, CompIdx idx)
    {
        var current = GetArchetypeIndex(uid);
        if (current == NoArchetype)
            return;

        _entArchetypes[uid.Id] = ArchetypeAddTransition(current, idx);
    }

    /// <summary>
    /// Returns the archetype an entity moves to from <paramref name="current"/> when <paramref name="idx"/> is added.
    /// </summary>
    private int ArchetypeAddTransition(int current, CompIdx idx)
    {
        var archetype = _archetypes[current];
        if (!archetype.AddEdges.TryGetValue(idx.Value, out var next))
        {
            next = archetype.Has(idx) ? current : InternArchetype(Archetype.WithBit(archetype.Mask, idx, true));
            archetype.AddEdges[idx.Value] = next;
        }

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

        if (ArchetypeCount == 0)
            InternArchetype([]);

        var current = ArchetypeAddTransition(ArchetypeAddTransition(0, _metaReg.Idx), _xformReg.Idx);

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
        }

        plan.ArchetypeFrom = from;
        plan.ArchetypeTo = to;
    }

    internal void ArchetypeRemoveComponent(EntityUid uid, CompIdx idx)
    {
        var current = GetArchetypeIndex(uid);
        if (current == NoArchetype)
            return;

        var archetype = _archetypes[current];
        if (!archetype.RemoveEdges.TryGetValue(idx.Value, out var next))
        {
            next = archetype.Has(idx) ? InternArchetype(Archetype.WithBit(archetype.Mask, idx, false)) : current;
            archetype.RemoveEdges[idx.Value] = next;
        }

        _entArchetypes[uid.Id] = next;
    }

    private int InternArchetype(ulong[] mask)
    {
        if (_archetypeLookup.TryGetValue(mask, out var existing))
            return existing;

        var index = ArchetypeCount++;
        _archetypes.EnsureCapacity(index + 1);
        _archetypes[index] = new Archetype(mask);
        _archetypeLookup.Add(mask, index);
        return index;
    }
}
