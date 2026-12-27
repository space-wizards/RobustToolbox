using System;
using Robust.Shared;
using Robust.Shared.GameObjects;
using Robust.Shared.Player;

namespace Robust.Server.GameObjects
{
    [NotContentImplementable]
    public interface IServerEntityNetworkManager : IEntityNetworkManager
    {
        /// <seealso cref="CVars.NetEntityEventRateLimitKick"/>
        event Action<ICommonSession, Type>? RateLimitDisconnected;

        uint GetLastMessageSequence(ICommonSession session);
    }
}
