using System.Numerics;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Collision.Shapes;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Dynamics;
using Robust.Shared.Physics.Systems;
using Robust.UnitTesting.Server;

namespace Robust.Shared.IntegrationTests.Physics;

/// <summary>
/// Proxies only get re-queried once a shape leaves its enlarged AABB.
/// If they move inside this range they shouldn't be re-querying.
/// </summary>
[TestFixture, TestOf(typeof(SharedBroadphaseSystem))]
internal sealed class EnlargedAabb_Test
{
    private ISimulation _sim = default!;
    private IEntityManager _entMan = default!;
    private SharedPhysicsSystem _physics = default!;
    private FixtureSystem _fixtures = default!;
    private SharedTransformSystem _xforms = default!;
    private EntityUid _mapUid;

    [SetUp]
    public void Setup()
    {
        _sim = RobustServerSimulation.NewSimulation().InitializeInstance();
        _entMan = _sim.Resolve<IEntityManager>();
        _physics = _entMan.System<SharedPhysicsSystem>();
        _fixtures = _entMan.System<FixtureSystem>();
        _xforms = _entMan.System<SharedTransformSystem>();
        (_mapUid, _) = _sim.CreateMap();
    }

    private (EntityUid Uid, PhysicsComponent Body, Fixture Fixture) Spawn(Vector2 pos, BodyType type, bool hard, float half)
    {
        var uid = _entMan.SpawnAttachedTo(null, new EntityCoordinates(_mapUid, pos));
        var body = _entMan.AddComponent<PhysicsComponent>(uid);
        _physics.SetBodyType(uid, type, body: body);
        _physics.SetLinearDamping(uid, body, 0f);
        var box = new PolygonShape(0f);
        box.SetAsBox(half, half);
        var fixture = new Fixture(box, 1, 1, hard);
        _fixtures.CreateFixture(uid, "fix1", fixture, body: body);
        _physics.SetCanCollide(uid, true, body: body);

        if (type != BodyType.Static)
        {
            _physics.SetSleepingAllowed(uid, body, false);
            _physics.WakeBody(uid, body: body);
        }

        return (uid, body, fixture);
    }

    [Test]
    public void TestSmallMovesStayOut()
    {
        var box = Spawn(Vector2.Zero, BodyType.Dynamic, true, 0.5f);
        _physics.Update(1f / 60f);

        var proxy = box.Fixture.Proxies[0];
        var margin = SharedBroadphaseSystem.GetAabbMargin(box.Fixture.Shape, 0, false);
        Assert.That(margin, UnitTesting.Is.EqualTo(0.05f).Within(0.0001f));

        // Under the margin so no re-query.
        _xforms.SetWorldPosition(box.Uid, new Vector2(0.03f, 0f));
        Assert.That(_physics.MoveBuffer, Does.Not.Contain(proxy));

        // Past it.
        _xforms.SetWorldPosition(box.Uid, new Vector2(0.1f, 0f));
        Assert.That(_physics.MoveBuffer, Does.Contain(proxy));
    }

    /// <summary>
    /// Slow enough to reach a sensor without leaving its enlarged AABB.
    /// </summary>
    [Test]
    public void TestSlowSensorEntry()
    {
        var sensor = Spawn(Vector2.Zero, BodyType.Static, false, 0.5f);
        var box = Spawn(new Vector2(1.03f, 0f), BodyType.Dynamic, true, 0.5f);
        _physics.Update(1f / 60f);
        Assert.That(box.Body.Contacts.All(c => !c.IsTouching));

        _physics.SetLinearVelocity(box.Uid, new Vector2(-0.3f, 0f), body: box.Body);

        for (var i = 0; i < 30 && !box.Body.Contacts.Any(c => c.IsTouching); i++)
        {
            _physics.Update(1f / 60f);
        }

        Assert.That(box.Body.Contacts.Single().IsTouching);
        Assert.That(box.Body.Contacts.Single().Hard, Is.False);
    }
}
