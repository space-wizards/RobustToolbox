using System;
using System.Collections.Generic;
using System.IO;
using Lidgren.Network;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Serialization;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

#nullable disable

namespace Robust.Shared.Network.Messages;

/// <summary>
/// Sent unreliably by the client every tick with every input command the server hasn't acknowledged yet,
/// so a lost packet is covered by the next one instead of waiting for a resend.
/// </summary>
public sealed class MsgInputCmds : NetMessage
{
    /// <summary>
    /// Hard cap of commands in queue.
    /// </summary>
    public const int MaxCommands = 64;

    /// <summary>
    /// Most serialized command bytes written to one message.
    /// </summary>
    /// <remarks>
    /// Above roughly the MTU the message is split into fragments. That's fine, it's unreliable and resent every tick,
    /// so losing any fragment only costs that tick's copy.
    /// </remarks>
    public const int MaxCommandBytes = 1024;

    public override MsgGroups MsgGroup => MsgGroups.Entity;

    /// <summary>
    /// Sequence of the command before the first one in <see cref="Commands"/> so the server can tell whether it has
    /// missed any.
    /// </summary>
    public uint PreviousSequence;

    /// <summary>
    /// <see cref="FullInputCmdMessage"/>s and <see cref="SequencedPredictiveEvent"/>s, oldest first.
    /// </summary>
    public List<EntityEventArgs> Commands = new();

    /// <summary>
    /// Sequence of an entry of <see cref="Commands"/>.
    /// </summary>
    public static uint GetSequence(EntityEventArgs command)
    {
        return command switch
        {
            FullInputCmdMessage input => input.InputSequence,
            SequencedPredictiveEvent ev => ev.Sequence,
            _ => throw new ArgumentException($"Unexpected command type {command.GetType()}"),
        };
    }

    public override void ReadFromBuffer(NetIncomingMessage buffer, IRobustSerializer serializer)
    {
        PreviousSequence = buffer.ReadUInt32();
        var count = buffer.ReadByte();
        if (count > MaxCommands)
            throw new InvalidDataException($"Too many input commands: {count}");

        Commands = new List<EntityEventArgs>(count);
        var state = new CompactState(PreviousSequence);
        for (var i = 0; i < count; i++)
        {
            Commands.Add(ReadCommand(buffer, serializer, ref state));
        }
    }

    public override void WriteToBuffer(NetOutgoingMessage buffer, IRobustSerializer serializer)
    {
        buffer.Write(PreviousSequence);

        // The count goes first but only covers the commands that fit. Any that don't just go in next tick.
        var countPosition = buffer.LengthBits;
        buffer.Write((byte) 0);
        var start = buffer.LengthBits;

        var count = 0;
        var state = new CompactState(PreviousSequence);
        foreach (var cmd in Commands)
        {
            if (count == MaxCommands)
                break;

            var before = buffer.LengthBits;
            WriteCommand(buffer, serializer, cmd, ref state);

            if (count > 0 && buffer.LengthBits - start > MaxCommandBytes * 8)
            {
                buffer.LengthBits = before;
                break;
            }

            count++;
        }

        buffer.WriteAt(countPosition, (byte) count);
    }

    // Cheap flags so we can dump any repeat data like clicked entity etc.
    [Flags]
    private enum CommandFlags : byte
    {
        None = 0,
        PredictiveEvent = 1 << 0,
        Down = 1 << 1,
        SameCoordinates = 1 << 2,
        SameScreenCoordinates = 1 << 3,
        HasUid = 1 << 4,
        SameCoordinatesEntity = 1 << 5,
        WholeScreenCoordinates = 1 << 6,
        SameWindow = 1 << 7,
    }

    private struct CompactState(uint sequence)
    {
        public uint Sequence = sequence;
        public uint Tick;
        public NetCoordinates Coordinates = NetCoordinates.Invalid;
        public ScreenCoordinates ScreenCoordinates = ScreenCoordinates.Invalid;
    }

