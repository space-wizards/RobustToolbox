using System.Numerics;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Collision.Shapes;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Dynamics;
using Robust.Shared.Physics.Systems;
using Robust.UnitTesting.Server;

namespace Robust.UnitTesting.Shared.Physics;

[TestFixture, TestOf(typeof(SharedPhysicsSystem))]
internal sealed class Inertia_Test
{
    /// <summary>
    /// Fixtures far from the body origin, like grid chunks, used to lose the inertia to float cancellation.
    /// </summary>
    [Test]
    public void TestFarFixtureInertia([Values(0f, 1000f, 4000f)] float distance)
    {
        var sim = RobustServerSimulation.NewSimulation().InitializeInstance();
        var entMan = sim.Resolve<IEntityManager>();
        var physics = entMan.System<SharedPhysicsSystem>();
        var fixtures = entMan.System<FixtureSystem>();
        var (mapUid, _) = sim.CreateMap();

        var uid = entMan.SpawnAttachedTo(null, new EntityCoordinates(mapUid, Vector2.Zero));
        var body = entMan.AddComponent<PhysicsComponent>(uid);
        physics.SetBodyType(uid, BodyType.Dynamic, body: body);
        physics.SetFixedRotation(uid, false, body: body);

        // Two unit boxes 2m apart.
        var center = new Vector2(distance, distance);
        var left = new PolygonShape();
        left.SetAsBox(0.5f, 0.5f, center - Vector2.UnitX, 0f);
        var right = new PolygonShape();
        right.SetAsBox(0.5f, 0.5f, center + Vector2.UnitX, 0f);

        fixtures.CreateFixture(uid, "left", new Fixture(left, 1, 1, true, 1f), body: body);
        fixtures.CreateFixture(uid, "right", new Fixture(right, 1, 1, true, 1f), body: body);

        // Each box is 1/6 about its center plus 1 * 1^2 from the offset.
        var expected = 2f * (1f / 6f + 1f);

        Assert.That(body.LocalCenter.X, Is.EqualTo(center.X).Within(1e-3f));
        // About the center of mass.
        Assert.That(1f / body.InvI, Is.EqualTo(expected).Within(1e-3f));
    }
}
