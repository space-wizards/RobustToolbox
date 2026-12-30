using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using NUnit.Framework;
using Robust.Server.GameObjects;
using Robust.Server.GameStates;
using Robust.Shared;
using Robust.Shared.Configuration;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Player;

namespace Robust.UnitTesting.Server.GameStates;

/// <summary>
/// Checks that contained entities stay in their containers on the client when they leave PVS.
/// </summary>
public sealed class PvsDetachKeepContainerTest : RobustIntegrationTest
{
    private const string ContainerId = "dummy";

    /// <summary>
    /// A visibility layer the client's session doesn't have.
    /// </summary>
    private const ushort HiddenLayer = 1 << 1;

    private sealed class Setup
    {
        public required ConnectedIntegrationPair Pair;
        public EntityUid Map;
        public EntityUid Player;
        public EntityUid Owner;
        public EntityUid Item;
        public EntityUid Nested;
        public NetEntity NetOwner;
        public NetEntity NetItem;
        public NetEntity NetNested;
    }

    private async Task<Setup> SetUp()
    {
        var pair = await StartConnectedPair();
        var (client, server) = pair;
        var sEntMan = server.ResolveDependency<IEntityManager>();
        var sPlayerMan = server.ResolveDependency<ISharedPlayerManager>();

        server.Post(() => server.ResolveDependency<IConfigurationManager>().SetCVar(CVars.NetPVS, true));
        await RunTicksSync(server, client, 10);

        var setup = new Setup { Pair = pair };
        await server.WaitPost(() =>
        {
            setup.Map = server.System<SharedMapSystem>().CreateMap();
            var coords = new EntityCoordinates(setup.Map, default);

            setup.Player = sEntMan.SpawnAttachedTo(null, coords);
            var session = sPlayerMan.Sessions.First();
            server.PlayerMan.SetAttachedEntity(session, setup.Player);
            sPlayerMan.JoinGame(session);

            setup.Owner = sEntMan.SpawnAttachedTo(null, coords);
            setup.Item = sEntMan.SpawnAttachedTo(null, coords);
            setup.Nested = sEntMan.SpawnAttachedTo(null, coords);
            var sContainers = sEntMan.System<SharedContainerSystem>();
            Assert.That(sContainers.Insert(setup.Item, sContainers.EnsureContainer<Container>(setup.Owner, ContainerId)));
            Assert.That(sContainers.Insert(setup.Nested, sContainers.EnsureContainer<Container>(setup.Item, ContainerId)));
        });

        await RunTicksSync(server, client, 10);
        setup.NetOwner = sEntMan.GetNetEntity(setup.Owner);
        setup.NetItem = sEntMan.GetNetEntity(setup.Item);
        setup.NetNested = sEntMan.GetNetEntity(setup.Nested);
        return setup;
    }

    private static void AssertContained(IEntityManager cEntMan, Setup setup, bool detached)
    {
        var containers = cEntMan.System<SharedContainerSystem>();
        var owner = cEntMan.GetEntity(setup.NetOwner);
        var item = cEntMan.GetEntity(setup.NetItem);
        var nested = cEntMan.GetEntity(setup.NetNested);

        Assert.That(containers.GetContainer(owner, ContainerId).Contains(item));
        Assert.That(containers.GetContainer(item, ContainerId).Contains(nested));

        foreach (var uid in new[] { item, nested })
        {
            Assert.That(cEntMan.GetComponent<MetaDataComponent>(uid).Flags & MetaDataFlags.Detached,
                Is.EqualTo(detached ? MetaDataFlags.Detached : MetaDataFlags.None),
                cEntMan.ToPrettyString(uid).ToString());
        }
    }

    private static void AssertContentsPaused(IEntityManager cEntMan, Setup setup, bool paused)
    {
        foreach (var net in new[] { setup.NetItem, setup.NetNested })
        {
            var uid = cEntMan.GetEntity(net);
            Assert.That(cEntMan.GetComponent<MetaDataComponent>(uid).EntityPaused,
                Is.EqualTo(paused),
                cEntMan.ToPrettyString(uid).ToString());
        }
    }

