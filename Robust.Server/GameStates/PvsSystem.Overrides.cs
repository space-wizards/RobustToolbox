using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Robust.Shared.GameObjects;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Robust.Server.GameStates;

// This partial class contains code for handling sending PVS overrides, i.e., entities that ignore normal PVS
// range/chunk restrictions.
internal sealed partial class PvsSystem
{
    private readonly record struct CachedEntityOverride(
        EntityUid Target,
        PvsIndex TargetPtr,
        int DependentOffset,
        int DependentCount);

    private readonly List<PvsChunk.ChunkEntity> _cachedForceOverride = new();
    private readonly List<PvsChunk.ChunkEntity> _cachedGlobalOverride = new();
    private readonly List<CachedEntityOverride> _cachedEntityOverrides = new();
    private readonly List<PvsIndex> _cachedEntityOverrideDependents = new();

    private readonly HashSet<EntityUid> _forceOverrideSet = new();
    private readonly HashSet<EntityUid> _globalOverrideSet = new();

    private int AddAllOverrides(PvsSession session)
    {
        var fromTick = session.FromTick;
        var mask = RaiseExpandEvent(session, fromTick);

        foreach (ref var ent in CollectionsMarshal.AsSpan(_cachedGlobalOverride))
        {
            ref var meta = ref _metadataMemory.GetRef(ent.Ptr.Index);
            meta.Validate(ent.Meta);

            // PVS overrides still respect visibility masks
            if ((mask & meta.VisMask) == meta.VisMask)
                AddEntity(session, ref ent, ref meta, fromTick);
        }

        if (!_pvsOverride.SessionOverrides.TryGetValue(session.Session, out var sessionOverrides))
            return mask;

        foreach (var uid in sessionOverrides)
        {
            RecursivelyAddOverride(session, uid, fromTick, addChildren: true, mask);
        }

        return mask;
    }

    private void AddEntityOverrides(PvsSession session, int mask)
    {
        var entries = CollectionsMarshal.AsSpan(_cachedEntityOverrides);
        if (entries.IsEmpty)
            return;

        var dependents = CollectionsMarshal.AsSpan(_cachedEntityOverrideDependents);
        var curTick = _gameTiming.CurTick;
        var fromTick = session.FromTick;

        bool added;
        do
        {
            added = false;
            foreach (ref readonly var entry in entries)
            {
                if (session.DataMemory.GetRef(entry.TargetPtr.Index).LastSeen == curTick)
                    continue;

                ref var targetMeta = ref _metadataMemory.GetRef(entry.TargetPtr.Index);
                if ((mask & targetMeta.VisMask) != targetMeta.VisMask)
                    continue;

                var entryDependents = dependents.Slice(entry.DependentOffset, entry.DependentCount);
                foreach (var dependentPtr in entryDependents)
                {
                    if (session.DataMemory.GetRef(dependentPtr.Index).LastSeen != curTick)
                        continue;

                    if (RecursivelyAddOverride(session, entry.Target, fromTick, addChildren: true, mask))
                        added = true;

                    break;
                }
            }
        } while (added && entries.Length > 1);
    }

    /// <summary>
    /// Adds all entities that ignore normal pvs budgets.
    /// </summary>
    private void AddForcedEntities(PvsSession session)
    {
        // Forced overrides do not respect visibility masks, so we set all bits.
        var mask = -1;

        // Ignore PVS budgets
        session.Budget = new()
        {
            NewLimit = int.MaxValue,
            EnterLimit = int.MaxValue,
            UnackedEnterLimit = int.MaxValue,
            UnackedEnterCarried = session.LastEnteringSent,
        };

        var fromTick = session.FromTick;
        foreach (ref var ent in CollectionsMarshal.AsSpan(_cachedForceOverride))
        {
            ref var meta = ref _metadataMemory.GetRef(ent.Ptr.Index);
            meta.Validate(ent.Meta);
            AddEntity(session, ref ent, ref meta, fromTick);
        }

        foreach (var uid in session.Viewers)
        {
            RecursivelyAddOverride(session, uid, fromTick, addChildren: false, mask);
        }

        if (!_pvsOverride.SessionForceSend.TryGetValue(session.Session, out var sessionForce))
            return;

        foreach (var uid in sessionForce)
        {
            RecursivelyAddOverride(session, uid, fromTick, addChildren: false, mask);
        }
    }

    private int RaiseExpandEvent(PvsSession session, GameTick fromTick)
    {
        var expandEvent = new ExpandPvsEvent(session.Session, session.VisMask);

        if (session.Session.AttachedEntity != null)
            RaiseLocalEvent(session.Session.AttachedEntity.Value, ref expandEvent, true);
        else
            RaiseLocalEvent(ref expandEvent);

        if (expandEvent.Entities != null)
        {
            foreach (var uid in expandEvent.Entities)
            {
                RecursivelyAddOverride(session, uid, fromTick, addChildren: false, expandEvent.VisMask);
            }
        }

        if (expandEvent.RecursiveEntities == null)
            return expandEvent.VisMask;

        foreach (var uid in expandEvent.RecursiveEntities)
        {
            RecursivelyAddOverride(session, uid, fromTick, addChildren: true, expandEvent.VisMask);
        }

        return expandEvent.VisMask;
    }

