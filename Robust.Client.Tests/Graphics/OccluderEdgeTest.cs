using System.Collections.Generic;
using System.Numerics;
using NUnit.Framework;
using Robust.Client.Graphics.Clyde;

namespace Robust.Client.Tests.Graphics;

[TestFixture]
internal sealed class OccluderEdgeTest
{
    [TestCase(1f, 0f, 0f, 0f, true)]
    [TestCase(0f, 0f, 1f, 0f, false)]
    [TestCase(1f, 0f, 2f, 0f, false)]
    public void OnlyOppositeCoincidentEdgesAreShared(float x1, float y1, float x2, float y2, bool expected)
    {
        var edge = new Vector4(0, 0, 1, 0);
        var shared = new HashSet<Clyde.OccluderEdgeKey>();

        Clyde.CollectOppositeOccluderEdges([edge, new Vector4(x1, y1, x2, y2)], [], shared);

        Assert.That(shared.Contains(Clyde.OccluderEdgeKey.From(edge)), Is.EqualTo(expected));
    }
}
