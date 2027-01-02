using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using NUnit.Framework;
using Robust.Server.GameObjects;
using Robust.Server.GameStates;
using Robust.Shared;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Player;

namespace Robust.UnitTesting.Server.GameStates;

public sealed class PvsEntityOverrideTest : RobustIntegrationTest
{
    private static bool IsInClientPvs(IEntityManager cEntMan, NetEntity netEnt)
    {
        return cEntMan.TryGetEntityData(netEnt, out _, out var meta)
               && (meta.Flags & MetaDataFlags.Detached) == MetaDataFlags.None;
    }

    [Test]
    public async Task TestEntityOverrideEnterLeaveAndRemove()
    {
        await using var pair = await StartConnectedPair();
        var (client, server) = pair;

        var sEntMan = server.ResolveDependency<IEntityManager>();
        var confMan = server.ResolveDependency<IConfigurationManager>();
        var sPlayerMan = server.ResolveDependency<ISharedPlayerManager>();
        var xforms = sEntMan.System<SharedTransformSystem>();
        var pvsOverride = sEntMan.System<PvsOverrideSystem>();
        var cEntMan = client.ResolveDependency<IEntityManager>();

        server.Post(() => confMan.SetCVar(CVars.NetPVS, true));
        await RunTicksSync(server, client, 10);

        EntityUid map = default;
        EntityUid player = default;
        EntityUid dependent = default;
        EntityUid target = default;
        EntityUid targetChild = default;
        NetEntity netDependent = default;
        NetEntity netTarget = default;
        NetEntity netTargetChild = default;

        var nearCoords = new EntityCoordinates();
        var farTargetCoords = new EntityCoordinates();
        var farPlayerCoords = new EntityCoordinates();

        await server.WaitPost(() =>
        {
            map = server.System<SharedMapSystem>().CreateMap();
            nearCoords = new EntityCoordinates(map, Vector2.Zero);
            farTargetCoords = new EntityCoordinates(map, new Vector2(500, 0));
            farPlayerCoords = new EntityCoordinates(map, new Vector2(-500, 0));

            player = sEntMan.SpawnAttachedTo(null, nearCoords);
            dependent = sEntMan.SpawnAttachedTo(null, nearCoords);
            target = sEntMan.SpawnAttachedTo(null, farTargetCoords);
            targetChild = sEntMan.SpawnAttachedTo(null, new EntityCoordinates(target, Vector2.Zero));

            netDependent = sEntMan.GetNetEntity(dependent);
            netTarget = sEntMan.GetNetEntity(target);
            netTargetChild = sEntMan.GetNetEntity(targetChild);

            var session = sPlayerMan.Sessions.First();
            server.PlayerMan.SetAttachedEntity(session, player);
            sPlayerMan.JoinGame(session);
        });

        await RunTicksSync(server, client, 10);

        await client.WaitPost(() =>
        {
            Assert.That(IsInClientPvs(cEntMan, netDependent), Is.True);
            Assert.That(IsInClientPvs(cEntMan, netTarget), Is.False);
            Assert.That(IsInClientPvs(cEntMan, netTargetChild), Is.False);
        });

        await server.WaitPost(() => pvsOverride.AddEntityOverride(target, dependent));
        await RunTicksSync(server, client, 10);

        await client.WaitPost(() =>
        {
            Assert.That(IsInClientPvs(cEntMan, netTarget), Is.True);
            Assert.That(IsInClientPvs(cEntMan, netTargetChild), Is.True);
        });

        await server.WaitPost(() => xforms.SetCoordinates(player, farPlayerCoords));
        await RunTicksSync(server, client, 10);

        await client.WaitPost(() =>
        {
            Assert.That(IsInClientPvs(cEntMan, netDependent), Is.False);
            Assert.That(IsInClientPvs(cEntMan, netTarget), Is.False);
            Assert.That(IsInClientPvs(cEntMan, netTargetChild), Is.False);
        });

        await server.WaitPost(() => xforms.SetCoordinates(player, nearCoords));
        await RunTicksSync(server, client, 10);

        await client.WaitPost(() =>
        {
            Assert.That(IsInClientPvs(cEntMan, netTarget), Is.True);
            Assert.That(IsInClientPvs(cEntMan, netTargetChild), Is.True);
        });

        await server.WaitPost(() => pvsOverride.RemoveEntityOverride(target, dependent));
        await RunTicksSync(server, client, 10);

        await client.WaitPost(() =>
        {
            Assert.That(IsInClientPvs(cEntMan, netDependent), Is.True);
            Assert.That(IsInClientPvs(cEntMan, netTarget), Is.False);
            Assert.That(IsInClientPvs(cEntMan, netTargetChild), Is.False);
        });
    }

