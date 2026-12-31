// Partially ported from Box2D v3 (test/test_shape.c ShapeMassTest).
// SPDX-FileCopyrightText: 2023 Erin Catto
// SPDX-License-Identifier: MIT

using System;
using System.Numerics;
using NUnit.Framework;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Collision.Shapes;
using Robust.Shared.Physics.Dynamics;
using Robust.Shared.Physics.Shapes;
using Robust.Shared.Physics.Systems;

namespace Robust.Shared.Tests.Physics;

[TestFixture, TestOf(typeof(MassData))]
internal sealed class MassData_Test
{
    private const float FltEpsilon = 1.1920929e-7f;

    [Test]
    public void TestCircleMass()
    {
        var md = FixtureSystem.GetMassData(new PhysShapeCircle(1f, new Vector2(1f, 0f)), 1f);
        Assert.That(md.Mass, Is.EqualTo(MathF.PI).Within(FltEpsilon));
        Assert.That(md.Center, Is.EqualTo(new Vector2(1f, 0f)));

        // About the centroid, not the origin.
        Assert.That(md.I, Is.EqualTo(0.5f * MathF.PI).Within(FltEpsilon));
    }

    [Test]
    public void TestBoxMass()
    {
        var md = FixtureSystem.GetMassData(new Polygon(new Box2(-1f, -1f, 1f, 1f)), 1f);
        Assert.That(md.Mass, Is.EqualTo(4f).Within(FltEpsilon));
        Assert.That(md.Center.X, Is.EqualTo(0f).Within(FltEpsilon));
        Assert.That(md.Center.Y, Is.EqualTo(0f).Within(FltEpsilon));
        Assert.That(md.I, Is.EqualTo(8f / 3f).Within(2f * FltEpsilon));
    }

    /// <summary>
    /// Offsetting a box only moves its center.
    /// </summary>
    [Test]
    public void TestOffsetBoxMass([Values(0.4f, 1000f)] float distance)
    {
        var offset = new Vector2(distance, -distance * 1.75f);
        var m1 = FixtureSystem.GetMassData(new Polygon(Box2.CenteredAround(Vector2.Zero, new Vector2(0.5f, 1f))), 1f);
        var m2 = FixtureSystem.GetMassData(new Polygon(Box2.CenteredAround(offset, new Vector2(0.5f, 1f))), 1f);

        Assert.That(m2.Mass, Is.EqualTo(m1.Mass).Within(FltEpsilon));
        Assert.That(m2.I, Is.EqualTo(m1.I).Within(1e-4f * m1.I));
        Assert.That(m2.Center.X, Is.EqualTo(offset.X).Within(1e-4f * MathF.Max(1f, distance)));
        Assert.That(m2.Center.Y, Is.EqualTo(offset.Y).Within(1e-4f * MathF.Max(1f, distance)));
    }
}
