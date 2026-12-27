using System;
using System.Runtime.CompilerServices;
using Robust.Shared.GameObjects;

namespace Robust.Shared.Timing;

public sealed partial class EntityTimerSystem
{
    #region Schedule

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Schedule<TComp>(
        EntityUid uid,
        TimeSpan wakeTime,
        MetaDataComponent? meta = null,
        EntityTimerFlags flags = EntityTimerFlags.None)
        where TComp : IComponent
    {
        ScheduleInternal<TComp>(uid, wakeTime, TimeSpan.Zero, meta, flags);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Schedule<TComp>(
        Entity<TComp> ent,
        TimeSpan wakeTime,
        MetaDataComponent? meta = null,
        EntityTimerFlags flags = EntityTimerFlags.None)
        where TComp : IComponent
    {
        ScheduleInternal<TComp>(ent.Owner, wakeTime, TimeSpan.Zero, meta, flags);
    }

    public TimeSpan ScheduleAfter<TComp>(
        EntityUid uid,
        TimeSpan delay,
        MetaDataComponent? meta = null,
        EntityTimerFlags flags = EntityTimerFlags.None)
        where TComp : IComponent
    {
        var wakeTime = delay <= TimeSpan.Zero ? _timing.CurTime : _timing.CurTime + delay;
        ScheduleInternal<TComp>(uid, wakeTime, TimeSpan.Zero, meta, flags);
        return wakeTime;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public TimeSpan ScheduleAfter<TComp>(
        Entity<TComp> ent,
        TimeSpan delay,
        MetaDataComponent? meta = null,
        EntityTimerFlags flags = EntityTimerFlags.None)
        where TComp : IComponent
    {
        return ScheduleAfter<TComp>(ent.Owner, delay, meta, flags);
    }

    public TimeSpan ScheduleRepeating<TComp>(
        EntityUid uid,
        TimeSpan interval,
        TimeSpan? firstDelay = null,
        MetaDataComponent? meta = null,
        EntityTimerFlags flags = EntityTimerFlags.None)
        where TComp : IComponent
    {
        if (interval <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(interval), "Timer interval must be positive.");

        var delay = firstDelay ?? interval;
        var wakeTime = delay <= TimeSpan.Zero ? _timing.CurTime : _timing.CurTime + delay;
        ScheduleInternal<TComp>(uid, wakeTime, interval, meta, flags);
        return wakeTime;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public TimeSpan ScheduleRepeating<TComp>(
        Entity<TComp> ent,
        TimeSpan interval,
        TimeSpan? firstDelay = null,
        MetaDataComponent? meta = null,
        EntityTimerFlags flags = EntityTimerFlags.None)
        where TComp : IComponent
    {
        return ScheduleRepeating<TComp>(ent.Owner, interval, firstDelay, meta, flags);
    }

    /// <summary>
    /// Schedules <paramref name="wakeTime"/> only if no timer is set for <typeparamref name="TComp"/> or it is earlier than the current one.
    /// </summary>
    public bool ScheduleEarliest<TComp>(
        EntityUid uid,
        TimeSpan wakeTime,
        MetaDataComponent? meta = null,
        EntityTimerFlags flags = EntityTimerFlags.None)
        where TComp : IComponent
    {
        if (!EntityManager.MetaQuery.Resolve(uid, ref meta, false) || meta.EntityLifeStage >= EntityLifeStage.Terminating)
            return false;

        var queue = GetOrCreateQueue<TComp>();
        if (!queue.ScheduleEarliest(uid, wakeTime, meta, flags, _timing.CurTime, out var added))
            return false;

        if (added)
            TrackEntity(uid);

        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool ScheduleEarliest<TComp>(
        Entity<TComp> ent,
        TimeSpan wakeTime,
        MetaDataComponent? meta = null,
        EntityTimerFlags flags = EntityTimerFlags.None)
        where TComp : IComponent
    {
        return ScheduleEarliest<TComp>(ent.Owner, wakeTime, meta, flags);
    }

    #endregion

    #region Modify

    public bool TryReschedule<TComp>(EntityUid uid, TimeSpan wakeTime)
        where TComp : IComponent
    {
        var queue = TryGetQueue<TComp>();
        return queue != null && queue.TryReschedule(uid, wakeTime, _timing.CurTime);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryReschedule<TComp>(Entity<TComp> ent, TimeSpan wakeTime)
        where TComp : IComponent
    {
        return TryReschedule<TComp>(ent.Owner, wakeTime);
    }

    public bool Delay<TComp>(EntityUid uid, TimeSpan delta)
        where TComp : IComponent
    {
        var queue = TryGetQueue<TComp>();
        return queue != null && queue.Delay(uid, delta, _timing.CurTime);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Delay<TComp>(Entity<TComp> ent, TimeSpan delta)
        where TComp : IComponent
    {
        return Delay<TComp>(ent.Owner, delta);
    }

    #endregion

    #region Cancel

    public bool Cancel<TComp>(EntityUid uid)
        where TComp : IComponent
    {
        if (_trackedEntities.Count == 0)
            return false;

        var queue = TryGetQueue<TComp>();
        if (queue == null || !queue.RemoveWithoutUntrack(uid))
            return false;

        UntrackEntity(uid);
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Cancel<TComp>(Entity<TComp> ent)
        where TComp : IComponent
    {
        return Cancel<TComp>(ent.Owner);
    }

    public int CancelAll(EntityUid uid)
    {
        if (_trackedEntities.Count == 0 || !_trackedEntities.Remove(uid))
            return 0;

        var cancelled = 0;
        for (var i = 0; i < _queues.Count; i++)
        {
            var queue = _queues[i];
            if (queue.ActiveCount > 0 && queue.RemoveWithoutUntrack(uid))
                cancelled++;
        }

        return cancelled;
    }

    #endregion

    #region Queries

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool IsScheduled<TComp>(EntityUid uid)
        where TComp : IComponent
    {
        var queue = TryGetQueue<TComp>();
        return queue != null && queue.Contains(uid);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool IsScheduled<TComp>(Entity<TComp> ent)
        where TComp : IComponent
    {
        return IsScheduled<TComp>(ent.Owner);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool HasAnyScheduled(EntityUid uid)
    {
        return _trackedEntities.Count > 0 && _trackedEntities.ContainsKey(uid);
    }

    public bool TryGetScheduledTime<TComp>(EntityUid uid, out TimeSpan wakeTime)
        where TComp : IComponent
    {
        var queue = TryGetQueue<TComp>();
        if (queue != null)
            return queue.TryGetScheduledTime(uid, out wakeTime);

        wakeTime = default;
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryGetScheduledTime<TComp>(Entity<TComp> ent, out TimeSpan wakeTime)
        where TComp : IComponent
    {
        return TryGetScheduledTime<TComp>(ent.Owner, out wakeTime);
    }

    public bool TryGetRemainingTime<TComp>(EntityUid uid, out TimeSpan remaining)
        where TComp : IComponent
    {
        var queue = TryGetQueue<TComp>();
        if (queue != null)
            return queue.TryGetRemainingTime(uid, _timing.CurTime, out remaining);

        remaining = default;
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryGetRemainingTime<TComp>(Entity<TComp> ent, out TimeSpan remaining)
        where TComp : IComponent
    {
        return TryGetRemainingTime<TComp>(ent.Owner, out remaining);
    }

    public bool TryGetInterval<TComp>(EntityUid uid, out TimeSpan interval)
        where TComp : IComponent
    {
        var queue = TryGetQueue<TComp>();
        if (queue != null)
            return queue.TryGetInterval(uid, out interval);

        interval = default;
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryGetInterval<TComp>(Entity<TComp> ent, out TimeSpan interval)
        where TComp : IComponent
    {
        return TryGetInterval<TComp>(ent.Owner, out interval);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int GetScheduledCount<TComp>()
        where TComp : IComponent
    {
        var queue = TryGetQueue<TComp>();
        return queue?.ActiveCount ?? 0;
    }

    #endregion

    private void ScheduleInternal<TComp>(
        EntityUid uid,
        TimeSpan wakeTime,
        TimeSpan interval,
        MetaDataComponent? meta,
        EntityTimerFlags flags)
        where TComp : IComponent
    {
        if (!EntityManager.MetaQuery.Resolve(uid, ref meta, false) || meta.EntityLifeStage >= EntityLifeStage.Terminating)
            return;

        var queue = GetOrCreateQueue<TComp>();
        if (queue.Schedule(uid, wakeTime, interval, meta, flags, _timing.CurTime))
            TrackEntity(uid);
    }
}
