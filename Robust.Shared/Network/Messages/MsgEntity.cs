using System;
using System.IO;
using Lidgren.Network;
using Robust.Shared.GameObjects;
using Robust.Shared.Log;
using Robust.Shared.Serialization;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

#nullable disable

namespace Robust.Shared.Network.Messages
{
    public sealed class MsgEntity : NetMessage
    {
        public override MsgGroups MsgGroup => MsgGroups.EntityEvent;

        public EntityMessageType Type { get; set; }

        public EntityEventArgs SystemMessage { get; set; }
        public uint Sequence { get; set; }
        public GameTick SourceTick { get; set; }

        public override void ReadFromBuffer(NetIncomingMessage buffer, IRobustSerializer serializer)
        {
            Type = (EntityMessageType)buffer.ReadByte();
            SourceTick = buffer.ReadGameTick();
            Sequence = buffer.ReadUInt32();

            switch (Type)
            {
                case EntityMessageType.SystemMessage:
                {
                    var length = buffer.ReadVariableInt32();
                    buffer.AssertAtLeastSize(length);

                    // Length is bad validation.
                    if ((buffer.Position & 7) != 0)
                    {
                        Type = EntityMessageType.Error;
                        Logger.GetSawmill("net").Error($"{MsgChannel}: dropping {nameof(MsgEntity)} as read position in message is not byte-aligned.");
                        break;
                    }

                    var payloadPosition = buffer.PositionInBytes;
                    using var stream = new MemoryStream(buffer.Data, payloadPosition, length, false);

                    // Check if we even know the type.
                    if (!serializer.TryGetSerializedType(stream, out var eventType))
                        throw new InvalidDataException("Unknown entity event type.");

                    // Only accept EntityEventArgs in MsgEntity (at least that's what eventbus limits it to right now).
                    if (!typeof(EntityEventArgs).IsAssignableFrom(eventType))
                        throw new InvalidDataException($"Invalid entity event type {eventType.Name}.");

                    // If EntityEventArgs has the size attribute validate it here
                    serializer.ValidateSerializedSize(eventType, length);

                    // Check if there's even any subscribers
                    // If there are none then no point wasting time deserializing and dump it.
                    // This may also be a legitimate content bug.
                    if (!serializer.EntityManager.EventBus.CanReceiveNetworkEvent(eventType))
                    {
                        Logger.GetSawmill("net").Debug($"{MsgChannel}: dropping unhandled entity event {eventType.Name}.");
                        Type = EntityMessageType.Error;
                        buffer.Position += length * 8;
                        break;
                    }

                    // DeSerialize runs validation separately on the EntityEventArgs.
                    // We just check the length first before bothering to pass it through.
                    SystemMessage = serializer.Deserialize<EntityEventArgs>(stream);
                    buffer.Position += length * 8;
                    NetSizeStats.Record(NetSizeStatKind.EntityEvent, SystemMessage.GetType(), length);
                    NetSizeStats.RecordSerializableMembers(SystemMessage, serializer);
                    break;
                }
                default:
                    throw new InvalidDataException($"Invalid {nameof(EntityMessageType)} {(byte) Type}.");
            }
        }

        public override void WriteToBuffer(NetOutgoingMessage buffer, IRobustSerializer serializer)
        {
            buffer.Write((byte)Type);
            buffer.Write(SourceTick);
            buffer.Write(Sequence);

            switch (Type)
            {
                case EntityMessageType.SystemMessage:
                {
                    var stream = new MemoryStream();

                    serializer.Serialize(stream, SystemMessage);

                    buffer.WriteVariableInt32((int)stream.Length);
                    buffer.Write(stream.AsSpan());
                }
                    break;
            }
        }

        public override string ToString()
        {
            var timingData = $"T: {SourceTick} S: {Sequence}";
            switch (Type)
            {
                case EntityMessageType.Error:
                    return "MsgEntity Error";
                case EntityMessageType.SystemMessage:
                    return $"MsgEntity Comp, {timingData}, {SystemMessage}";
                default:
                    throw new ArgumentOutOfRangeException();
            }
        }
    }
}
