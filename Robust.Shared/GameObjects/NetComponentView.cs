using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Robust.Shared.GameObjects;

/// <summary>
/// The networked component types of an archetype sorted by net id.
/// </summary>
/// <remarks>
/// Layouts are shared between archetypes with the same networked components.
/// </remarks>
internal sealed class NetComponentLayout
{
    public static readonly NetComponentLayout Empty = new([], []);

    public readonly ushort[] NetIds;
    public readonly CompIdx[] Types;

    public NetComponentLayout(ushort[] netIds, CompIdx[] types)
    {
        NetIds = netIds;
        Types = types;
    }

    /// <summary>
    /// Slot of <paramref name="netId"/>, or -1.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int IndexOf(ushort netId)
    {
        return Array.IndexOf(NetIds, netId);
    }
}

internal sealed class NetIdsComparer : IEqualityComparer<ushort[]>
{
    public static readonly NetIdsComparer Instance = new();

    public bool Equals(ushort[]? x, ushort[]? y) => x.AsSpan().SequenceEqual(y);

    public int GetHashCode(ushort[] obj)
    {
        var hash = new HashCode();
        foreach (var id in obj)
        {
            hash.Add(id);
        }

        return hash.ToHashCode();
    }
}

/// <summary>
/// Read-only view of an entity's networked components.
/// </summary>
internal readonly struct NetComponentView
{
    private readonly EntityManager _entMan;
    private readonly MetaDataComponent _meta;

    public NetComponentView(EntityManager entMan, MetaDataComponent meta)
    {
        _entMan = entMan;
        _meta = meta;
    }

    public bool TryGetValue(ushort netId, [NotNullWhen(true)] out IComponent? component)
    {
        var slots = _entMan.GetNetSlots(_meta, out var layout);
        var index = layout.IndexOf(netId);
        component = index >= 0 ? slots[index] : null;
        return component != null;
    }

    public bool ContainsKey(ushort netId) => TryGetValue(netId, out _);

    public IComponent this[ushort netId] => TryGetValue(netId, out var comp)
        ? comp
        : throw new KeyNotFoundException($"Entity has no networked component with net id {netId}");

    /// <summary>
    /// Number of networked components.
    /// </summary>
    public int Count
    {
        get
        {
            var count = 0;
            foreach (var _ in this)
            {
                count++;
            }

            return count;
        }
    }

    public IEnumerable<IComponent> Values
    {
        get
        {
            foreach (var (_, comp) in this)
            {
                yield return comp;
            }
        }
    }

    public Enumerator GetEnumerator() => new(_entMan, _meta);

    public struct Enumerator
    {
        private readonly IComponent?[] _slots;
        private readonly ushort[] _netIds;
        private int _index;

        public Enumerator(EntityManager entMan, MetaDataComponent meta)
        {
            _slots = entMan.GetNetSlots(meta, out var layout);
            _netIds = layout.NetIds;
            _index = -1;
        }

        public bool MoveNext()
        {
            while (++_index < _slots.Length)
            {
                if (_slots[_index] != null)
                    return true;
            }

            return false;
        }

        public KeyValuePair<ushort, IComponent> Current => new(_netIds[_index], _slots[_index]!);
    }
}