    /// <summary>
    /// Recursively add an entity and all of its parents to the to-send set. This optionally also adds all children.
    /// </summary>
    private bool RecursivelyAddOverride(PvsSession session, EntityUid uid, GameTick fromTick, bool addChildren, int mask)
    {
        if (!_xformQuery.TryGetComponent(uid, out var xform))
        {
            // Can happen if systems add deleted entities to PVS move event.
            Log.Error($"Attempted to add non-existent entity {uid} to PVS override for session {session.Session}");
            return false;
        }

        var parent = xform.ParentUid;

        // First we process all parents. This is because while this entity may already have been added
        // to the toSend set, it doesn't guarantee that its parents have been. E.g., if a player ghost just teleported
        // to follow a far away entity, the player's own entity is still being sent, but we need to ensure that we also
        // send the new parents, which may otherwise be delayed because of the PVS budget.
        if (parent.IsValid() && !RecursivelyAddOverride(session, parent, fromTick, false, mask))
            return false;

        if (!_metaQuery.TryGetComponent(uid, out var meta))
            return false;

        if ((mask & meta.VisibilityMask) != meta.VisibilityMask)
            return false;

        if (!AddEntity(session, (uid, meta), fromTick))
            return false;

        if (addChildren)
            RecursivelyAddChildren(session, xform, fromTick, mask);

        return true;
    }

    /// <summary>
    /// Recursively add an entity and all of its children to the to-send set.
    /// </summary>
    private void RecursivelyAddChildren(PvsSession session, TransformComponent xform, GameTick fromTick, int mask)
    {
        foreach (var child in xform._children)
        {
            if (!_xformQuery.TryGetComponent(child, out var childXform))
            {
                Log.Error($"Encountered deleted child {child} while recursively adding children.");
                continue;
            }

            var metadata = _metaQuery.GetComponent(child);

            if ((mask & metadata.VisibilityMask) != metadata.VisibilityMask)
                continue;

            if (!AddEntity(session, (child, metadata), fromTick))
                return; // Budget was exceeded (or some error occurred) -> return instead of continue.

            RecursivelyAddChildren(session, childXform, fromTick, mask);
        }
    }

    private void CacheGlobalOverrides()
    {
        _cachedForceOverride.Clear();
        _forceOverrideSet.Clear();
        foreach (var uid in _pvsOverride.ForceSend)
        {
            CacheOverrideParents(uid, _cachedForceOverride, _forceOverrideSet, out _);
        }

        _cachedGlobalOverride.Clear();
        _globalOverrideSet.Clear();
        foreach (var uid in _pvsOverride.GlobalOverride)
        {
            CacheOverrideParents(uid, _cachedGlobalOverride, _globalOverrideSet, out var xform);
            CacheOverrideChildren(xform, _cachedGlobalOverride, _globalOverrideSet);
        }

        CacheEntityOverrides();
    }

    private void CacheEntityOverrides()
    {
        if (!_pvsOverride.EntityOverridesDirty)
            return;

        _pvsOverride.EntityOverridesDirty = false;
        _cachedEntityOverrides.Clear();
        _cachedEntityOverrideDependents.Clear();

        foreach (var (target, dependents) in _pvsOverride.EntityOverrides)
        {
            if (!_metaQuery.TryGetComponent(target, out var targetMeta)
                || targetMeta.PvsData == PvsIndex.Invalid
                || targetMeta.EntityLifeStage >= EntityLifeStage.Terminating)
            {
                continue;
            }

            var offset = _cachedEntityOverrideDependents.Count;
            foreach (var dependent in dependents)
            {
                if (!_metaQuery.TryGetComponent(dependent, out var depMeta)
                    || depMeta.PvsData == PvsIndex.Invalid
                    || depMeta.EntityLifeStage >= EntityLifeStage.Terminating)
                {
                    continue;
                }

                _cachedEntityOverrideDependents.Add(depMeta.PvsData);
            }

            var count = _cachedEntityOverrideDependents.Count - offset;
            if (count > 0)
                _cachedEntityOverrides.Add(new(target, targetMeta.PvsData, offset, count));
        }
    }

    private bool CacheOverrideParents(
        EntityUid uid,
        List<PvsChunk.ChunkEntity> list,
        HashSet<EntityUid> set,
        out TransformComponent xform)
    {
        xform = _xformQuery.GetComponent(uid);

        if (xform.ParentUid != EntityUid.Invalid && !CacheOverrideParents(xform.ParentUid, list, set, out _))
            return false;

        if (!set.Add(uid))
            return true;

        if (!_metaQuery.TryGetComponent(uid, out var meta))
        {
            Log.Error($"Encountered deleted entity in global overrides: {uid}");
            set.Remove(uid);
            return false;
        }

        list.Add(new(uid, meta));
        return true;
    }

    private void CacheOverrideChildren(TransformComponent xform, List<PvsChunk.ChunkEntity> list, HashSet<EntityUid> set)
    {
        foreach (var child in xform._children)
        {
            if (!_xformQuery.TryGetComponent(child, out var childXform))
            {
                Log.Error($"Encountered deleted child {child} while recursively adding children.");
                continue;
            }

            if (set.Add(child))
                list.Add(new(child, _metaQuery.GetComponent(child)));

            CacheOverrideChildren(childXform, list, set);
        }
    }
}
