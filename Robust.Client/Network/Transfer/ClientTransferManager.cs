using System;
using System.IO;
using System.Threading.Tasks;
using Robust.Shared;
using Robust.Shared.Asynchronous;
using Robust.Shared.Configuration;
using Robust.Shared.Log;
using Robust.Shared.Network;
using Robust.Shared.Network.Messages.Transfer;
using Robust.Shared.Network.Transfer;

namespace Robust.Client.Network.Transfer;

internal sealed class ClientTransferManager : BaseTransferManager, ITransferManager
{
    private readonly IClientNetManager _netManager;
    private readonly IConfigurationManager _cfg;
    private BaseTransferImpl? _transferImpl;
    private INetChannel? _transferChannel;

    public event Action? ClientHandshakeComplete;

    internal ClientTransferManager(
        IClientNetManager netManager,
        ILogManager logManager,
        ITaskManager taskManager,
        IConfigurationManager cfg)
        : base(logManager, NetMessageAccept.Client, taskManager)
    {
        _netManager = netManager;
        _cfg = cfg;
    }

    public Stream StartTransfer(INetChannel channel, TransferStartInfo startInfo)
    {
        if (_transferImpl == null)
            throw new InvalidOperationException("Not connected yet!");

        if (channel != _netManager.ServerChannel)
            throw new InvalidOperationException("Invalid channel!");

        return _transferImpl.StartTransfer(startInfo);
    }

    public void Initialize()
    {
        _netManager.RegisterNetMessage<MsgTransferInit>(RxTransferInit, NetMessageAccept.Client | NetMessageAccept.Handshake);
        _netManager.RegisterNetMessage<MsgTransferAckInit>();
        _netManager.RegisterNetMessage<MsgTransferData>(RxTransferData, NetMessageAccept.Client | NetMessageAccept.Handshake);
        _netManager.Disconnect += OnNetDisconnect;
    }

    private void OnNetDisconnect(object? sender, NetDisconnectedArgs e)
    {
        _transferImpl?.Dispose();
        _transferImpl = null;
        _transferChannel = null;
    }

    private async void RxTransferInit(MsgTransferInit message)
    {
        if (_transferChannel == message.MsgChannel)
        {
            message.MsgChannel.Disconnect("Transfer channel already initialized");
            return;
        }

        // Left over if a previous connection failed during the handshake.
        _transferImpl?.Dispose();

        BaseTransferImpl impl;
        if (message.HttpInfo is { } httpInfo)
        {
            impl = new ClientTransferImplWebSocket(
                httpInfo,
                Sawmill,
                this,
                message.MsgChannel,
                _cfg.GetCVar(CVars.TransferArtificialDelay));
        }
        else
        {
            impl = new TransferImplLidgren(Sawmill, message.MsgChannel, this, _netManager);
        }

        _transferImpl = impl;
        _transferChannel = message.MsgChannel;

        try
        {
            await impl.ClientInit(default);
        }
        catch (Exception e)
        {
            // Got disposed while connecting.
            if (_transferImpl != impl)
                return;

            Sawmill.Error($"Error connecting transfer channel: {e}");
            message.MsgChannel.Disconnect("Failed to connect transfer channel");
            return;
        }

        if (_transferImpl != impl)
            return;

        ClientHandshakeComplete?.Invoke();
    }

    private void RxTransferData(MsgTransferData message)
    {
        if (_transferImpl is not TransferImplLidgren lidgren)
        {
            message.MsgChannel.Disconnect("Not lidgren");
            return;
        }

        lidgren.ReceiveData(message);
    }

    public Task ServerHandshake(INetChannel channel)
    {
        throw new NotSupportedException();
    }
}
