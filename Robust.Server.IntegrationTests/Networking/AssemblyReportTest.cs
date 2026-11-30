using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using Robust.Server.Network;
using Robust.Shared;
using Robust.Shared.Configuration;

namespace Robust.UnitTesting.Server.Networking;

public sealed class AssemblyReportTest : RobustIntegrationTest
{
    [Test]
    public async Task CleanClientIsNotFlagged()
    {
        await using var pair = await StartConnectedPair();
        var (client, server) = pair;

        var flagged = new List<AssemblyReportFlaggedEvent>();
        server.ResolveDependency<IAssemblyReportManager>().ClientFlagged += flagged.Add;

        await RunTicksSync(server, client, 30);

        Assert.That(flagged, Is.Empty);
    }

    [Test]
    public async Task LoadedFlaggedAssemblyIsReported()
    {
        await using var pair = await StartConnectedPair();
        var (client, server) = pair;

        var flagged = new List<AssemblyReportFlaggedEvent>();
        server.ResolveDependency<IAssemblyReportManager>().ClientFlagged += flagged.Add;

        // The client and server share a process here, so an engine assembly stands in for an injected one.
        await server.WaitPost(() =>
        {
            var cfg = server.ResolveDependency<IConfigurationManager>();
            cfg.SetCVar(CVars.NetAssemblyReportFlagged, "Robust.Client");
            cfg.SetCVar(CVars.NetAssemblyReportInterval, 0.01f);
        });

        for (var i = 0; i < 50 && flagged.Count == 0; i++)
        {
            await RunTicksSync(server, client, 5);
        }

        Assert.That(flagged, Is.Not.Empty);
        Assert.That(flagged[0].NoReply, Is.False);
        Assert.That(flagged[0].FlaggedAssemblies, Does.Contain("Robust.Client"));

        // The same assembly is not reported twice for one client.
        var count = flagged.Count;
        await RunTicksSync(server, client, 30);
        Assert.That(flagged.Count(f => f.FlaggedAssemblies.Contains("Robust.Client")), Is.EqualTo(count));
    }
}
