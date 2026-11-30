using System;
using System.Collections.Generic;
using Robust.Server.Player;
using Robust.Shared;
using Robust.Shared.Configuration;
using Robust.Shared.IoC;
using Robust.Shared.Log;
using Robust.Shared.Network;
using Robust.Shared.Network.Messages;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Robust.Server.Network;

/// <summary>
/// Periodically asks clients which assemblies are loaded in their process and flags clients that have runtime
/// patching libraries loaded (see <see cref="CVars.NetAssemblyReportFlagged"/>) or that stop answering.
/// </summary>
/// <remarks>
/// The client can lie, so this only catches injection tools that do not also patch the reply.
/// It never kicks anyone; content decides what to do through <see cref="ClientFlagged"/>.
/// </remarks>
public interface IAssemblyReportManager
{
    /// <summary>
    /// Raised when a client reports a flagged assembly or misses a report deadline.
    /// </summary>
    event Action<AssemblyReportFlaggedEvent>? ClientFlagged;
}

/// <param name="Session">The flagged player.</param>
/// <param name="FlaggedAssemblies">Newly found flagged assembly names, empty when the client did not answer.</param>
/// <param name="NoReply">True when the client did not answer a request in time.</param>
public readonly record struct AssemblyReportFlaggedEvent(
    ICommonSession Session,
    IReadOnlyList<string> FlaggedAssemblies,
    bool NoReply);

internal sealed partial class AssemblyReportManager : IAssemblyReportManager
{
    [Dependency] private IServerNetManager _net = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IPlayerManager _players = default!;
    [Dependency] private ILogManager _logs = default!;

    private readonly Dictionary<INetChannel, ClientState> _clients = new();
    private ISawmill _sawmill = default!;
    private string[] _flagged = Array.Empty<string>();

    public event Action<AssemblyReportFlaggedEvent>? ClientFlagged;

    public void Initialize()
    {
        _sawmill = _logs.GetSawmill("net.assemblies");
        _net.RegisterNetMessage<MsgAssemblyReportRequest>();
        _net.RegisterNetMessage<MsgAssemblyReport>(OnReport);
        _net.Connected += OnConnected;
        _net.Disconnect += OnDisconnect;
        _cfg.OnValueChanged(CVars.NetAssemblyReportFlagged, SetFlagged, true);
    }

    private void SetFlagged(string value)
    {
        _flagged = value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    private void OnConnected(object? sender, NetChannelArgs args)
    {
        // The client registers its handler before it connects, so it can answer straight away.
        _clients[args.Channel] = new ClientState { NextRequest = _timing.RealTime };
    }

    private void OnDisconnect(object? sender, NetDisconnectedArgs args)
    {
        _clients.Remove(args.Channel);
    }

    public void Update()
    {
        var interval = _cfg.GetCVar(CVars.NetAssemblyReportInterval);
        if (interval <= 0)
            return;

        var now = _timing.RealTime;
        var timeout = TimeSpan.FromSeconds(Math.Max(1f, _cfg.GetCVar(CVars.NetAssemblyReportTimeout)));
        foreach (var (channel, state) in _clients)
        {
            if (state.Deadline is { } deadline && now > deadline)
            {
                state.Deadline = null;
                Flag(channel, Array.Empty<string>(), noReply: true);
            }

            if (now < state.NextRequest)
                continue;

            state.Nonce++;
            state.Deadline = now + timeout;
            state.NextRequest = now + TimeSpan.FromSeconds(interval);
            _net.ServerSendMessage(new MsgAssemblyReportRequest { Nonce = state.Nonce }, channel);
        }
    }

    private void OnReport(MsgAssemblyReport message)
    {
        // Only answers to the request still pending count; anything else is stale or unsolicited.
        if (!_clients.TryGetValue(message.MsgChannel, out var state) ||
            state.Deadline == null ||
            message.Nonce != state.Nonce)
        {
            return;
        }

        state.Deadline = null;

        List<string>? found = null;
        foreach (var name in message.Assemblies)
        {
            if (!IsFlagged(name) || !state.Reported.Add(name))
                continue;

            found ??= new List<string>();
            found.Add(name);
        }

        if (found != null)
            Flag(message.MsgChannel, found, noReply: false);
    }

    private bool IsFlagged(string name)
    {
        foreach (var prefix in _flagged)
        {
            if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private void Flag(INetChannel channel, IReadOnlyList<string> assemblies, bool noReply)
    {
        if (!_players.TryGetSessionByChannel(channel, out var session))
            return;

        if (noReply)
            _sawmill.Warning($"{session} did not answer an assembly report request in time.");
        else
            _sawmill.Warning($"{session} has flagged assemblies loaded: {string.Join(", ", assemblies)}");

        ClientFlagged?.Invoke(new AssemblyReportFlaggedEvent(session, assemblies, noReply));
    }

    private sealed class ClientState
    {
        public TimeSpan NextRequest;
        public TimeSpan? Deadline;
        public int Nonce;

        /// <summary>
        /// Flagged names already reported for this client, so each one is only raised once.
        /// </summary>
        public readonly HashSet<string> Reported = new(StringComparer.OrdinalIgnoreCase);
    }
}
