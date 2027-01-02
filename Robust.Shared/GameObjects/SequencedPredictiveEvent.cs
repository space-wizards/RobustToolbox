using System;
using Robust.Shared.Serialization;
using Robust.Shared.Timing;

namespace Robust.Shared.GameObjects;

/// <summary>
/// A predictive event marked with <see cref="RedundantPredictiveEventAttribute"/> as sent in
/// <see cref="Network.Messages.MsgInputCmds"/> alongside input commands.
/// </summary>
[Serializable, NetSerializable]
public sealed class SequencedPredictiveEvent : EntityEventArgs
{
    /// <summary>
    /// The event's sequence number.
    /// </summary>
    public uint Sequence;

    /// <summary>
    /// The tick the client raised the event on.
    /// </summary>
    public GameTick Tick;

    [NetValidate]
    public EntityEventArgs Event = default!;
}
