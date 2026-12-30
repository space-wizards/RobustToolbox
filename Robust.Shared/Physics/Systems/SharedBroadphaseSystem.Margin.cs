using System;
using System.Numerics;
using Robust.Shared.Physics.Collision.Shapes;

namespace Robust.Shared.Physics.Systems;

public abstract partial class SharedBroadphaseSystem
{
    /*
     * Like Box2D proxies get an enlarged AABB and only go in the move buffer once a shape leaves it so slow or
     * jittering bodies don't re-query the broadphase every tick.
     */

    private const float MaxAabbMargin = 0.05f;
    private const float AabbMarginFraction = 0.125f;

    /// <summary>
    /// Smaller margin for static bodies due to speculative contact distance.
    /// </summary>
    private const float StaticAabbMargin = 4f * PhysicsConstants.LinearSlop;

    /// <summary>
    /// How much to enlarge a proxy AABB by.
    /// </summary>
    internal static float GetAabbMargin(IPhysShape shape, int childIndex, bool isStatic)
    {
        if (isStatic)
            return StaticAabbMargin;

        return MathF.Min(MaxAabbMargin, AabbMarginFraction * GetShapeExtent(shape, childIndex));
    }

    /// <summary>
    /// Distance from the shape's center to its furthest point.
    /// </summary>
    private static float GetShapeExtent(IPhysShape shape, int childIndex)
    {
        switch (shape)
        {
            case PhysShapeCircle circle:
                return circle.Radius;
            case PolygonShape poly:
            {
                var maxSqr = 0f;

                for (var i = 0; i < poly.VertexCount; i++)
                {
                    maxSqr = MathF.Max(maxSqr, Vector2.DistanceSquared(poly.Vertices[i], poly.Centroid));
                }

                return MathF.Sqrt(maxSqr);
            }
            case EdgeShape edge:
                return 0.5f * Vector2.Distance(edge.Vertex1, edge.Vertex2);
            case ChainShape chain:
            {
                var next = childIndex + 1 < chain.Vertices.Length ? chain.Vertices[childIndex + 1] : chain.Vertices[0];
                return 0.5f * Vector2.Distance(chain.Vertices[childIndex], next);
            }
            default:
                return MaxAabbMargin / AabbMarginFraction;
        }
    }
}
