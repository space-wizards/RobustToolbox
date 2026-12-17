using System;
using System.Collections.Generic;
using NUnit.Framework;
using Robust.Shared;
using Robust.Shared.GameObjects;
using Robust.Shared.Player;
using Robust.Shared.Serialization;

namespace Robust.UnitTesting.Shared.GameState;

/// <summary>
/// Checks that predictive events marked with <see cref="RedundantPredictiveEventAttribute"/> actually WORK.
/// </summary>
internal sealed partial class RedundantPredictiveEventTest : RobustIntegrationTest
{
    [Test]
    [TestCase(true)]
    [TestCase(false)]
    public async Task EventsArriveOnceInOrder(bool redundant)
    {
        var clientOptions = new ClientIntegrationOptions();
        clientOptions.CVarOverrides[CVars.NetInputRedundant.Name] = redundant.ToString();

        await using var pair = await StartConnectedPair(clientOptions: clientOptions);
        var (server, client) = (pair.Server, pair.Client);
        await RunTicksSync(server, client, 10);

        ICommonSession? session = null;
        await server.WaitPost(() => session = server.PlayerMan.Sessions[0]);

        for (var i = 1; i <= 5; i++)
        {
            var value = i;
            await client.WaitPost(() => client.EntMan.RaisePredictiveEvent(new RedundantTestMessage { Value = value }));
            await RunTicksSync(server, client, 1);
        }

        await RunTicksSync(server, client, 20);

        var serverSys = server.System<RedundantEventTestSystem>();
        Assert.That(serverSys.Received, Is.EqualTo(new[] { 1, 2, 3, 4, 5 }));
        Assert.That(serverSys.Senders, Has.All.EqualTo(session));
    }

    [Serializable, NetSerializable, RedundantPredictiveEvent]
    public sealed class RedundantTestMessage : EntityEventArgs
    {
        public int Value;
    }

    public sealed class RedundantEventTestSystem : EntitySystem
    {
        public readonly List<int> Received = new();
        public readonly List<ICommonSession> Senders = new();

        public override void Initialize()
        {
            SubscribeAllEvent<RedundantTestMessage>(OnMessage);
        }

        private void OnMessage(RedundantTestMessage msg, EntitySessionEventArgs args)
        {
            Received.Add(msg.Value);
            Senders.Add(args.SenderSession);
        }
    }
}
