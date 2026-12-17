using System;
using System.Collections.Generic;
using System.IO;
using Lidgren.Network;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Serialization;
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
    public const int MaxCommands = 12;

    /// <summary>
    /// Most serialized command bytes written to one message.
    /// </summary>
    public const int MaxCommandBytes = 512;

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
        for (var i = 0; i < count; i++)
        {
            var length = buffer.ReadVariableInt32();
            buffer.AssertAtLeastSize(length);
            using var stream = RobustMemoryManager.GetMemoryStream(length);
            buffer.ReadAlignedMemory(stream, length);
            var command = serializer.Deserialize(stream);
            if (command is not FullInputCmdMessage and not SequencedPredictiveEvent)
                throw new InvalidDataException($"Unexpected command type: {command?.GetType()}");

            Commands.Add((EntityEventArgs) command);
        }
    }

    public override void WriteToBuffer(NetOutgoingMessage buffer, IRobustSerializer serializer)
    {
        buffer.Write(PreviousSequence);

        // Serialize first so the count only covers the commands that fit. The server takes them in order, so dropping
        // the newest ones just means they go out next tick.
        var stream = new MemoryStream();
        Span<int> ends = stackalloc int[MaxCommands];
        var count = 0;

        foreach (var cmd in Commands)
        {
            if (count == MaxCommands)
                break;

            serializer.Serialize(stream, cmd);

            if (count > 0 && stream.Length > MaxCommandBytes)
                break;

            ends[count++] = (int) stream.Length;
        }

        buffer.Write((byte) count);

        var data = stream.GetBuffer();
        var start = 0;
        for (var i = 0; i < count; i++)
        {
            var length = ends[i] - start;
            buffer.WriteVariableInt32(length);
            buffer.Write(data, start, length);
            start = ends[i];
        }
    }
}
