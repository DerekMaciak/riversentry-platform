using RiverSentry.Api.Security;
using RiverSentry.Application.Interfaces;
using RiverSentry.Contracts.DTOs.V1;

namespace RiverSentry.Api.Demo;

/// <summary>
/// Runs what a demo button asked for apart from the request, one at a time, and keeps how the latest one went.
/// Writing 660 towers can take longer on a small database than a browser, the website or Azure waits for an
/// answer. Held in memory: after a restart there is no job, and nothing is claimed about one.
/// </summary>
public sealed class DemoJobs(IServiceScopeFactory scopes, ILogger<DemoJobs> logger)
{
    /// <summary>The work. It returns why it refused to do it, or null when it is done.</summary>
    public delegate Task<string?> Work(IServiceProvider services, Action<string> stage);

    /// <param name="Refused">Failed because it may not be done, not because something broke.</param>
    public sealed record End(DemoJobDto Job, bool Refused);

    private readonly Lock _lock = new();
    private DemoJobDto? _job;
    private DateTime _began;
    private Task<End>? _finished;

    public DemoJobDto? Latest
    {
        get { lock (_lock) return _job is { Running: true } job ? job with { Seconds = Seconds() } : _job; }
    }

    public static string Busy(string kind) => kind switch
    {
        DemoJobDto.Load => "The demo data is still loading. Wait for it to finish.",
        DemoJobDto.Remove => "The demo data is still being removed. Wait for it to finish.",
        _ => "The flood is still being changed. Wait a moment."
    };

    /// <summary>
    /// Starts the work. Asked again for what is already running, it gives that one, so a second press is safe.
    /// While something else runs, it gives that one and no task: nothing was started.
    /// </summary>
    public (DemoJobDto Job, Task<End>? Finished) Start(string kind, Actor actor, Work work)
    {
        lock (_lock)
        {
            if (_job is { Running: true } running)
                return (running, running.Kind == kind ? _finished : null);

            var job = new DemoJobDto(Guid.NewGuid(), kind, DemoJobDto.Working, "starting", 0, null);
            (_job, _began) = (job, DateTime.UtcNow);
            _finished = Task.Run(() => RunAsync(job, actor, work));
            return (job, _finished);
        }
    }

    private async Task<End> RunAsync(DemoJobDto job, Actor actor, Work work)
    {
        string? error;
        var refused = false;
        try
        {
            using var scope = scopes.CreateScope();
            if (scope.ServiceProvider.GetRequiredService<ICurrentActor>() is HttpCurrentActor current)
                current.ActingFor = actor;
            error = await work(scope.ServiceProvider, stage =>
            {
                lock (_lock) _job = _job! with { Stage = stage };
            });
            refused = error is not null;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "The demo {Kind} did not finish.", job.Kind);
            // The save is one transaction, but a lost connection can hide whether it was kept.
            error = "The server could not confirm that it finished. The counts here show what is held. "
                + "It is safe to press the button again.";
        }

        lock (_lock)
        {
            _job = _job! with
            {
                State = error is null ? DemoJobDto.Done : DemoJobDto.Failed, Error = error, Seconds = Seconds()
            };
            return new End(_job, refused);
        }
    }

    private int Seconds() => (int)(DateTime.UtcNow - _began).TotalSeconds;
}
