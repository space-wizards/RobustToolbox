using System.Security.Cryptography;
using NUnit.Framework;
using Robust.Shared.Utility;

namespace Robust.UnitTesting.Shared.Utility;

[TestFixture]
[Parallelizable(ParallelScope.All)]
[TestOf(typeof(ZStd))]
internal sealed class ZStdTest
{
    [Test]
    public async Task TestRoundTrip([Values] bool async)
    {
        var data = RandomNumberGenerator.GetBytes(500_000);
        using var decompress = new ZStdDecompressStream(new MemoryStream(Compress(data)));
        var result = new MemoryStream();

        if (async)
            await decompress.CopyToAsync(result);
        else
            decompress.CopyTo(result);

        Assert.That(result.ToArray(), Is.EqualTo(data));
    }

    [Test]
    public void TestInvalidReadLength([Values(-1, int.MinValue, 10_000_000, int.MaxValue)] int length)
    {
        using var stream = new ZStdDecompressStream(new CallbackStream(() => length));
        var buffer = new byte[1024];

        Assert.That(() => stream.Read(buffer), Throws.InstanceOf<IOException>());
        Assert.That(async () => await stream.ReadAsync(buffer), Throws.InstanceOf<IOException>());
    }

    [Test]
    public void TestDisposeDuringRead()
    {
        ZStdDecompressStream stream = default!;
        stream = new ZStdDecompressStream(new CallbackStream(() =>
        {
            stream.Dispose();
            return 1024;
        }));

        Assert.That(() => stream.Read(new byte[1024]), Throws.InstanceOf<ObjectDisposedException>());
    }

    [Test]
    public void TestContextDisposed()
    {
        var stream = new ZStdCompressStream(new MemoryStream());
        stream.Context.Dispose();

        Assert.That(() => stream.Write(new byte[1024]), Throws.InstanceOf<ObjectDisposedException>());
        Assert.That(() => stream.Flush(), Throws.InstanceOf<ObjectDisposedException>());
    }

    private static byte[] Compress(byte[] data)
    {
        var stream = new MemoryStream();
        using (var compress = new ZStdCompressStream(stream, ownStream: false))
        {
            compress.Write(data);
        }

        return stream.ToArray();
    }

    private sealed class CallbackStream(Func<int> read) : Stream
    {
        public override int Read(byte[] buffer, int offset, int count) => read();
        public override int Read(Span<byte> buffer) => read();
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancel = default) => new(read());
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    }
}
