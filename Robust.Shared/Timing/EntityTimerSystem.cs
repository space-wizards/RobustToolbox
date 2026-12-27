using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Dependency = Robust.Shared.IoC.DependencyAttribute;

namespace Robust.Shared.Timing;

/// <summary>
/// Runtime priority-queue timer system that raises <see cref="TimerEvent{TComp}"/> when scheduled entity deadlines arrive.
/// </summary>
public sealed partial class EntityTimerSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;

    private TimerQueue?[] _queuesByCompIdx = Array.Empty<TimerQueue?>();
    private readonly List<TimerQueue> _queues = new();
    private readonly Dictionary<EntityUid, int> _trackedEntities = new();
    private TimeSpan _earliestWake = TimeSpan.MaxValue;

    #region Lifecycle

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<MetaDataComponent, EntityUnpausedEvent>(OnEntityUnpaused);
        SubscribeLocalEvent<EntityTerminatingEvent>(OnEntityTerminating);
        EntityManager.ComponentRemoved += OnComponentRemoved;
        EntityManager.BeforeEntityFlush += OnBeforeEntityFlush;
    }

    public override void Shutdown()
    {
        EntityManager.ComponentRemoved -= OnComponentRemoved;
        EntityManager.BeforeEntityFlush -= OnBeforeEntityFlush;
        Clear();
        base.Shutdown();
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_trackedEntities.Count == 0)
            return;

        var curTime = _timing.CurTime;
        if (curTime < _earliestWake)
            return;

        _earliestWake = TimeSpan.MaxValue;
        var nextEarliest = TimeSpan.MaxValue;
        var count = _queues.Count;

        for (var i = 0; i < count; i++)
        {
            var queue = _queues[i];
            if (curTime >= queue.NextWakeTime)
                queue.ProcessDue(curTime);

            if (queue.NextWakeTime < nextEarliest)
                nextEarliest = queue.NextWakeTime;
        }

        if (nextEarliest < _earliestWake)
            _earliestWake = nextEarliest;
    }

    private void Clear()
    {
        _trackedEntities.Clear();
        _earliestWake = TimeSpan.MaxValue;

        for (var i = 0; i < _queues.Count; i++)
        {
            _queues[i].Clear();
        }
    }

    #endregion

    #region Event Handlers

    private void OnBeforeEntityFlush()
    {
        Clear();
    }

    private void OnEntityUnpaused(Entity<MetaDataComponent> ent, ref EntityUnpausedEvent args)
    {
        if (_trackedEntities.Count == 0 || !_trackedEntities.ContainsKey(ent.Owner))
            return;

        var curTime = _timing.CurTime;
        for (var i = 0; i < _queues.Count; i++)
        {
            var queue = _queues[i];
            if (queue.ActiveCount > 0)
                queue.OnEntityUnpaused(ent.Owner, args.PausedTime, curTime);
        }
    }

    private void OnEntityTerminating(ref EntityTerminatingEvent ev)
    {
        var uid = ev.Entity.Owner;
        if (_trackedEntities.Count == 0 || !_trackedEntities.Remove(uid))
            return;

        for (var i = 0; i < _queues.Count; i++)
        {
            var queue = _queues[i];
            if (queue.ActiveCount > 0)
                queue.RemoveWithoutUntrack(uid);
        }
    }

    private void OnComponentRemoved(RemovedComponentEventArgs args)
    {
        if (args.Terminating || _trackedEntities.Count == 0)
            return;

        var idx = args.Idx.Value;
        if ((uint)idx >= (uint)_queuesByCompIdx.Length)
            return;

        var queue = _queuesByCompIdx[idx];
        if (queue == null || queue.ActiveCount == 0)
            return;

        var uid = args.BaseArgs.Owner;
        if (queue.RemoveWithoutUntrack(uid))
            UntrackEntity(uid);
    }

    #endregion

    #region Queue Management

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void NotifyWakeTime(TimeSpan wakeTime)
    {
        if (wakeTime < _earliestWake)
            _earliestWake = wakeTime;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private TimerQueue<TComp>? TryGetQueue<TComp>() where TComp : IComponent
    {
        var idx = CompIdx.ArrayIndex<TComp>();
        var queues = _queuesByCompIdx;
        return (uint)idx < (uint)queues.Length
            ? (TimerQueue<TComp>?)queues[idx]
            : null;
    }

    private TimerQueue<TComp> GetOrCreateQueue<TComp>() where TComp : IComponent
    {
        var existing = TryGetQueue<TComp>();
        if (existing != null)
            return existing;

        var queue = new TimerQueue<TComp>(this, EntityManager);
        CompIdx.AssignArray(ref _queuesByCompIdx, CompIdx.Index<TComp>(), queue);
        _queues.Add(queue);
        return queue;
    }

    private void TrackEntity(EntityUid uid)
    {
        _trackedEntities[uid] = _trackedEntities.GetValueOrDefault(uid) + 1;
    }

    private void UntrackEntity(EntityUid uid)
    {
        if (!_trackedEntities.Remove(uid, out var count))
            return;

        if (count > 1)
            _trackedEntities[uid] = count - 1;
    }

    #endregion

    #region Internal Queue

    private readonly record struct QueueNode(EntityUid Uid, MetaDataComponent Meta, uint Version, EntityTimerFlags Flags);

    private readonly record struct DueEntry(
        EntityUid Uid,
        MetaDataComponent Meta,
        TimeSpan WakeTime,
        uint ElapsedCount,
        uint RescheduledVersion,
        EntityTimerFlags Flags);

    private abstract class TimerQueue
    {
        public int ActiveCount;
        public TimeSpan NextWakeTime = TimeSpan.MaxValue;

        public abstract bool RemoveWithoutUntrack(EntityUid uid);
        public abstract void OnEntityUnpaused(EntityUid uid, TimeSpan pausedTime, TimeSpan curTime);
        public abstract void ProcessDue(TimeSpan curTime);
        public abstract void Clear();
    }

    private sealed class TimerQueue<TComp>(EntityTimerSystem owner, IEntityManager entMan) : TimerQueue
        where TComp : IComponent
    {
        private readonly Dictionary<EntityUid, Entry> _entries = new();
        private readonly PriorityQueue<QueueNode, TimeSpan> _heap = new();
        private readonly List<DueEntry> _due = new();
        private readonly List<EntityUid> _scratch = new();
        private uint _nextVersion;

        private struct Entry
        {
            public MetaDataComponent Meta;
            public TimeSpan WakeTime;
            public TimeSpan ScheduledAt;
            public TimeSpan Interval;
            public uint Version;
            public EntityTimerFlags Flags;
            public bool Queued;
        }

        public bool Schedule(
            EntityUid uid,
            TimeSpan wakeTime,
            TimeSpan interval,
            MetaDataComponent meta,
            EntityTimerFlags flags,
            TimeSpan curTime)
        {
            var suspend = IsSuspended(meta, flags);
            var exists = _entries.TryGetValue(uid, out var entry);

            if (exists &&
                entry.WakeTime == wakeTime &&
                entry.Interval == interval &&
                entry.Flags == flags &&
                (suspend || entry.Queued))
            {
                return false;
            }

            entry.Meta = meta;
            entry.Interval = interval;
            entry.Flags = flags;
            SaveAndEnqueue(uid, entry, wakeTime, curTime);
            return !exists;
        }

        public bool ScheduleEarliest(
            EntityUid uid,
            TimeSpan wakeTime,
            MetaDataComponent meta,
            EntityTimerFlags flags,
            TimeSpan curTime,
            out bool added)
        {
            var exists = _entries.TryGetValue(uid, out var entry);
            if (exists && entry.WakeTime <= wakeTime)
            {
                added = false;
                return false;
            }

            entry.Meta = meta;
            entry.Interval = TimeSpan.Zero;
            entry.Flags = flags;
            SaveAndEnqueue(uid, entry, wakeTime, curTime);
            added = !exists;
            return true;
        }

        public bool TryReschedule(EntityUid uid, TimeSpan wakeTime, TimeSpan curTime)
        {
            if (!TryGetLiveEntry(uid, out var entry))
                return false;

            if (entry.WakeTime == wakeTime && (IsSuspended(entry.Meta, entry.Flags) || entry.Queued))
                return true;

            SaveAndEnqueue(uid, entry, wakeTime, curTime);
            return true;
        }

        public bool Delay(EntityUid uid, TimeSpan delta, TimeSpan curTime)
        {
            if (!TryGetLiveEntry(uid, out var entry))
                return false;

            if (delta == TimeSpan.Zero)
                return true;

            var newWake = entry.WakeTime + delta;
            if (newWake < TimeSpan.Zero)
                newWake = TimeSpan.Zero;

            SaveAndEnqueue(uid, entry, newWake, curTime);
            return true;
        }

        public bool Contains(EntityUid uid)
        {
            return ActiveCount > 0 && _entries.ContainsKey(uid);
        }

        public bool TryGetScheduledTime(EntityUid uid, out TimeSpan wakeTime)
        {
            if (ActiveCount > 0 && _entries.TryGetValue(uid, out var entry))
            {
                wakeTime = entry.WakeTime;
                return true;
            }

            wakeTime = default;
            return false;
        }

        public bool TryGetRemainingTime(EntityUid uid, TimeSpan curTime, out TimeSpan remaining)
        {
            if (ActiveCount > 0 && _entries.TryGetValue(uid, out var entry))
            {
                var now = (entry.Flags & EntityTimerFlags.IgnorePause) == 0 && entry.Meta.PauseTime is { } pauseTime
                    ? pauseTime
                    : curTime;
                var diff = entry.WakeTime - now;
                remaining = diff > TimeSpan.Zero ? diff : TimeSpan.Zero;
                return true;
            }

            remaining = default;
            return false;
        }

        public bool TryGetInterval(EntityUid uid, out TimeSpan interval)
        {
            if (ActiveCount > 0 && _entries.TryGetValue(uid, out var entry) && entry.Interval > TimeSpan.Zero)
            {
                interval = entry.Interval;
                return true;
            }

            interval = default;
            return false;
        }

        public override bool RemoveWithoutUntrack(EntityUid uid)
        {
            if (ActiveCount == 0 || !_entries.Remove(uid))
                return false;

            ActiveCount = _entries.Count;
            if (ActiveCount == 0)
            {
                _heap.Clear();
                NextWakeTime = TimeSpan.MaxValue;
            }

            return true;
        }

        public override void OnEntityUnpaused(EntityUid uid, TimeSpan pausedTime, TimeSpan curTime)
        {
            if (!_entries.TryGetValue(uid, out var entry) || (entry.Flags & EntityTimerFlags.IgnorePause) != 0)
                return;

            // Don't double-shift if an earlier EntityUnpausedEvent handler already rescheduled this timer.
            if (entry.Queued && entry.ScheduledAt > curTime - pausedTime)
                return;

            var wakeTime = entry.WakeTime > TimeSpan.Zero ? entry.WakeTime + pausedTime : entry.WakeTime;
            SaveAndEnqueue(uid, entry, wakeTime, curTime);
        }

        public override void ProcessDue(TimeSpan curTime)
        {
            if (ActiveCount == 0 || !_heap.TryPeek(out _, out var earliest))
            {
                NextWakeTime = TimeSpan.MaxValue;
                return;
            }

            if (curTime < earliest)
            {
                NextWakeTime = earliest;
                return;
            }

            CollectDue(curTime);
            DispatchDue(curTime);
        }

        public override void Clear()
        {
            _entries.Clear();
            _heap.Clear();
            _due.Clear();
            _scratch.Clear();
            ActiveCount = 0;
            NextWakeTime = TimeSpan.MaxValue;
        }

        private void CollectDue(TimeSpan curTime)
        {
            _due.Clear();

            while (_heap.TryPeek(out var top, out var wakeTime))
            {
                if (curTime < wakeTime)
                    break;

                _heap.Dequeue();

                var meta = top.Meta;
                if (meta.EntityLifeStage >= EntityLifeStage.Terminating)
                    continue;

                if (IsSuspended(meta, top.Flags))
                {
                    if (_entries.TryGetValue(top.Uid, out var paused) && paused.Version == top.Version)
                    {
                        paused.Queued = false;
                        _entries[top.Uid] = paused;
                    }
                    continue;
                }

                if (!_entries.TryGetValue(top.Uid, out var entry) || entry.Version != top.Version)
                    continue;

                if (entry.Interval > TimeSpan.Zero)
                {
                    var intervalTicks = entry.Interval.Ticks;
                    var deltaTicks = curTime.Ticks - wakeTime.Ticks;
                    var steps = deltaTicks > 0 ? deltaTicks / intervalTicks + 1 : 1;
                    var elapsed = steps > uint.MaxValue ? uint.MaxValue : (uint)steps;
                    var nextWake = new TimeSpan(wakeTime.Ticks + steps * intervalTicks);

                    var version = NextVersion();
                    entry.WakeTime = nextWake;
                    entry.ScheduledAt = curTime;
                    entry.Version = version;
                    entry.Queued = true;
                    _entries[top.Uid] = entry;

                    _heap.Enqueue(new QueueNode(top.Uid, meta, version, entry.Flags), nextWake);
                    _due.Add(new DueEntry(top.Uid, meta, wakeTime, elapsed, version, entry.Flags));
                }
                else
                {
                    _entries.Remove(top.Uid);
                    owner.UntrackEntity(top.Uid);
                    _due.Add(new DueEntry(top.Uid, meta, wakeTime, 1, 0, entry.Flags));
                }
            }

            ActiveCount = _entries.Count;
            if (ActiveCount == 0)
            {
                _heap.Clear();
                NextWakeTime = TimeSpan.MaxValue;
            }
            else
            {
                CompactIfNeeded();
                RefreshNextWakeTime();
            }
        }

        private void DispatchDue(TimeSpan curTime)
        {
            for (var i = 0; i < _due.Count; i++)
            {
                var item = _due[i];
                var meta = item.Meta;
                if (meta.EntityLifeStage >= EntityLifeStage.Terminating)
                    continue;

                if (_due.Count > 1 && WasModifiedDuringDispatch(item))
                    continue;

                if (IsSuspended(meta, item.Flags))
                {
                    SuspendAfterDispatch(item, curTime);
                    continue;
                }

                var ev = new EntityTimerEvent<TComp>(item.WakeTime, meta, item.ElapsedCount);
                entMan.EventBus.RaiseLocalEvent(item.Uid, ref ev);
            }
        }

        private void RebuildHeap()
        {
            _heap.Clear();
            if (_entries.Count == 0)
            {
                ActiveCount = 0;
                NextWakeTime = TimeSpan.MaxValue;
                return;
            }

            _scratch.Clear();
            foreach (var (uid, entry) in _entries)
            {
                if (entry.Meta.EntityLifeStage >= EntityLifeStage.Terminating)
                    _scratch.Add(uid);
            }

            for (var i = 0; i < _scratch.Count; i++)
            {
                if (_entries.Remove(_scratch[i]))
                    owner.UntrackEntity(_scratch[i]);
            }

            _scratch.Clear();
            foreach (var (uid, entry) in _entries)
            {
                if (IsSuspended(entry.Meta, entry.Flags))
                {
                    if (entry.Queued)
                        _scratch.Add(uid);
                    continue;
                }

                _heap.Enqueue(new QueueNode(uid, entry.Meta, entry.Version, entry.Flags), entry.WakeTime);
            }

            for (var i = 0; i < _scratch.Count; i++)
            {
                var uid = _scratch[i];
                if (_entries.TryGetValue(uid, out var entry))
                {
                    entry.Queued = false;
                    _entries[uid] = entry;
                }
            }

            ActiveCount = _entries.Count;
            RefreshNextWakeTime();
        }

        private static bool IsSuspended(MetaDataComponent meta, EntityTimerFlags flags)
        {
            return meta.EntityPaused && (flags & EntityTimerFlags.IgnorePause) == 0;
        }

        private uint NextVersion()
        {
            return ++_nextVersion == 0 ? ++_nextVersion : _nextVersion;
        }

        private bool TryGetLiveEntry(EntityUid uid, out Entry entry)
        {
            if (ActiveCount > 0 &&
                _entries.TryGetValue(uid, out entry) &&
                entry.Meta.EntityLifeStage < EntityLifeStage.Terminating)
            {
                return true;
            }

            entry = default;
            return false;
        }

        private void SaveAndEnqueue(EntityUid uid, Entry entry, TimeSpan wakeTime, TimeSpan curTime)
        {
            var suspend = IsSuspended(entry.Meta, entry.Flags);
            var version = NextVersion();
            entry.WakeTime = wakeTime;
            entry.ScheduledAt = curTime;
            entry.Version = version;
            entry.Queued = !suspend;

            _entries[uid] = entry;
            ActiveCount = _entries.Count;

            if (!suspend)
            {
                _heap.Enqueue(new QueueNode(uid, entry.Meta, version, entry.Flags), wakeTime);
                if (wakeTime < NextWakeTime)
                    NextWakeTime = wakeTime;
                owner.NotifyWakeTime(wakeTime);
            }

            CompactIfNeeded();
        }

        private void RefreshNextWakeTime()
        {
            NextWakeTime = ActiveCount > 0 && _heap.TryPeek(out _, out var next)
                ? next
                : TimeSpan.MaxValue;
        }

        private bool WasModifiedDuringDispatch(DueEntry item)
        {
            if (item.RescheduledVersion == 0)
                return _entries.ContainsKey(item.Uid);

            return !_entries.TryGetValue(item.Uid, out var cur) || cur.Version != item.RescheduledVersion;
        }

        private void SuspendAfterDispatch(DueEntry item, TimeSpan curTime)
        {
            if (item.RescheduledVersion != 0)
            {
                if (_entries.TryGetValue(item.Uid, out var cur) && cur.Version == item.RescheduledVersion)
                {
                    cur.WakeTime = item.WakeTime;
                    cur.Version = NextVersion();
                    cur.Queued = false;
                    _entries[item.Uid] = cur;
                }
                return;
            }

            if (Schedule(item.Uid, item.WakeTime, TimeSpan.Zero, item.Meta, item.Flags, curTime))
                owner.TrackEntity(item.Uid);
        }

        private void CompactIfNeeded()
        {
            if (_heap.Count > ActiveCount * 2 + 64)
                RebuildHeap();
        }
    }

    #endregion
}
