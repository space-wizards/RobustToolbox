using System;
using Robust.Shared.GameObjects;

namespace Robust.Shared.Timing;

[Flags]
public enum TimerFlags : byte
{
    None = 0,
    IgnorePause = 1 << 0,
}

[ByRefEvent]
public readonly record struct TimerEvent<TComp>(
    TimeSpan ScheduledTime,
    MetaDataComponent Meta,
    uint ElapsedCount = 1)
    where TComp : IComponent;
