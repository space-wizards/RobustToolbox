using System;
using NUnit.Framework;
using Robust.Client.Graphics;
using Robust.Client.Graphics.Clyde;

namespace Robust.Client.Tests.Graphics;

[TestFixture]
[TestOf(typeof(PrimitiveBuffer))]
internal sealed class PrimitiveBufferTest
{
    private readonly ClydeHeadless _clyde = new();

    [Test]
    public void IndexRange()
    {
        using var buffer = _clyde.CreatePrimitiveBuffer([0, 1, 2, 2, 3, 0], new DrawVertexUV2DColor[4]);
        Assert.That(buffer.IndexCount, Is.EqualTo(6));
        buffer.ValidateRange(0, buffer.IndexCount);
        buffer.ValidateRange(3, 3);
        buffer.ValidateRange(6, 0);
    }

    [TestCase(-1, 1)]
    [TestCase(0, -1)]
    [TestCase(1, 3)]
    [TestCase(4, 0)]
    [TestCase(2, int.MaxValue)]
    [TestCase(int.MaxValue, 2)]
    public void InvalidRange(int start, int count)
    {
        using var buffer = _clyde.CreatePrimitiveBuffer([0, 1, 2], new DrawVertexUV2DColor[3]);
        Assert.Throws<ArgumentOutOfRangeException>(() => buffer.ValidateRange(start, count));
    }

    [Test]
    public void InvalidGeometry()
    {
        var vertices = new DrawVertexUV2DColor[3];
        Assert.Throws<ArgumentOutOfRangeException>(() => _clyde.CreatePrimitiveBuffer([0, 1, 3], vertices));
        Assert.Throws<ArgumentOutOfRangeException>(() => _clyde.CreatePrimitiveBuffer([0], []));
        Assert.Throws<ArgumentOutOfRangeException>(() => _clyde.CreatePrimitiveBuffer([], vertices));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            _clyde.CreatePrimitiveBuffer([0], new DrawVertexUV2DColor[ushort.MaxValue + 1]));
    }

    [Test]
    public void LastVertex()
    {
        var vertices = new DrawVertexUV2DColor[ushort.MaxValue];
        using var buffer = _clyde.CreatePrimitiveBuffer([ushort.MaxValue - 1], vertices);
        Assert.Throws<ArgumentOutOfRangeException>(() => _clyde.CreatePrimitiveBuffer([ushort.MaxValue], vertices));
    }

    [Test]
    public void DisposedBuffer()
    {
        var buffer = _clyde.CreatePrimitiveBuffer([0, 1, 2], new DrawVertexUV2DColor[3]);
        buffer.Dispose();
        buffer.Dispose();
        Assert.Throws<ObjectDisposedException>(() => buffer.ValidateRange(0, 3));
    }
}
