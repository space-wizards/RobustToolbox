using System;
using System.Threading;

namespace Robust.Client.Graphics;

/// <summary>
///     Immutable indexed geometry created by <see cref="IClyde.CreatePrimitiveBuffer"/>.
/// </summary>
/// <remarks>
///     Disposing the buffer prevents new draws. Draws already queued can still complete.
/// </remarks>
public abstract class PrimitiveBuffer : IDisposable
{
    public int IndexCount { get; }

    private int _disposed;

    internal PrimitiveBuffer(int indexCount)
    {
        IndexCount = indexCount;
    }

    internal static void ValidateGeometry(ReadOnlySpan<ushort> indices, ReadOnlySpan<DrawVertexUV2DColor> vertices)
    {
        if (vertices.IsEmpty || vertices.Length > ushort.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(vertices));

        if (indices.IsEmpty || indices.Length > int.MaxValue / sizeof(ushort) ||
            indices.ContainsAnyInRange((ushort) vertices.Length, ushort.MaxValue))
            throw new ArgumentOutOfRangeException(nameof(indices));
    }

    internal void ValidateRange(int startIndex, int indexCount)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        ArgumentOutOfRangeException.ThrowIfNegative(startIndex);
        ArgumentOutOfRangeException.ThrowIfNegative(indexCount);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(startIndex, IndexCount);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(indexCount, IndexCount - startIndex);
    }

    public void Dispose()
    {
        DisposeCore();
        GC.SuppressFinalize(this);
    }

    ~PrimitiveBuffer()
    {
        DisposeCore();
    }

    private void DisposeCore()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
            Release();
    }

    private protected abstract void Release();
}
