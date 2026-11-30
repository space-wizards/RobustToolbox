using System;
using System.Collections.Generic;
using System.Linq;
using Robust.Shared.IoC;
using Robust.Shared.Network;
using Robust.Shared.Network.Messages;

namespace Robust.Client.Network;

/// <summary>
/// Answers the server's <see cref="MsgAssemblyReportRequest"/> with the names of the assemblies loaded in this process.
/// </summary>
internal sealed partial class AssemblyReporter
{
    [Dependency] private IClientNetManager _net = default!;

    public void Initialize()
    {
        _net.RegisterNetMessage<MsgAssemblyReportRequest>(OnRequest);
        _net.RegisterNetMessage<MsgAssemblyReport>();
    }

    private void OnRequest(MsgAssemblyReportRequest message)
    {
        _net.ClientSendMessage(new MsgAssemblyReport
        {
            Nonce = message.Nonce,
            Assemblies = LoadedAssemblies(),
        });
    }

    /// <summary>
    /// Every assembly in the process, whichever load context it was loaded into.
    /// </summary>
    private static string[] LoadedAssemblies()
    {
        var names = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (assembly.GetName().Name is { } name)
                names.Add(name);
        }

        return names.Take(MsgAssemblyReport.MaxAssemblies).ToArray();
    }
}
