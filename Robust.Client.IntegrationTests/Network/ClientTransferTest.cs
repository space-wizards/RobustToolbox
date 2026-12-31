using System;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using Moq;
using NUnit.Framework;
using Robust.Client.Network.Transfer;
using Robust.Shared.Asynchronous;
using Robust.Shared.Configuration;
using Robust.Shared.Log;
using Robust.Shared.Network;
using Robust.Shared.Network.Messages.Transfer;

namespace Robust.Client.IntegrationTests.Network;

[TestFixture]
[TestOf(typeof(ClientTransferManager))]
[Parallelizable(ParallelScope.All)]
internal sealed class ClientTransferTest
{
    [Test]
    [TestCase("ws://example.com/rt_transfer_init", true)]
    [TestCase("wss://example.com:1212/server/rt_transfer_init", true)]
    [TestCase("http://example.com/rt_transfer_init", false)]
    [TestCase("ws://example.com/", false)]
    [TestCase("ws://example.com/other?/rt_transfer_init", false)]
    [TestCase("ws://example.com/other#/rt_transfer_init", false)]
    [TestCase("ws://a:b@example.com/rt_transfer_init", false)]
    [TestCase("/rt_transfer_init", false)]
    [TestCase("", false)]
    public void ParseEndpoint(string url, bool valid)
    {
        Assert.That(TransferEndpoint.TryParse(url, out _), Is.EqualTo(valid));
    }

    [Test]
    // Public server
    [TestCase("8.8.8.8", "1.1.1.1", true)]
    [TestCase("2606:4700::1", "1.1.1.1", true)]
    [TestCase("127.0.0.1", "1.1.1.1", false)]
    [TestCase("::ffff:127.0.0.1", "1.1.1.1", false)]
    [TestCase("::1", "1.1.1.1", false)]
    [TestCase("::", "1.1.1.1", false)]
    [TestCase("0.0.0.0", "1.1.1.1", false)]
    [TestCase("10.0.0.1", "1.1.1.1", false)]
    [TestCase("100.64.0.1", "1.1.1.1", false)]
    [TestCase("169.254.169.254", "1.1.1.1", false)]
    [TestCase("172.16.0.1", "1.1.1.1", false)]
    [TestCase("172.32.0.1", "1.1.1.1", true)]
    [TestCase("192.168.0.1", "::ffff:1.1.1.1", false)]
    [TestCase("fe80::1", "1.1.1.1", false)]
    [TestCase("fd00::1", "1.1.1.1", false)]
    // LAN server
    [TestCase("192.168.0.2", "192.168.0.1", true)]
    [TestCase("8.8.8.8", "192.168.0.1", true)]
    [TestCase("127.0.0.1", "192.168.0.1", false)]
    // Local server
    [TestCase("127.0.0.1", "::1", true)]
    [TestCase("192.168.0.1", "127.0.0.1", true)]
    public void AddressAllowed(string address, string server, bool allowed)
    {
        Assert.That(TransferEndpoint.IsAddressAllowed(IPAddress.Parse(address), IPAddress.Parse(server)),
            Is.EqualTo(allowed));
    }

    [Test]
    public async Task ConnectsToLocalServer()
    {
        using var listener = StartListener(out var url);
        var accepted = Accept(listener);

        var setup = new Setup("127.0.0.1");
        setup.Init(url);

        using var socket = await accepted.WaitAsync(TimeSpan.FromSeconds(10));
        await setup.Complete.Task.WaitAsync(TimeSpan.FromSeconds(10));
        setup.Channel.Verify(c => c.Disconnect(It.IsAny<string>()), Times.Never);

        // Can't initialize twice.
        setup.Init(url);
        setup.Channel.Verify(c => c.Disconnect("Transfer channel already initialized"), Times.Once);
    }

    [Test]
    public async Task PublicServerCantUseLocalhost()
    {
        using var listener = StartListener(out var url);
        var accepted = Accept(listener);

        var setup = new Setup("1.1.1.1");
        setup.Init(url);

        await setup.Disconnected.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.That(accepted.IsCompleted, Is.False);
        Assert.That(setup.Complete.Task.IsCompleted, Is.False);
    }

    private static async Task<System.Net.WebSockets.WebSocket> Accept(HttpListener listener)
    {
        var context = await listener.GetContextAsync();
        return (await context.AcceptWebSocketAsync(null)).WebSocket;
    }

    private static HttpListener StartListener(out string url)
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint) probe.LocalEndpoint).Port;
        probe.Stop();

        var listener = new HttpListener();
        listener.Prefixes.Add($"http://localhost:{port}/");
        listener.Start();
        url = $"ws://localhost:{port}/rt_transfer_init";
        return listener;
    }

    private sealed class Setup
    {
        public readonly Mock<INetChannel> Channel = new();
        public readonly TaskCompletionSource Complete = new();
        public readonly TaskCompletionSource Disconnected = new();
        private ProcessMessage<MsgTransferInit>? _rxInit;

        public Setup(string serverAddress)
        {
            Channel.Setup(c => c.RemoteEndPoint).Returns(new IPEndPoint(IPAddress.Parse(serverAddress), 1212));
            Channel.Setup(c => c.Disconnect(It.IsAny<string>())).Callback(() => Disconnected.TrySetResult());

            var net = new Mock<IClientNetManager>();
            net.Setup(n => n.RegisterNetMessage(It.IsAny<ProcessMessage<MsgTransferInit>>(), It.IsAny<NetMessageAccept>()))
                .Callback((ProcessMessage<MsgTransferInit> rx, NetMessageAccept _) => _rxInit = rx);

            var manager = new ClientTransferManager(
                net.Object,
                new LogManager(),
                Mock.Of<ITaskManager>(),
                Mock.Of<IConfigurationManager>());
            manager.ClientHandshakeComplete += () => Complete.TrySetResult();
            manager.Initialize();
        }

        public void Init(string url)
        {
            _rxInit!(new MsgTransferInit { MsgChannel = Channel.Object, HttpInfo = (url, new byte[32]) });
        }
    }
}
