using System;
using System.Threading.Tasks;
using Robust.Shared.Log;
using Robust.UnitTesting.Pool;

namespace Robust.UnitTesting;

public partial class RobustIntegrationTest
{
    /// <summary>
    /// <see cref="TestPair{TServer,TClient}"/> implementation using <see cref="RobustIntegrationTest"/> instances.
    /// </summary>
    [Virtual]
    public class TestPair : TestPair<ServerIntegrationInstance, ClientIntegrationInstance>
    {
        protected override async Task<ClientIntegrationInstance> GenerateClient()
        {
            // Set this before starting so that errors logged during startup fail tests too.
            ClientLogHandler.FailureLevel = InitialFailureLevel();
            var client = new ClientIntegrationInstance(ClientOptions());
            await client.WaitIdleAsync();
            client.Resolve<ILogManager>().GetSawmill("loc").Level = LogLevel.Error;
            // Use the real CVar value after it actually starts.
            client.CfgMan.OnValueChanged(RTCVars.FailureLogLevel, value => ClientLogHandler.FailureLevel = value, true);
            await client.WaitIdleAsync();
            return client;
        }

        protected override async Task<ServerIntegrationInstance> GenerateServer()
        {
            ServerLogHandler.FailureLevel = InitialFailureLevel();
            var server = new ServerIntegrationInstance(ServerOptions());
            await server.WaitIdleAsync();
            server.Resolve<ILogManager>().GetSawmill("loc").Level = LogLevel.Error;
            server.CfgMan.OnValueChanged(RTCVars.FailureLogLevel, value => ServerLogHandler.FailureLevel = value, true);
            return server;
        }

        /// <summary>
        /// The failure log level the instances will start with, see <see cref="RTCVars.FailureLogLevel"/>.
        /// </summary>
        private LogLevel InitialFailureLevel()
        {
            foreach (var (cvar, value) in Manager.DefaultCvars)
            {
                if (cvar == RTCVars.FailureLogLevel.Name && Enum.TryParse<LogLevel>(value, out var level))
                    return level;
            }

            return RTCVars.FailureLogLevel.DefaultValue;
        }

        protected virtual ClientIntegrationOptions ClientOptions()
        {
            var options = new ClientIntegrationOptions
            {
                PreloadResources = Settings.PreloadClientResources,
                ContentAssemblies = Manager.ClientAssemblies,
                OverrideLogHandler = () => ClientLogHandler
            };

            options.Options = new()
            {
                LoadConfigAndUserData = false,
                LoadContentResources = false,
            };

            foreach (var (cvar, value) in Manager.DefaultCvars)
            {
                options.CVarOverrides[cvar] = value;
            }

            return options;
        }

        protected virtual ServerIntegrationOptions ServerOptions()
        {
            var options = new ServerIntegrationOptions
            {
                ContentAssemblies = Manager.ServerAssemblies,
                OverrideLogHandler = () => ServerLogHandler
            };

            options.Options = new()
            {
                LoadConfigAndUserData = false,
                LoadContentResources = false,
            };

            foreach (var (cvar, value) in Manager.DefaultCvars)
            {
                options.CVarOverrides[cvar] = value;
            }

            return options;
        }
    }
}
