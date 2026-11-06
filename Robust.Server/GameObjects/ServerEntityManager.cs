using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using JetBrains.Annotations;
using Prometheus;
using Robust.Server.GameStates;
using Robust.Server.Player;
using Robust.Shared;
using Robust.Shared.Configuration;
using Robust.Shared.Enums;
#if EXCEPTION_TOLERANCE
using Robust.Shared.Exceptions;
#endif
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.IoC;
using Robust.Shared.Log;
using Robust.Shared.Network;
using Robust.Shared.Network.Messages;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Replays;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Robust.Server.GameObjects
{
    /// <summary>
    /// Manager for entities -- controls things like template loading and instantiation
    /// </summary>
    [UsedImplicitly] // DI Container
    public sealed partial class ServerEntityManager : EntityManager, IServerEntityManager
    {
        private static readonly Gauge EntitiesCount = Metrics.CreateGauge(
            "robust_entities_count",
            "Amount of alive entities.");

        [Dependency] private IReplayRecordingManager _replay = default!;
        [Dependency] private IServerNetManager _networkManager = default!;
        [Dependency] private IGameTiming _gameTiming = default!;
        [Dependency] private IPlayerManager _playerManager = default!;
        [Dependency] private IConfigurationManager _configurationManager = default!;
#if EXCEPTION_TOLERANCE
        [Dependency] private IRuntimeLog _runtimeLog = default!;
#endif

        private ISawmill _netEntSawmill = default!;
        private PvsSystem _pvs = default!;
        private Histogram? _tickUpdateHistogram;
        private Histogram.Child? _entityNetHistogram;

        public override void Initialize()
        {
            _netEntSawmill = LogManager.GetSawmill("net.ent");

            SetupNetworking();
            ReceivedSystemMessage += (_, systemMsg) => EventBus.RaiseEvent(EventSource.Network, systemMsg);

            base.Initialize();
        }

        public override void Startup()
        {
            base.Startup();
            _pvs = System<PvsSystem>();
        }

        internal override EntityUid CreateEntity(string? prototypeName, out MetaDataComponent metadata, IEntityLoadContext? context = null)
        {
            if (prototypeName == null)
                return base.CreateEntity(prototypeName, out metadata, context);

            if (!PrototypeManager.TryIndex<EntityPrototype>(prototypeName, out var prototype))
                throw new EntityCreationException($"Attempted to spawn an entity with an invalid prototype: {prototypeName}");

            var entity = base.CreateEntity(prototype, out metadata, context);

            // At this point in time, all data configure on the entity *should* be purely from the prototype.
            // As such, we can reset the modified ticks to Zero,
            // which indicates "not different from client's own deserialization".
            // So the initial data for the component or even the creation doesn't have to be sent over the wire.
            ClearTicks(entity, prototype);
            return entity;
        }

        /// <inheritdoc />
        public override void RaiseSharedEvent<T>(T message, EntityUid? user = null)
        {
            if (user != null)
            {
                var filter = Filter.Broadcast().RemoveWhereAttachedEntity(e => e == user.Value);
                foreach (var session in filter.Recipients)
                {
                    EntityNetManager.SendSystemNetworkMessage(message, session.Channel);
                }
            }
            else
            {
                EntityNetManager.SendSystemNetworkMessage(message);
            }
        }

        /// <inheritdoc />
        public override void RaiseSharedEvent<T>(T message, ICommonSession? user = null)
        {
            if (user != null)
            {
                var filter = Filter.Broadcast().RemovePlayer(user);
                foreach (var session in filter.Recipients)
                {
                    EntityNetManager.SendSystemNetworkMessage(message, session.Channel);
                }
            }
            else
            {
                EntityNetManager.SendSystemNetworkMessage(message);
            }
        }

        private void ClearTicks(EntityUid entity, EntityPrototype prototype)
        {
            foreach (var (netId, component) in GetNetComponents(entity))
            {
                // Make sure to ONLY get components that are defined in the prototype.
                // Others could be instantiated directly by AddComponent (e.g. ContainerManager).
                // And those aren't guaranteed to exist on the client, so don't clear them.
                var compName = ComponentFactory.GetComponentName(netId);
                if (prototype.Components.ContainsKey(compName))
                    component.ClearTicks();
            }
        }

        internal override void SetLifeStage(MetaDataComponent meta, EntityLifeStage stage)
        {
            base.SetLifeStage(meta, stage);
            _pvs.SyncMetadata(meta);
        }

        #region IEntityNetworkManager impl

        public override IEntityNetworkManager EntityNetManager => this;

        /// <inheritdoc />
        public event EventHandler<object>? ReceivedSystemMessage;

        private readonly PriorityQueue<(ulong arrival, MsgEntity msg)> _queue = new(new MessageSequenceComparer());

        // PriorityQueue isn't stable, and non-predicted messages all have Sequence 0.
        // Without this, same-tick messages from a client could be dispatched in a different order than they were sent.
        private ulong _incomingMsgSequence;

        // Sequenced client messages need scheduling state per session; SourceTick alone can reorder them.
        private readonly Dictionary<ICommonSession, SequencedMessageState> _sequencedMessageStates =
            new();

        // Amount of messages currently in _queue per client, so one client can't make us hold on to unlimited messages.
        private readonly Dictionary<INetChannel, int> _queuedMsgCounts = new();

        private bool _logLateMsgs;
        private int _maxTickLead;
        private int _maxQueuedPerClient;

        /// <inheritdoc />
        public void SetupNetworking()
        {
            _networkManager.RegisterNetMessage<MsgEntity>(HandleEntityNetworkMessage);
            _networkManager.RegisterNetMessage<MsgInputCmds>(HandleInputCmds);

            _playerManager.PlayerStatusChanged += OnPlayerStatusChanged;

            _configurationManager.OnValueChanged(CVars.NetLogLateMsg, b => _logLateMsgs = b, true);
            _configurationManager.OnValueChanged(CVars.NetEntityMsgMaxTickLead, i => _maxTickLead = i, true);
            _configurationManager.OnValueChanged(CVars.NetEntityMsgMaxQueuedPerClient, i => _maxQueuedPerClient = i, true);
        }

        /// <inheritdoc />
        public override void TickUpdate(float frameTime, bool noPredictions, Histogram? histogram)
        {
            UpdateTickHistogram(histogram);

            using (_entityNetHistogram?.NewTimer())
            {
                while (_queue.Count != 0 && _queue.Peek().msg.SourceTick <= _gameTiming.CurTick)
                {
                    var msg = _queue.Take().msg;
                    DecrementQueuedCount(msg.MsgChannel);
                    DispatchEntityNetworkMessage(msg);
                }
            }

            base.TickUpdate(frameTime, noPredictions, histogram);

            EntitiesCount.Set(Entities.Count);
        }

        private void UpdateTickHistogram(Histogram? histogram)
        {
            if (ReferenceEquals(_tickUpdateHistogram, histogram))
                return;

            _tickUpdateHistogram = histogram;
            _entityNetHistogram = histogram?.WithLabels("EntityNet");
        }

        public uint GetLastMessageSequence(ICommonSession? session)
        {
            return session != null && _sequencedMessageStates.TryGetValue(session, out var state)
                ? state.LastProcessedSequence
                : 0;
        }

        /// <inheritdoc />
        public void SendSystemNetworkMessage(EntityEventArgs message, bool recordReplay = true)
        {
            var newMsg = new MsgEntity();
            newMsg.Type = EntityMessageType.SystemMessage;
            newMsg.SystemMessage = message;
            newMsg.SourceTick = _gameTiming.CurTick;

            if (recordReplay)
                _replay.RecordServerMessage(message);

            _networkManager.ServerSendToAll(newMsg);
        }

        /// <inheritdoc />
        public void SendSystemNetworkMessage(EntityEventArgs message, INetChannel targetConnection)
        {
            var newMsg = new MsgEntity();
            newMsg.Type = EntityMessageType.SystemMessage;
            newMsg.SystemMessage = message;
            newMsg.SourceTick = _gameTiming.CurTick;

            _networkManager.ServerSendMessage(newMsg, targetConnection);
        }

        private void HandleEntityNetworkMessage(MsgEntity message)
        {
            if (_logLateMsgs)
            {
                var msgT = message.SourceTick;
                var cT = _gameTiming.CurTick;

                if (msgT < cT)
                {
                    _netEntSawmill.Warning(
                        "Got late MsgEntity! Diff: {0}, msgT: {2}, cT: {3}, player: {1}, msg: {4}",
                        (int)msgT.Value - (int)cT.Value,
                        message.MsgChannel.UserName,
                        msgT,
                        cT,
                        message.SystemMessage);
                }
            }

            if (!QueueEntityNetworkMessage(message))
                return;

            TryEnqueueMessage(message);
        }

        private void HandleInputCmds(MsgInputCmds message)
        {
            if (!message.MsgChannel.IsConnected)
                return;

            var player = _playerManager.GetSessionByChannel(message.MsgChannel);
            ref var state = ref CollectionsMarshal.GetValueRefOrAddDefault(
                _sequencedMessageStates,
                player,
                out _);

            // Commands repeat until acknowledged, so most are duplicates due to ping.
            var previous = message.PreviousSequence;
            foreach (var cmd in message.Commands)
            {
                uint sequence;
                GameTick tick;
                EntityEventArgs systemMessage;

                switch (cmd)
                {
                    case FullInputCmdMessage input:
                        sequence = input.InputSequence;
                        tick = input.Tick;
                        systemMessage = input;
                        break;
                    // Only events that opted in may skip the reliable channel.
                    case SequencedPredictiveEvent { Event: { } ev } sequenced
                        when ev.GetType().IsDefined(typeof(RedundantPredictiveEventAttribute), false):
                        sequence = sequenced.Sequence;
                        tick = sequenced.Tick;
                        systemMessage = ev;
                        break;
                    default:
                        return;
                }

                var result = state.QueueInput(previous, sequence, ref tick);

                if (result == InputQueueResult.Stop)
                    return;

                previous = sequence;

                if (result == InputQueueResult.Duplicate)
                    continue;

                var entityMsg = new MsgEntity
                {
                    Type = EntityMessageType.SystemMessage,
                    SystemMessage = systemMessage,
                    SourceTick = tick,
                    Sequence = sequence,
                    MsgChannel = message.MsgChannel,
                };

                if (_logLateMsgs && tick < _gameTiming.CurTick)
                {
                    _netEntSawmill.Warning(
                        "Got late input! Diff: {0}, player: {1}, msg: {2}",
                        (int) tick.Value - (int) _gameTiming.CurTick.Value,
                        message.MsgChannel.UserName,
                        systemMessage);
                }

                // The client got disconnected, don't bother with the rest.
                if (!TryEnqueueMessage(entityMsg))
                    return;
            }
        }

        private bool QueueEntityNetworkMessage(MsgEntity message)
        {
            if (message.Sequence == 0 || !message.MsgChannel.IsConnected)
                return true;

            var player = _playerManager.GetSessionByChannel(message.MsgChannel);
            ref var state = ref CollectionsMarshal.GetValueRefOrAddDefault(
                _sequencedMessageStates,
                player,
                out _);

            // Preserve reliable stream order while still using SourceTick as the eligibility tick.
            return state.Queue(message);
        }

        /// <summary>
        /// Adds a message to the queue, disconnecting the client if it exceeds the queue limits.
        /// </summary>
        /// <returns>False if the message was not queued.</returns>
        private bool TryEnqueueMessage(MsgEntity message)
        {
            var channel = message.MsgChannel;
            if (!channel.IsConnected)
                return false;

            // Messages are held until the server reaches their tick, and the tick comes from the client.
            // Without a limit a far future tick would keep the message in the queue forever.
            if (message.SourceTick.Value > (long) _gameTiming.CurTick.Value + _maxTickLead)
            {
                _netEntSawmill.Warning(
                    $"Got MsgEntity too far in the future! Diff: {message.SourceTick.Value - (long) _gameTiming.CurTick.Value}, max: {_maxTickLead}, msgT: {message.SourceTick}, cT: {_gameTiming.CurTick}, player: {channel.UserName}, endpoint: {channel.RemoteEndPoint}, msg: {message.SystemMessage}");
                channel.Disconnect("Sent entity message too far in the future");
                return false;
            }

            var count = _queuedMsgCounts.GetValueOrDefault(channel);
            if (count >= _maxQueuedPerClient)
            {
                _netEntSawmill.Warning(
                    $"Too many queued MsgEntity! Queued: {count}, max: {_maxQueuedPerClient}, player: {channel.UserName}, endpoint: {channel.RemoteEndPoint}, msg: {message.SystemMessage}");
                channel.Disconnect("Too many queued entity messages");
                return false;
            }

            _queuedMsgCounts[channel] = count + 1;

            // Tag each message with an increasing arrival number, so ties keep the order they came in
            _queue.Add((++_incomingMsgSequence, message));
            return true;
        }

        private void DecrementQueuedCount(INetChannel channel)
        {
            if (!_queuedMsgCounts.TryGetValue(channel, out var count))
                return;

            if (count <= 1)
                _queuedMsgCounts.Remove(channel);
            else
                _queuedMsgCounts[channel] = count - 1;
        }

        private void PurgeQueuedMessages(INetChannel channel)
        {
            if (!_queuedMsgCounts.Remove(channel))
                return;

            // PriorityQueue has no efficient removal, so rebuild it without the messages of this client.
            var keep = new List<(ulong arrival, MsgEntity msg)>(_queue.Count);
            foreach (var entry in _queue)
            {
                if (entry.msg.MsgChannel != channel)
                    keep.Add(entry);
            }

            _queue.Clear();
            foreach (var entry in keep)
            {
                _queue.Add(entry);
            }
        }

        private void DispatchEntityNetworkMessage(MsgEntity message)
        {
            // Don't try to retrieve the session if the client disconnected
            if (!message.MsgChannel.IsConnected)
            {
                return;
            }

            var player = _playerManager.GetSessionByChannel(message.MsgChannel);

            if (message.Sequence != 0)
            {
                ref var state = ref CollectionsMarshal.GetValueRefOrAddDefault(
                    _sequencedMessageStates,
                    player,
                    out _);

                // Stale queued messages must not overwrite newer input state.
                if (!state.MarkProcessed(message.Sequence))
                    return;
            }

#if EXCEPTION_TOLERANCE
            try
#endif
            {
                switch (message.Type)
                {
                    case EntityMessageType.SystemMessage:
                        var msg = message.SystemMessage;
                        var sessionType = typeof(EntitySessionMessage<>).MakeGenericType(msg.GetType());
                        var sessionMsg =
                            Activator.CreateInstance(sessionType, new EntitySessionEventArgs(player), msg)!;
                        ReceivedSystemMessage?.Invoke(this, msg);
                        ReceivedSystemMessage?.Invoke(this, sessionMsg);
                        return;
                }
            }
#if EXCEPTION_TOLERANCE
            catch (Exception e)
            {
                _runtimeLog.LogException(e, $"{nameof(DispatchEntityNetworkMessage)}({message.Type})");
            }
#endif
        }

        private void OnPlayerStatusChanged(object? sender, SessionStatusEventArgs args)
        {
            switch (args.NewStatus)
            {
                case SessionStatus.Connected:
                    _sequencedMessageStates.Add(args.Session, default);
                    break;

                case SessionStatus.Disconnected:
                    _sequencedMessageStates.Remove(args.Session);
                    PurgeQueuedMessages(args.Session.Channel);
                    break;
            }
        }

        /// <summary>
        /// Per-session state for preserving client sequence order through SourceTick scheduling.
        /// </summary>
        internal struct SequencedMessageState
        {
            /// <summary>
            /// Every sequenced message up to and including this one has been dispatched to systems.
            /// Input commands and other messages arrive on separate channels, so later sequences can be
            /// dispatched first, those wait in <see cref="ProcessedAhead"/>.
            /// </summary>
            public uint LastProcessedSequence;

            /// <summary>
            /// Dispatched sequences above <see cref="LastProcessedSequence"/>.
            /// </summary>
            public HashSet<uint>? ProcessedAhead;

            /// <summary>
            /// Highest sequenced message admitted to the scheduling queue from the reliable stream.
            /// </summary>
            public uint LastQueuedSequence;

            /// <summary>
            /// Last effective SourceTick assigned to a queued sequenced message from the reliable stream.
            /// </summary>
            public GameTick LastScheduledTick;

            /// <summary>
            /// Highest input command admitted to the scheduling queue from <see cref="MsgInputCmds"/>.
            /// </summary>
            public uint LastQueuedInputSequence;

            /// <summary>
            /// Last effective SourceTick assigned to a queued input command.
            /// </summary>
            public GameTick LastScheduledInputTick;

            /// <summary>
            /// Decides what to do with the next command of a <see cref="MsgInputCmds"/>.
            /// </summary>
            public InputQueueResult QueueInput(uint previous, uint sequence, ref GameTick tick)
            {
                // Commands are sent oldest first so this is cooked somehow.
                if (sequence <= previous)
                    return InputQueueResult.Stop;

                if (sequence <= LastQueuedInputSequence)
                    return InputQueueResult.Duplicate;

                // We're missing the commands in between, just wait for the later message that probably has them from a repeat.
                if (previous != LastQueuedInputSequence)
                    return InputQueueResult.Stop;

                if (tick < LastScheduledInputTick)
                    tick = LastScheduledInputTick;
                else
                    LastScheduledInputTick = tick;

                LastQueuedInputSequence = sequence;
                return InputQueueResult.Queue;
            }

            /// <summary>
            /// Validates a newly arrived sequenced message before queueing.
            /// </summary>
            public bool Queue(MsgEntity message)
            {
                if (message.Sequence == 0)
                    return true;

                if (message.Sequence <= LastProcessedSequence
                    || message.Sequence <= LastQueuedSequence
                    || ProcessedAhead?.Contains(message.Sequence) == true)
                {
                    return false;
                }

                if (message.SourceTick < LastScheduledTick)
                {
                    // Do not let a later sequence execute before an earlier message.
                    message.SourceTick = LastScheduledTick;
                }
                else
                {
                    LastScheduledTick = message.SourceTick;
                }

                LastQueuedSequence = message.Sequence;
                return true;
            }

            /// <summary>
            /// Marks a queued sequenced message as dispatched, rejecting stale duplicates.
            /// </summary>
            public bool MarkProcessed(uint sequence)
            {
                if (sequence <= LastProcessedSequence)
                    return false;

                if (sequence != LastProcessedSequence + 1)
                {
                    ProcessedAhead ??= new HashSet<uint>();
                    if (!ProcessedAhead.Add(sequence))
                        return false;

                    // Something before these never arrived; stop waiting for it rather than leave every later
                    // sequence unacknowledged.
                    if (ProcessedAhead.Count > 256)
                    {
                        foreach (var ahead in ProcessedAhead)
                        {
                            LastProcessedSequence = Math.Max(LastProcessedSequence, ahead);
                        }

                        ProcessedAhead.Clear();
                    }

                    return true;
                }

                LastProcessedSequence = sequence;
                while (ProcessedAhead != null && ProcessedAhead.Remove(LastProcessedSequence + 1))
                {
                    LastProcessedSequence++;
                }

                return true;
            }
        }

        internal enum InputQueueResult : byte
        {
            /// <summary>
            /// New command, queue it.
            /// </summary>
            Queue,

            /// <summary>
            /// Already queued from an earlier message, skip it.
            /// </summary>
            Duplicate,

            /// <summary>
            /// Can't take this command or any after it in the message.
            /// </summary>
            Stop,
        }

        internal sealed class MessageSequenceComparer : IComparer<(ulong arrival, MsgEntity msg)>
        {
            public int Compare((ulong arrival, MsgEntity msg) x, (ulong arrival, MsgEntity msg) y)
            {
                // Earliest first: by tick, then by sequence, then by arrival.
                var cmp = y.msg.SourceTick.CompareTo(x.msg.SourceTick);
                if (cmp == 0)
                    cmp = y.msg.Sequence.CompareTo(x.msg.Sequence);
                if (cmp == 0)
                    cmp = y.arrival.CompareTo(x.arrival);

                return cmp;
            }
        }

        #endregion
    }
}
