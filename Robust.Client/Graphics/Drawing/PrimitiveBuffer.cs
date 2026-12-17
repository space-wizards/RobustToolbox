using System;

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

    private bool _disposed;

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
        ObjectDisposedException.ThrowIf(_disposed, this);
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
        if (_disposed)
            return;

        _disposed = true;
        Release();
    }

    private protected abstract void Release();
}
