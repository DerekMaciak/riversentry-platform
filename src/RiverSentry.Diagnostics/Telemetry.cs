using System.Diagnostics;
using Azure.Monitor.OpenTelemetry.AspNetCore;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace RiverSentry.Diagnostics;

/// <summary>Removes what must not leave the process from a request or dependency before it is exported.</summary>
public sealed class ScrubbingActivityProcessor : BaseProcessor<Activity>
{
    public override void OnEnd(Activity data)
    {
        foreach (var (name, value) in data.TagObjects.ToList())
        {
            if (value is null) continue;
            if (name is "url.path" or "http.target" or "http.route")
                data.SetTag(name, Scrubber.Path(value.ToString()));
            else if (name is "url.full" or "http.url")
                data.SetTag(name, Scrubber.Path(value.ToString(), 400));
            else if (Scrubber.IsSensitiveName(name))
                data.SetTag(name, null);
            else if (value is string text)
                data.SetTag(name, Scrubber.Text(text));
        }

        if (data.StatusDescription is { Length: > 0 } status) data.SetStatus(data.Status, Scrubber.Text(status));
        if (data.DisplayName is { Length: > 0 } display) data.DisplayName = Scrubber.Path(display);
    }
}

/// <summary>
/// The same for log records. The exception object is replaced by its scrubbed description, because its message
/// cannot be changed.
/// </summary>
public sealed class ScrubbingLogProcessor : BaseProcessor<LogRecord>
{
    public override void OnEnd(LogRecord data)
    {
        var values = data.Attributes?.ToList() ?? [];
        var template = values.FirstOrDefault(v => v.Key == "{OriginalFormat}").Value as string;
        var clean = new List<KeyValuePair<string, object?>>(values.Count + 3);
        foreach (var (name, value) in values)
        {
            if (name == "{OriginalFormat}") clean.Add(new(name, value));
            else if (name is "Reference") clean.Add(new(name, ErrorReference.Clean(value?.ToString())));
            else if (Scrubber.IsSensitiveName(name)) clean.Add(new(name, Scrubber.Removed));
            else clean.Add(new(name, value is null or bool or int or long or double ? value : Scrubber.Text(value.ToString())));
        }

        var body = Scrubber.Text(template ?? data.FormattedMessage ?? data.Body);
        if (data.Exception is { } ex)
        {
            clean.Add(new("exception.type", ex.GetType().FullName));
            clean.Add(new("exception.message", Scrubber.Text(ex.Message)));
            clean.Add(new("exception.stacktrace", Scrubber.Stack(ex.StackTrace)));
            body = $"{body} ({ex.GetType().Name}: {Scrubber.Text(ex.Message)})";
            data.Exception = null;
        }

        data.Attributes = clean;
        data.Body = body;
        data.FormattedMessage = body;
    }
}

public static class TelemetrySetup
{
    /// <summary>The standard App Service setting. Without it nothing is sent to Application Insights.</summary>
    public const string ConnectionSetting = "APPLICATIONINSIGHTS_CONNECTION_STRING";

    /// <summary>
    /// Self-reporting for one service: errors for the Issues page, a reference on every request and, where a
    /// connection string is set, Application Insights. The caller registers an <see cref="IErrorSink"/>.
    /// </summary>
    public static void AddRiverSentryDiagnostics(this WebApplicationBuilder builder, string app)
    {
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddSingleton(new ErrorQueue(app));
        builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<ILoggerProvider, ErrorCaptureProvider>());
        builder.Services.AddSingleton<ErrorPump>();
        builder.Services.AddHostedService(s => s.GetRequiredService<ErrorPump>());
        builder.AddRiverSentryTelemetry(app);
    }

    public static void AddRiverSentryTelemetry(this WebApplicationBuilder builder, string app)
    {
        var connection = builder.Configuration[ConnectionSetting];
        if (string.IsNullOrWhiteSpace(connection)) return;

        // Only warnings and errors are sent: information messages can carry values, and cost storage.
        builder.Logging.AddFilter<OpenTelemetryLoggerProvider>(null, LogLevel.Warning);
        // The scrubbers are registered before the exporter, so they run before it.
        builder.Services.AddOpenTelemetry()
            .ConfigureResource(r => r.AddService(app))
            .WithTracing(t => t.AddProcessor(new ScrubbingActivityProcessor()))
            .WithLogging(l => l.AddProcessor(new ScrubbingLogProcessor()))
            .UseAzureMonitor(o =>
            {
                o.ConnectionString = connection;
                o.EnableLiveMetrics = false;
                o.EnableTraceBasedLogsSampler = false; // every error, whether or not its request was sampled
            });
    }
}