    [Test]
    public async Task TestEntityOverrideChainingCyclesAndDeletion()
    {
        await using var pair = await StartConnectedPair();
        var (client, server) = pair;

        var sEntMan = server.ResolveDependency<IEntityManager>();
        var confMan = server.ResolveDependency<IConfigurationManager>();
        var sPlayerMan = server.ResolveDependency<ISharedPlayerManager>();
        var pvsOverride = sEntMan.System<PvsOverrideSystem>();
        var cEntMan = client.ResolveDependency<IEntityManager>();

        server.Post(() => confMan.SetCVar(CVars.NetPVS, true));
        await RunTicksSync(server, client, 10);

        EntityUid entA = default;
        EntityUid entB = default;
        EntityUid entC = default;
        NetEntity netB = default;
        NetEntity netC = default;

        await server.WaitPost(() =>
        {
            var map = server.System<SharedMapSystem>().CreateMap();
            var player = sEntMan.SpawnAttachedTo(null, new EntityCoordinates(map, Vector2.Zero));
            entA = sEntMan.SpawnAttachedTo(null, new EntityCoordinates(map, Vector2.Zero));
            entB = sEntMan.SpawnAttachedTo(null, new EntityCoordinates(map, new Vector2(500, 0)));
            entC = sEntMan.SpawnAttachedTo(null, new EntityCoordinates(map, new Vector2(1000, 0)));

            netB = sEntMan.GetNetEntity(entB);
            netC = sEntMan.GetNetEntity(entC);

            // Chain A -> B -> C with a cycle B <-> C and C -> A
            pvsOverride.AddEntityOverride(entC, entB);
            pvsOverride.AddEntityOverride(entB, entA);
            pvsOverride.AddEntityOverride(entB, entC);
            pvsOverride.AddEntityOverride(entA, entC);

            var session = sPlayerMan.Sessions.First();
            server.PlayerMan.SetAttachedEntity(session, player);
            sPlayerMan.JoinGame(session);
        });

        await RunTicksSync(server, client, 10);

        await client.WaitPost(() =>
        {
            Assert.That(IsInClientPvs(cEntMan, netB), Is.True);
            Assert.That(IsInClientPvs(cEntMan, netC), Is.True);
        });

        // Removing the link from A should allow the disconnected B <-> C cycle to leave PVS
        await server.WaitPost(() => pvsOverride.RemoveEntityOverride(entB, entA));
        await RunTicksSync(server, client, 10);

        await client.WaitPost(() =>
        {
            Assert.That(IsInClientPvs(cEntMan, netB), Is.False);
            Assert.That(IsInClientPvs(cEntMan, netC), Is.False);
        });

        // Re-link and delete dependent, then re-link and delete target; verify clean ticks
        await server.WaitPost(() => pvsOverride.AddEntityOverride(entB, entA));
        await RunTicksSync(server, client, 10);
        await client.WaitPost(() => Assert.That(IsInClientPvs(cEntMan, netB), Is.True));

        await server.WaitPost(() => sEntMan.DeleteEntity(entA));
        await RunTicksSync(server, client, 10);
        await client.WaitPost(() => Assert.That(IsInClientPvs(cEntMan, netB), Is.False));

        await server.WaitPost(() =>
        {
            var entD = sEntMan.SpawnAttachedTo(null, sEntMan.GetComponent<TransformComponent>(entB).Coordinates);
            pvsOverride.AddEntityOverride(entC, entD);
            sEntMan.DeleteEntity(entC);
        });
        await RunTicksSync(server, client, 10);
    }

    [Test]
    public async Task TestEntityOverrideRespectsVisibilityMask()
    {
        await using var pair = await StartConnectedPair();
        var (client, server) = pair;

        var sEntMan = server.ResolveDependency<IEntityManager>();
        var confMan = server.ResolveDependency<IConfigurationManager>();
        var sPlayerMan = server.ResolveDependency<ISharedPlayerManager>();
        var pvsOverride = sEntMan.System<PvsOverrideSystem>();
        var visibility = sEntMan.System<VisibilitySystem>();
        var cEntMan = client.ResolveDependency<IEntityManager>();

        server.Post(() => confMan.SetCVar(CVars.NetPVS, true));
        await RunTicksSync(server, client, 10);

        EntityUid target = default;
        NetEntity netTarget = default;

        await server.WaitPost(() =>
        {
            var map = server.System<SharedMapSystem>().CreateMap();
            var player = sEntMan.SpawnAttachedTo(null, new EntityCoordinates(map, Vector2.Zero));
            var dependent = sEntMan.SpawnAttachedTo(null, new EntityCoordinates(map, Vector2.Zero));
            target = sEntMan.SpawnAttachedTo(null, new EntityCoordinates(map, new Vector2(500, 0)));
            netTarget = sEntMan.GetNetEntity(target);

            var vis = sEntMan.EnsureComponent<VisibilityComponent>(target);
            visibility.SetLayer((target, vis), 1 << 4);

            pvsOverride.AddEntityOverride(target, dependent);

            var session = sPlayerMan.Sessions.First();
            server.PlayerMan.SetAttachedEntity(session, player);
            sPlayerMan.JoinGame(session);
        });

        await RunTicksSync(server, client, 10);

        await client.WaitPost(() => Assert.That(IsInClientPvs(cEntMan, netTarget), Is.False));
    }
}