    [Test]
    public async Task ContentsLeaveWhileOwnerVisible()
    {
        var setup = await SetUp();
        await using var pair = setup.Pair;
        var (client, server) = pair;
        var sEntMan = server.ResolveDependency<IEntityManager>();
        var cEntMan = client.ResolveDependency<IEntityManager>();

        await server.WaitPost(() => sEntMan.System<VisibilitySystem>().AddLayer(setup.Item, HiddenLayer));
        await RunTicksSync(server, client, 10);
        await client.WaitPost(() =>
        {
            AssertContained(cEntMan, setup, detached: true);
            var owner = cEntMan.GetEntity(setup.NetOwner);
            Assert.That(cEntMan.GetComponent<MetaDataComponent>(owner).Flags & MetaDataFlags.Detached,
                Is.EqualTo(MetaDataFlags.None));
        });

        await server.WaitPost(() => sEntMan.System<VisibilitySystem>().RemoveLayer(setup.Item, HiddenLayer));
        await RunTicksSync(server, client, 10);
        await client.WaitPost(() => AssertContained(cEntMan, setup, detached: false));
    }

    [Test]
    public async Task ContentsLeaveWithOwner()
    {
        var setup = await SetUp();
        await using var pair = setup.Pair;
        var (client, server) = pair;
        var sEntMan = server.ResolveDependency<IEntityManager>();
        var cEntMan = client.ResolveDependency<IEntityManager>();
        var xforms = sEntMan.System<SharedTransformSystem>();

        await server.WaitPost(() => xforms.SetCoordinates(setup.Player, new EntityCoordinates(setup.Map, new Vector2(100, 0))));
        await RunTicksSync(server, client, 10);
        await client.WaitPost(() =>
        {
            AssertContained(cEntMan, setup, detached: true);
            var owner = cEntMan.GetEntity(setup.NetOwner);
            Assert.That(cEntMan.GetComponent<TransformComponent>(owner).MapID, Is.EqualTo(MapId.Nullspace));
        });

        await server.WaitPost(() => xforms.SetCoordinates(setup.Player, new EntityCoordinates(setup.Map, default)));
        await RunTicksSync(server, client, 10);
        await client.WaitPost(() => AssertContained(cEntMan, setup, detached: false));
    }

    /// <summary>
    /// Contents that are out of PVS stay paused if the client predicts their container moving to another map.
    /// </summary>
    [Test]
    public async Task DetachedContentsStayPausedAcrossMaps()
    {
        var setup = await SetUp();
        await using var pair = setup.Pair;
        var (client, server) = pair;
        var sEntMan = server.ResolveDependency<IEntityManager>();
        var cEntMan = client.ResolveDependency<IEntityManager>();

        NetEntity otherMap = default;
        await server.WaitPost(() =>
        {
            var map = server.System<SharedMapSystem>().CreateMap();
            otherMap = sEntMan.GetNetEntity(map);
            sEntMan.System<PvsOverrideSystem>().AddGlobalOverride(map);
            sEntMan.System<VisibilitySystem>().AddLayer(setup.Item, HiddenLayer);
        });
        await RunTicksSync(server, client, 10);

        await client.WaitPost(() =>
        {
            AssertContained(cEntMan, setup, detached: true);
            AssertContentsPaused(cEntMan, setup, true);

            var owner = cEntMan.GetEntity(setup.NetOwner);
            var map = cEntMan.GetEntity(otherMap);
            cEntMan.System<SharedTransformSystem>().SetCoordinates(owner, new EntityCoordinates(map, default));
            Assert.That(cEntMan.GetComponent<TransformComponent>(cEntMan.GetEntity(setup.NetItem)).MapUid, Is.EqualTo(map));
            AssertContentsPaused(cEntMan, setup, true);
        });

        await server.WaitPost(() => sEntMan.System<VisibilitySystem>().RemoveLayer(setup.Item, HiddenLayer));
        await RunTicksSync(server, client, 10);
        await client.WaitPost(() =>
        {
            AssertContained(cEntMan, setup, detached: false);
            AssertContentsPaused(cEntMan, setup, false);
        });
    }

