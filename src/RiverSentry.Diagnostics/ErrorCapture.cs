using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RiverSentry.Contracts.DTOs.V1;

namespace RiverSentry.Diagnostics;

/// <summary>Where grouped errors are kept. A failure is retried later and never reaches a request.</summary>
public interface IErrorSink
{
    Task SendAsync(IReadOnlyList<ErrorItemDto> errors, CancellationToken ct);
}

/// <summary>
/// The errors waiting to be sent. Adding never blocks and never throws; when full, new ones are dropped.
/// </summary>
public sealed class ErrorQueue
{
    private readonly Channel<ErrorItemDto> _channel = Channel.CreateBounded<ErrorItemDto>(
        new BoundedChannelOptions(500) { FullMode = BoundedChannelFullMode.DropWrite });

    public ErrorQueue(string app)
    {
        App = app;
        var assembly = Assembly.GetEntryAssembly();
        Version = (assembly?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? "unknown").Split('+') is [var number, var commit]
                ? $"{number}+{commit[..Math.Min(8, commit.Length)]}"
                : assembly?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";
    }

    public string App { get; }
    public string Version { get; }

    public void Add(ErrorItemDto error) => _channel.Writer.TryWrite(error);

    internal bool TryTake(out ErrorItemDto error) => _channel.Reader.TryRead(out error!);
}

/// <summary>Every error that is logged, by us or by the framework, becomes a scrubbed entry in the queue.</summary>
public sealed class ErrorCaptureProvider(ErrorQueue queue, IHttpContextAccessor http) : ILoggerProvider
{
    // One exception is often logged twice on its way up.
    private static readonly ConditionalWeakTable<Exception, object> Seen = new();

    public ILogger CreateLogger(string categoryName) => new Capture(this, categoryName);

    public void Dispose()
    {
    }

    private sealed class Capture(ErrorCaptureProvider owner, string category) : ILogger
    {
        // Our own sending, and EF, whose failures arrive again as the exception they throw.
        private readonly bool _ignored = category.StartsWith("RiverSentry.Diagnostics", StringComparison.Ordinal)
            || category.StartsWith("OpenTelemetry", StringComparison.Ordinal)
            || category.StartsWith("Azure.", StringComparison.Ordinal)
            || category.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal);

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => !_ignored && logLevel is >= LogLevel.Error and < LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            try
            {
                owner.Take(category, state as IReadOnlyList<KeyValuePair<string, object?>>,
                    () => formatter(state, exception), exception);
            }
            catch (Exception)
            {
                // Reporting a fault must never cause one.
            }
        }
    }

    private void Take(string category, IReadOnlyList<KeyValuePair<string, object?>>? values, Func<string> formatted,
        Exception? exception)
    {
        var context = http.HttpContext;
        if (exception is OperationCanceledException && context?.RequestAborted.IsCancellationRequested == true) return;
        if (exception is not null)
        {
            if (Seen.TryGetValue(exception, out _)) return;
            Seen.AddOrUpdate(exception, exception);
        }

        // The template, not the filled-in text: the values put into it may be about a person.
        var template = values?.FirstOrDefault(v => v.Key == "{OriginalFormat}").Value as string;
        var message = Scrubber.Text(template ?? formatted());
        if (exception is not null) message = Scrubber.Text($"{message} {exception.Message}");

        var reference = ErrorReference.Clean(values?.FirstOrDefault(v => v.Key == "Reference").Value as string);
        if (context is not null && context.Items.TryGetValue(ReferenceItem, out var held)) reference ??= held as string;
        reference ??= ErrorReference.Current();

        var operation = context?.GetEndpoint() is RouteEndpoint route && route.RoutePattern.RawText is { } pattern
                && !pattern.Contains("_blazor")
            ? $"{context.Request.Method} {pattern}" : category;
        var type = exception?.GetType().Name ?? "Error";
        var now = DateTime.UtcNow;
        queue.Add(new ErrorItemDto(queue.App, type, message, Scrubber.Stack(exception?.ToString() is { } all
            ? StackOf(all) : null), Scrubber.Path(operation), queue.Version, reference, 1, now, now));

        if (context is not null) context.Items[CapturedItem] = true;
    }

    internal const string ReferenceItem = "RiverSentry.Reference";
    internal const string CapturedItem = "RiverSentry.ErrorCaptured";

    // The frames only: the messages in ToString() are scrubbed separately.
    private static string StackOf(string text) => string.Join('\n', text.Split('\n')
        .Select(l => l.TrimEnd('\r'))
        .Where(l => l.TrimStart().StartsWith("at ", StringComparison.Ordinal)
            || l.TrimStart().StartsWith("---", StringComparison.Ordinal)));
}

/// <summary>Sends what is queued, grouped, every few seconds. What could not be sent waits for the next time.</summary>
public sealed class ErrorPump(ErrorQueue queue, IErrorSink sink, IConfiguration configuration, ILogger<ErrorPump> logger)
    : BackgroundService
{
    public const string SecondsSetting = "Diagnostics:FlushSeconds";
    private const int MaxHeld = 200;
    private const int Batch = 50;

    private readonly Dictionary<string, ErrorItemDto> _held = [];
    private readonly SemaphoreSlim _one = new(1, 1);

    public async Task FlushAsync(CancellationToken ct = default)
    {
        await _one.WaitAsync(ct);
        try
        {
            while (queue.TryTake(out var error)) Hold(error);
            while (_held.Count > 0)
            {
                var some = _held.Take(Batch).ToList();
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
                limit.CancelAfter(TimeSpan.FromSeconds(30));
                await sink.SendAsync(some.Select(p => p.Value).ToList(), limit.Token);
                foreach (var (key, _) in some) _held.Remove(key);
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("Errors could not be recorded yet: {Type}", ex.GetType().Name);
        }
        finally
        {
            _one.Release();
        }
    }

    private void Hold(ErrorItemDto error)
    {
        var key = Classifier.Fingerprint(error.App, error.ExceptionType, error.Operation, error.Message, error.Stack);
        if (_held.TryGetValue(key, out var held))
            _held[key] = held with { Count = held.Count + error.Count, LastAt = error.LastAt, Reference = error.Reference };
        else if (_held.Count < MaxHeld)
            _held.Add(key, error);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var seconds = configuration.GetValue(SecondsSetting, 5);
        if (seconds <= 0) return; // tests flush themselves
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(seconds));
            while (await timer.WaitForNextTickAsync(stoppingToken)) await FlushAsync(stoppingToken);
        }
        catch (OperationCanceledException)
        {
        }
    }
}