    private static void WriteCommand(
        NetOutgoingMessage buffer,
        IRobustSerializer serializer,
        EntityEventArgs command,
        ref CompactState state)
    {
        switch (command)
        {
            case FullInputCmdMessage input:
            {
                var flags = CommandFlags.None;

                if (input.State == BoundKeyState.Down)
                    flags |= CommandFlags.Down;

                if (input.Coordinates.Equals(state.Coordinates))
                    flags |= CommandFlags.SameCoordinates;

                if (input.ScreenCoordinates.Equals(state.ScreenCoordinates))
                    flags |= CommandFlags.SameScreenCoordinates;

                if (input.Uid.IsValid())
                    flags |= CommandFlags.HasUid;

                if (input.Coordinates.NetEntity == state.Coordinates.NetEntity)
                    flags |= CommandFlags.SameCoordinatesEntity;

                // Screen coordinates are mouse pixels so they're nearly always whole.
                if (IsWhole(input.ScreenCoordinates.Position.X) && IsWhole(input.ScreenCoordinates.Position.Y))
                    flags |= CommandFlags.WholeScreenCoordinates;

                if (input.ScreenCoordinates.Window == state.ScreenCoordinates.Window)
                    flags |= CommandFlags.SameWindow;

                buffer.Write((byte) flags);
                WriteSequenceAndTick(buffer, input.InputSequence, input.Tick, ref state);
                buffer.Write(input.SubTick);
                buffer.WriteVariableUInt32((uint) (int) input.InputFunctionId);

                if ((flags & CommandFlags.SameCoordinates) == 0)
                {
                    if ((flags & CommandFlags.SameCoordinatesEntity) == 0)
                        buffer.WriteVariableInt32(input.Coordinates.NetEntity.Id);

                    buffer.Write(input.Coordinates.Position.X);
                    buffer.Write(input.Coordinates.Position.Y);
                    state.Coordinates = input.Coordinates;
                }

                if ((flags & CommandFlags.SameScreenCoordinates) == 0)
                {
                    if ((flags & CommandFlags.WholeScreenCoordinates) != 0)
                    {
                        buffer.WriteVariableInt32((int) input.ScreenCoordinates.Position.X);
                        buffer.WriteVariableInt32((int) input.ScreenCoordinates.Position.Y);
                    }
                    else
                    {
                        buffer.Write(input.ScreenCoordinates.Position.X);
                        buffer.Write(input.ScreenCoordinates.Position.Y);
                    }

                    if ((flags & CommandFlags.SameWindow) == 0)
                        buffer.WriteVariableInt32(input.ScreenCoordinates.Window.Value);

                    state.ScreenCoordinates = input.ScreenCoordinates;
                }

                if ((flags & CommandFlags.HasUid) != 0)
                    buffer.WriteVariableInt32(input.Uid.Id);

                break;
            }
            case SequencedPredictiveEvent ev:
            {
                buffer.Write((byte) CommandFlags.PredictiveEvent);
                WriteSequenceAndTick(buffer, ev.Sequence, ev.Tick, ref state);

                using var stream = new MemoryStream();
                serializer.Serialize(stream, ev.Event);
                buffer.WriteVariableInt32((int) stream.Length);
                buffer.Write(stream.GetBuffer(), 0, (int) stream.Length);
                break;
            }
            default:
                throw new ArgumentException($"Unexpected command type {command.GetType()}");
        }
    }

    private static EntityEventArgs ReadCommand(NetIncomingMessage buffer, IRobustSerializer serializer, ref CompactState state)
    {
        var flags = (CommandFlags) buffer.ReadByte();
        var (sequence, tick) = ReadSequenceAndTick(buffer, ref state);

        if ((flags & CommandFlags.PredictiveEvent) != 0)
        {
            var length = buffer.ReadVariableInt32();
            buffer.AssertAtLeastSize(length);
            using var stream = RobustMemoryManager.GetMemoryStream(length);
            buffer.ReadAlignedMemory(stream, length);
            if (serializer.Deserialize(stream) is not EntityEventArgs ev)
                throw new InvalidDataException("Predictive event wasn't an EntityEventArgs");

            return new SequencedPredictiveEvent
            {
                Sequence = sequence,
                Tick = tick,
                Event = ev,
            };
        }

        var subTick = buffer.ReadUInt16();
        var function = new KeyFunctionId((int) buffer.ReadVariableUInt32());

        if ((flags & CommandFlags.SameCoordinates) == 0)
        {
            var entity = (flags & CommandFlags.SameCoordinatesEntity) != 0
                ? state.Coordinates.NetEntity
                : new NetEntity(buffer.ReadVariableInt32());
            var x = buffer.ReadFloat();
            var y = buffer.ReadFloat();
            state.Coordinates = new NetCoordinates(entity, x, y);
        }

        if ((flags & CommandFlags.SameScreenCoordinates) == 0)
        {
            float x, y;
            if ((flags & CommandFlags.WholeScreenCoordinates) != 0)
            {
                x = buffer.ReadVariableInt32();
                y = buffer.ReadVariableInt32();
            }
            else
            {
                x = buffer.ReadFloat();
                y = buffer.ReadFloat();
            }

            var window = (flags & CommandFlags.SameWindow) != 0
                ? state.ScreenCoordinates.Window
                : new WindowId(buffer.ReadVariableInt32());
            state.ScreenCoordinates = new ScreenCoordinates(x, y, window);
        }

        var uid = (flags & CommandFlags.HasUid) != 0
            ? new NetEntity(buffer.ReadVariableInt32())
            : NetEntity.Invalid;

        return new FullInputCmdMessage(
            tick,
            subTick,
            function,
            (flags & CommandFlags.Down) != 0 ? BoundKeyState.Down : BoundKeyState.Up,
            state.Coordinates,
            state.ScreenCoordinates,
            uid)
        {
            InputSequence = sequence,
        };
    }

    private static bool IsWhole(float value)
    {
        return value is >= int.MinValue and <= int.MaxValue
               && (int) value == value
               && !(value == 0 && float.IsNegative(value));
    }

    private static void WriteSequenceAndTick(NetOutgoingMessage buffer, uint sequence, GameTick tick, ref CompactState state)
    {
        // Oldest first so sequences always go up.
        buffer.WriteVariableUInt32(sequence - state.Sequence);
        buffer.WriteVariableInt32(unchecked((int) (tick.Value - state.Tick)));
        state.Sequence = sequence;
        state.Tick = tick.Value;
    }

    private static (uint Sequence, GameTick Tick) ReadSequenceAndTick(NetIncomingMessage buffer, ref CompactState state)
    {
        state.Sequence += buffer.ReadVariableUInt32();
        state.Tick = unchecked(state.Tick + (uint) buffer.ReadVariableInt32());
        return (state.Sequence, new GameTick(state.Tick));
    }
}