    /// <summary>
    /// Contents that are out of PVS stay paused if the map their container is on gets unpaused.
    /// </summary>
    [Test]
    public async Task DetachedContentsStayPausedWhenMapUnpaused()
    {
        var setup = await SetUp();
        await using var pair = setup.Pair;
        var (client, server) = pair;
        var sEntMan = server.ResolveDependency<IEntityManager>();
        var cEntMan = client.ResolveDependency<IEntityManager>();
        var sMaps = server.System<SharedMapSystem>();

        await server.WaitPost(() => sMaps.SetPaused(setup.Map, true));
        await RunTicksSync(server, client, 10);
        await server.WaitPost(() => sEntMan.System<VisibilitySystem>().AddLayer(setup.Item, HiddenLayer));
        await RunTicksSync(server, client, 10);
        await server.WaitPost(() => sMaps.SetPaused(setup.Map, false));
        await RunTicksSync(server, client, 10);

        await client.WaitPost(() =>
        {
            AssertContained(cEntMan, setup, detached: true);
            AssertContentsPaused(cEntMan, setup, true);
            var owner = cEntMan.GetEntity(setup.NetOwner);
            Assert.That(cEntMan.GetComponent<MetaDataComponent>(owner).EntityPaused, Is.False);
        });

        await server.WaitPost(() => sEntMan.System<VisibilitySystem>().RemoveLayer(setup.Item, HiddenLayer));
        await RunTicksSync(server, client, 10);
        await client.WaitPost(() =>
        {
            AssertContained(cEntMan, setup, detached: false);
            AssertContentsPaused(cEntMan, setup, false);
        });
    }

    /// <summary>
    /// The server takes a contained entity out of its container while the client can't see it. The client doesn't know
    /// where it went, so it should go to null-space like any other entity that left PVS.
    /// </summary>
    [Test]
    public async Task ContainedEntityRemovedWhileOutOfView()
    {
        var setup = await SetUp();
        await using var pair = setup.Pair;
        var (client, server) = pair;
        var sEntMan = server.ResolveDependency<IEntityManager>();
        var cEntMan = client.ResolveDependency<IEntityManager>();

        await server.WaitPost(() => sEntMan.System<VisibilitySystem>().AddLayer(setup.Item, HiddenLayer));
        await RunTicksSync(server, client, 10);

        await server.WaitPost(() =>
        {
            var sContainers = sEntMan.System<SharedContainerSystem>();
            var xforms = sEntMan.System<SharedTransformSystem>();
            Assert.That(sContainers.Remove(setup.Item, sContainers.GetContainer(setup.Owner, ContainerId)));
            xforms.SetCoordinates(setup.Item, new EntityCoordinates(setup.Map, new Vector2(100, 100)));
        });
        await RunTicksSync(server, client, 10);

        await client.WaitPost(() =>
        {
            var containers = cEntMan.System<SharedContainerSystem>();
            var owner = cEntMan.GetEntity(setup.NetOwner);
            var item = cEntMan.GetEntity(setup.NetItem);
            Assert.That(containers.GetContainer(owner, ContainerId).Contains(item), Is.False);
            Assert.That(cEntMan.GetComponent<MetaDataComponent>(item).Flags & MetaDataFlags.Detached,
                Is.EqualTo(MetaDataFlags.Detached));
            Assert.That(cEntMan.GetComponent<TransformComponent>(item).MapID, Is.EqualTo(MapId.Nullspace));

            // Its own contents stay with it.
            Assert.That(containers.GetContainer(item, ContainerId).Contains(cEntMan.GetEntity(setup.NetNested)));
        });
    }

    /// <summary>
    /// The client starts seeing a contained entity again at the same time as it is taken out of its container.
    /// </summary>
    [Test]
    [TestCase(true)]
    [TestCase(false)]
    public async Task ContainedEntityReentersOutsideContainer(bool ownerVisible)
    {
        var setup = await SetUp();
        await using var pair = setup.Pair;
        var (client, server) = pair;
        var sEntMan = server.ResolveDependency<IEntityManager>();
        var cEntMan = client.ResolveDependency<IEntityManager>();
        var sXforms = sEntMan.System<SharedTransformSystem>();
        var sContainers = sEntMan.System<SharedContainerSystem>();

        await server.WaitPost(() =>
        {
            if (ownerVisible)
                sEntMan.System<VisibilitySystem>().AddLayer(setup.Item, HiddenLayer);
            else
                sXforms.SetCoordinates(setup.Owner, new EntityCoordinates(setup.Map, new Vector2(100, 0)));
        });
        await RunTicksSync(server, client, 10);
        await client.WaitPost(() => AssertContained(cEntMan, setup, detached: true));

        await server.WaitPost(() =>
        {
            Assert.That(sContainers.Remove(setup.Item, sContainers.GetContainer(setup.Owner, ContainerId)));
            sXforms.SetCoordinates(setup.Item, new EntityCoordinates(setup.Map, Vector2.One));
            if (ownerVisible)
                sEntMan.System<VisibilitySystem>().RemoveLayer(setup.Item, HiddenLayer);
        });
        await RunTicksSync(server, client, 10);

        await client.WaitPost(() =>
        {
            var containers = cEntMan.System<SharedContainerSystem>();
            var item = cEntMan.GetEntity(setup.NetItem);
            var nested = cEntMan.GetEntity(setup.NetNested);
            var meta = cEntMan.GetComponent<MetaDataComponent>(item);
            Assert.That(containers.GetContainer(cEntMan.GetEntity(setup.NetOwner), ContainerId).Contains(item), Is.False);
            Assert.That(meta.Flags & (MetaDataFlags.Detached | MetaDataFlags.InContainer), Is.EqualTo(MetaDataFlags.None));
            Assert.That(cEntMan.GetComponent<TransformComponent>(item).ParentUid, Is.EqualTo(cEntMan.GetEntity(sEntMan.GetNetEntity(setup.Map))));
            Assert.That(cEntMan.GetComponent<TransformComponent>(item).Broadphase, Is.Not.Null);
            Assert.That(containers.GetContainer(item, ContainerId).Contains(nested));
        });
    }

