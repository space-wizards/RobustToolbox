using System;
using System.Collections.Concurrent;
using OpenToolkit.Graphics.OpenGL4;

namespace Robust.Client.Graphics.Clyde;

internal partial class Clyde
{
    private readonly ConcurrentQueue<(uint Vao, GLBuffer Vertices, GLBuffer Indices)> _primitiveBufferDisposeQueue = new();

    public PrimitiveBuffer CreatePrimitiveBuffer(ReadOnlySpan<ushort> indices, ReadOnlySpan<DrawVertexUV2DColor> vertices)
    {
        if (!IsMainThread())
            throw new InvalidOperationException("Primitive buffers must be created on the main thread.");

        PrimitiveBuffer.ValidateGeometry(indices, vertices);

        var vao = GenVertexArray();
        GLBuffer? vbo = null;
        GLBuffer? ebo = null;
        try
        {
            BindVertexArray(vao);
            vbo = new GLBuffer(this, BufferTarget.ArrayBuffer, BufferUsageHint.StaticDraw);
            vbo.Reallocate(vertices);
            SetupVAOLayout();
            CheckGlError();
            ebo = new GLBuffer(this, BufferTarget.ElementArrayBuffer, BufferUsageHint.StaticDraw);
            ebo.Reallocate(indices);
            return new ClydePrimitiveBuffer(this, vao, vbo, ebo, indices.Length);
        }
        catch
        {
            DeleteVertexArray(vao);
            vbo?.Delete();
            ebo?.Delete();
            throw;
        }
    }

    private void FlushPrimitiveBufferDispose()
    {
        while (_primitiveBufferDisposeQueue.TryDequeue(out var buffer))
        {
            DeleteVertexArray(buffer.Vao);
            buffer.Vertices.Delete();
            buffer.Indices.Delete();
        }
    }

    private sealed class ClydePrimitiveBuffer(Clyde owner, uint vao, GLBuffer vertices, GLBuffer indices, int indexCount)
        : PrimitiveBuffer(indexCount)
    {
        public readonly Clyde Owner = owner;
        public readonly uint Vao = vao;

        private protected override void Release()
        {
            // A queued draw may still reference this VAO until the end of the frame.
            Owner._primitiveBufferDisposeQueue.Enqueue((Vao, vertices, indices));
        }
    }
}
