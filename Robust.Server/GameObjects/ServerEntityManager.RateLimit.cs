using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using Prometheus;
using Robust.Shared;
using Robust.Shared.GameObjects;
using Robust.Shared.Player;

namespace Robust.Server.GameObjects;

public sealed partial class ServerEntityManager
{
    private static readonly Counter EntityEventRateLimitedMetric = Metrics.CreateCounter(
        "robust_net_entity_event_ratelimited",
        "Client exceeded entity-event rate limit.");

    private readonly EntityEventRateLimiter _eventRateLimiter = new();

    private int _eventRateLimitKick;

    /// <inheritdoc />
    public event Action<ICommonSession, Type>? RateLimitDisconnected;

    private void InitializeEventRateLimit()
    {
        _configurationManager.OnValueChanged(CVars.NetEntityEventRateLimit, v => _eventRateLimiter.Limit = v, true);
        _configurationManager.OnValueChanged(CVars.NetEntityEventRateLimitSustained, v => _eventRateLimiter.SustainedLimit = v, true);
        _configurationManager.OnValueChanged(CVars.NetEntityEventRateLimitPeriod,
            v => _eventRateLimiter.Period = TimeSpan.FromSeconds(Math.Max(v, 1f)), true);
        _configurationManager.OnValueChanged(CVars.NetEntityEventRateLimitKick, v => _eventRateLimitKick = v, true);
    }

    /// <summary>
    /// Counts a networked event towards the client's rate limit and returns false if it should be dropped.
    /// </summary>
    private bool AllowNetworkedEvent(ICommonSession session, Type eventType)
    {
        if (_eventRateLimiter.Check(session, eventType, _gameTiming.RealTime, out var exceededCount))
            return true;

        // Only report the first drop in each window.
        if (exceededCount == 0)
            return false;

        EntityEventRateLimitedMetric.Inc();
        _netEntSawmill.Warning($"Client {session} exceeded the networked event rate limit with {eventType.Name}.");

        // Several windows in a row looks like a flood and not a one-off spike.
        if (_eventRateLimitKick > 0 && exceededCount >= _eventRateLimitKick)
        {
            _netEntSawmill.Warning($"Disconnecting client {session} for sustained networked event flooding.");
            _networkManager.DisconnectChannel(session.Channel, "Networked event rate limit exceeded.");
            RateLimitDisconnected?.Invoke(session, eventType);
        }

        return false;
    }

    /// <summary>
    /// Counts the networked events each client sends. Event types share the same limits unless they use
    /// <see cref="NetworkedEventRateLimitAttribute"/>.
    /// </summary>
    internal sealed class EntityEventRateLimiter
    {
        private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);

        // Per second.
        public int Limit;
        // Per period.
        public int SustainedLimit;
        public TimeSpan Period = TimeSpan.FromSeconds(1);

        // Null uses the shared limits.
        private readonly Dictionary<Type, int?> _typeLimits = new();
        private readonly Dictionary<ICommonSession, ClientWindow> _clients = new();

        private sealed class ClientWindow
        {
            public TimeSpan End;
            public int Count;

            public TimeSpan SecondEnd;
            public int SecondCount;
            public readonly Dictionary<Type, int> SecondTypeCounts = new();

            public bool Exceeded;

            /// <summary>
            /// How many windows in a row have exceeded a limit.
            /// </summary>
            public int ExceededCount;
        }

        public bool Check(ICommonSession session, Type type, TimeSpan now, out int exceededCount)
        {
            exceededCount = 0;

            if (!_typeLimits.TryGetValue(type, out var typeLimit))
            {
                typeLimit = type.GetCustomAttribute<NetworkedEventRateLimitAttribute>(false)?.Limit;
                _typeLimits.Add(type, typeLimit);
            }

            if (typeLimit <= 0)
                return true;

            if (!_clients.TryGetValue(session, out var window))
                _clients.Add(session, window = new ClientWindow());

            if (now >= window.End)
                StartWindow(window, now);

            if (now >= window.SecondEnd)
            {
                window.SecondEnd = now + Second;
                window.SecondCount = 0;
                window.SecondTypeCounts.Clear();
            }

            if (typeLimit != null)
            {
                ref var typeCount = ref CollectionsMarshal.GetValueRefOrAddDefault(window.SecondTypeCounts, type, out _);
                if (TryCount(ref typeCount, typeLimit.Value))
                    return true;
            }
            else if (TryCount(ref window.SecondCount, Limit) && TryCount(ref window.Count, SustainedLimit))
            {
                return true;
            }

            if (!window.Exceeded)
            {
                window.Exceeded = true;
                exceededCount = ++window.ExceededCount;
            }

            return false;
        }

        private static bool TryCount(ref int count, int limit)
        {
            if (limit <= 0)
                return true;

            if (count >= limit)
                return false;

            count++;
            return true;
        }

        public void Remove(ICommonSession session)
        {
            _clients.Remove(session);
        }

        private void StartWindow(ClientWindow window, TimeSpan now)
        {
            // Windows start on the first event, so a long enough gap is the same as a clean window.
            if (!window.Exceeded || now >= window.End + Period)
                window.ExceededCount = 0;

            window.End = now + Period;
            window.Count = 0;
            window.Exceeded = false;
        }
    }
}