    /// <summary>
    /// Contents that are normally shown are hidden while they are out of PVS and shown again once they re-enter.
    /// </summary>
    [Test]
    [TestCase(true)]
    [TestCase(false)]
    public async Task ShownContentsHiddenWhileDetached(bool ownerVisible)
    {
        var setup = await SetUp();
        await using var pair = setup.Pair;
        var (client, server) = pair;
        var sEntMan = server.ResolveDependency<IEntityManager>();
        var cEntMan = client.ResolveDependency<IEntityManager>();
        var sXforms = sEntMan.System<SharedTransformSystem>();
        var sLights = sEntMan.System<SharedPointLightSystem>();
        var sContainers = sEntMan.System<SharedContainerSystem>();

        void AssertOccluded(bool occluded)
        {
            cEntMan.System<Robust.Client.GameObjects.ContainerSystem>().FrameUpdate(0f);
            foreach (var net in new[] { setup.NetItem, setup.NetNested })
            {
                var light = cEntMan.GetComponent<Robust.Client.GameObjects.PointLightComponent>(cEntMan.GetEntity(net));
                Assert.That(light.ContainerOccluded, Is.EqualTo(occluded));
            }
        }

        await server.WaitPost(() =>
        {
            foreach (var (owner, uid) in new[] { (setup.Owner, setup.Item), (setup.Item, setup.Nested) })
            {
                sLights.EnsureLight(uid);
                var container = sContainers.GetContainer(owner, ContainerId);
                container.ShowContents = true;
                container.OccludesLight = false;
                Assert.That(sContainers.Remove(uid, container));
            }
        });
        await RunTicksSync(server, client, 10);

        // Re-insert so that the client updates occlusion with the new container settings.
        await server.WaitPost(() =>
        {
            Assert.That(sContainers.Insert(setup.Item, sContainers.GetContainer(setup.Owner, ContainerId)));
            Assert.That(sContainers.Insert(setup.Nested, sContainers.GetContainer(setup.Item, ContainerId)));
        });
        await RunTicksSync(server, client, 10);
        await client.WaitPost(() => AssertOccluded(false));

        foreach (var draw in new[] { true, false })
        {
            await server.WaitPost(() =>
            {
                if (ownerVisible)
                    sEntMan.System<VisibilitySystem>().AddLayer(setup.Item, HiddenLayer);
                else
                    sXforms.SetCoordinates(setup.Owner, new EntityCoordinates(setup.Map, new Vector2(100, 0)));
            });
            await RunTicksSync(server, client, 10);
            await client.WaitPost(() =>
            {
                AssertContained(cEntMan, setup, detached: true);
                // If the owner left too then they're in null-space with it.
                if (draw && ownerVisible)
                    AssertOccluded(true);
            });

            if (!ownerVisible)
            {
                // The owner re-enters without its contents.
                await server.WaitPost(() =>
                {
                    sEntMan.System<VisibilitySystem>().AddLayer(setup.Item, HiddenLayer);
                    sXforms.SetCoordinates(setup.Owner, new EntityCoordinates(setup.Map, default));
                });
                await RunTicksSync(server, client, 10);
                await client.WaitPost(() =>
                {
                    AssertContained(cEntMan, setup, detached: true);
                    if (draw)
                        AssertOccluded(true);
                });
            }

            await server.WaitPost(() => sEntMan.System<VisibilitySystem>().RemoveLayer(setup.Item, HiddenLayer));
            await RunTicksSync(server, client, 10);
            await client.WaitPost(() =>
            {
                AssertContained(cEntMan, setup, detached: false);
                AssertOccluded(false);
            });
        }
    }
}
