using System;
using System.Collections.Generic;
using Robust.Shared.Log;
using Serilog;
using Serilog.Events;
using Serilog.Sinks.Loki;
using Serilog.Sinks.Loki.Labels;

namespace Robust.Server.Log
{
    public sealed class LokiLogHandler(LokiSinkConfiguration configuration) : ILogHandler, IDisposable
    {
        private readonly Serilog.Core.Logger _sLogger = new LoggerConfiguration()
                                                        .WriteTo.LokiHttp(() => configuration)
                                                        .MinimumLevel.Debug()
                                                        .CreateLogger();

        public void Log(string sawmillName, LogEvent message)
        {
            if (_sLogger.BindProperty(LogManager.SawmillProperty, sawmillName, false, out var sawmillProperty))
            {
                message.AddOrUpdateProperty(sawmillProperty);
            }

            _sLogger.Write(message);
        }

        public void Dispose()
        {
            _sLogger.Dispose();
        }
    }

    public sealed class LogLabelProvider(string serverName) : ILogLabelProvider
    {
        public IList<LokiLabel> GetLabels()
        {
            return
            [
                new LokiLabel("App", "Robust.Server"),
                new LokiLabel("Server", serverName)
            ];
        }

        public IList<string> PropertiesAsLabels => ["level"];

        public IList<string> PropertiesToAppend => Array.Empty<string>();

        public LokiFormatterStrategy FormatterStrategy => LokiFormatterStrategy.SpecificPropertiesAsLabelsAndRestAppended;
    }
}
