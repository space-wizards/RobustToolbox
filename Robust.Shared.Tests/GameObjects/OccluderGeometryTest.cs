using System.Numerics;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Physics.Shapes;

namespace Robust.Shared.Tests.GameObjects;

[TestFixture]
public sealed class OccluderGeometryTest
{
    [TestCase(0.5f, 0.75f, 0f, 1f, 0.5f, false)]
    [TestCase(-0.5f, 0.25f, 1f, 0f, 0.25f, false)]
    [TestCase(-0.5f, 0.25f, 1f, 0f, 1f, true)]
    [TestCase(0.25f, 0.25f, 1f, 0f, 0.25f, true)]
    public void ClipsVisionRayToConvexPolygon(
        float x,
        float y,
        float dx,
        float dy,
        float maxLength,
        bool expected)
    {
        var triangle = new Polygon([Vector2.Zero, Vector2.UnitX, Vector2.UnitY]);
        Assert.That(
            OccluderSystem.RayIntersectsPolygon(triangle, new Vector2(x, y), new Vector2(dx, dy), maxLength),
            Is.EqualTo(expected));
    }
}
