using System;

namespace Robust.Shared.GameObjects;

/// <summary>
/// Gives a networked (client-to-server) entity event its own inbound rate limit per client instead of
/// counting it towards the total limits for all events (<see cref="CVars.NetEntityEventRateLimit"/>).
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class NetworkedEventRateLimitAttribute(int limit) : Attribute
{
    /// <summary>
    /// Per-second limit. Zero is unlimited.
    /// </summary>
    public int Limit { get; } = limit;
}
