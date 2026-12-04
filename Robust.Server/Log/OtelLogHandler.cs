using Robust.Shared.Log;
using Serilog;
using Serilog.Events;
using Serilog.Sinks.OpenTelemetry;
using System;
using System.Collections.Generic;

namespace Robust.Server.Log;

/// <summary>
/// Log handler that sends logs to an OpenTelemetry collector using the Serilog OpenTelemetry sink.
/// </summary>
public sealed class OtelLogHandler(
    string serverName,
    string endpoint,
    OtlpProtocol protocol,
    IReadOnlyDictionary<string, string> headers
) : ILogHandler, IDisposable
{
    private readonly Serilog.Core.Logger _sLogger = new LoggerConfiguration()
                                                    .MinimumLevel.Debug()
                                                    .WriteTo.OpenTelemetry(options =>
                                                    {
                                                        options.Endpoint = endpoint;
                                                        options.Protocol = protocol;
                                                        options.ResourceAttributes = new Dictionary<string, object>
                                                        {
                                                            ["App"] = "Robust.Server",
                                                            ["service.name"] = serverName,
                                                        };

                                                        foreach (var (key, value) in headers)
                                                        {
                                                            options.Headers[key] = value;
                                                        }
                                                    })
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
