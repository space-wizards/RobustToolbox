using System;
using System.IO;
using System.Net.Http;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;
using Robust.Shared.Log;
using Robust.Shared.Network;
using Robust.Shared.Network.Transfer;

namespace Robust.Client.Network.Transfer;

internal sealed class ClientTransferImplWebSocket : TransferImplWebSocket
{
    private readonly (string EndpointUrl, byte[] Key) _info;
    private readonly bool _slow;
    private readonly CancellationTokenSource _connectCancel = new();

    public ClientTransferImplWebSocket(
        (string EndpointUrl, byte[] Key) info,
        ISawmill sawmill,
        BaseTransferManager parent,
        INetChannel channel,
        bool slow)
        : base(sawmill, parent, channel)
    {
        _info = info;
        _slow = slow;
    }

    public override async Task ClientInit(CancellationToken cancel)
    {
        if (!TransferEndpoint.TryParse(_info.EndpointUrl, out var uri))
            throw new InvalidDataException($"Invalid transfer endpoint: '{_info.EndpointUrl}'");

        using var linkedCancel = CancellationTokenSource.CreateLinkedTokenSource(cancel, _connectCancel.Token);
        cancel = linkedCancel.Token;

        var clientWs = new ClientWebSocket();
        clientWs.Options.SetRequestHeader(KeyHeaderName, Convert.ToBase64String(_info.Key));
        clientWs.Options.SetRequestHeader(UserIdHeaderName, Channel.UserId.ToString());

        try
        {
            if (_slow)
                await Task.Delay(2000, cancel);

            var serverAddress = Channel.RemoteEndPoint.Address;
            using var handler = HappyEyeballsHttp.CreateHttpHandler(
                autoRedirect: false,
                addressFilter: address => TransferEndpoint.IsAddressAllowed(address, serverAddress));
            // A proxy would be what gets checked by the filter, instead of the actual endpoint.
            handler.UseProxy = false;
            using var invoker = new HttpMessageInvoker(handler);

            await clientWs.ConnectAsync(uri, invoker, cancel);
            cancel.ThrowIfCancellationRequested();
        }
        catch
        {
            clientWs.Dispose();
            throw;
        }

        WebSocket = clientWs;

        ReadThread();
    }

    public override void Dispose()
    {
        _connectCancel.Cancel();

        base.Dispose();
    }

    public override Task ServerInit()
    {
        throw new NotSupportedException();
    }
}
