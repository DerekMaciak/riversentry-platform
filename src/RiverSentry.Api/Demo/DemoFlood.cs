using Microsoft.AspNetCore.SignalR;
using RiverSentry.Api.Controllers.V1;
using RiverSentry.Api.Hubs;
using RiverSentry.Api.Notifications;

namespace RiverSentry.Api.Demo;

/// <summary>
/// Plays the flood a step at a time, from the head creeks down the river, and can be played again. While it
/// is in use it also keeps the demo towers current. Nothing runs where demo data is not allowed.
/// </summary>
public sealed class DemoFlood(
    DemoGate gate, IServiceScopeFactory scopes, IHubContext<AlertHub> hub, NotificationSignal signal,
    IConfiguration configuration, ILogger<DemoFlood> logger) : IDisposable
{
    public const int Steps = 24;

    /// <summary>A flood left running is ended, so that the next person does not walk into it.</summary>
    private static readonly TimeSpan LeftOn = TimeSpan.FromMinutes(30);

    /// <summary>How old a demo report may grow while someone is looking.</summary>
    private static readonly TimeSpan Refresh = TimeSpan.FromMinutes(10);

    private readonly Lock _state = new();
    private CancellationTokenSource? _playing;
    private Task _run = Task.CompletedTask;
    private DateTime _lastKept = DateTime.MinValue;

    public int Step { get; private set; }

    /// <summary>
    /// True from the moment play is answered. Writing the first step can take many seconds on a small database,
    /// and the flood must be stoppable all that time.
    /// </summary>
    public bool Playing
    {
        get { lock (_state) return _playing is not null && !_run.IsCompleted; }
    }

    private TimeSpan Every =>
        TimeSpan.FromMilliseconds(Math.Clamp(configuration.GetValue("Demo:FloodStepMilliseconds", 5000), 0, 60_000));

    /// <summary>Starts from calm. A flood already playing starts again.</summary>
    public async Task PlayAsync(CancellationToken ct)
    {
        await StopAsync(ct);
        lock (_state)
        {
            _playing = new CancellationTokenSource();
            _run = RunAsync(_playing.Token);
        }
    }

    /// <summary>Stops the flood and puts the demo towers back to calm.</summary>
    public async Task StopAsync(CancellationToken ct)
    {
        await HaltAsync();
        using var scope = scopes.CreateScope();
        await scope.ServiceProvider.GetRequiredService<DemoService>().ResetAsync(ct);
        await ChangedAsync(ct);
    }

    /// <summary>Stops playing without writing: before the data is removed.</summary>
    public async Task HaltAsync()
    {
        Task run;
        CancellationTokenSource? playing;
        lock (_state)
        {
            (run, playing) = (_run, _playing);
            _playing = null;
            Step = 0;
        }
        if (playing is null) return;
        await playing.CancelAsync();
        await run;
        playing.Dispose();
    }

    private async Task RunAsync(CancellationToken ct)
    {
        await Task.Yield();
        var run = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        try
        {
            for (var step = 1; step <= Steps; step++)
            {
                var front = DemoPlan.FirstKm + (DemoPlan.LastKm - DemoPlan.FirstKm) * step / Steps;
                var began = DateTime.UtcNow;
                using (var scope = scopes.CreateScope())
                    await scope.ServiceProvider.GetRequiredService<DemoService>().FloodAsync(front, run, ct);
                Step = step;
                await ChangedAsync(ct);
                // The writing counts toward the step, so that the flood takes the time it is meant to.
                var left = Every - (DateTime.UtcNow - began);
                if (left > TimeSpan.Zero) await Task.Delay(left, ct);
            }

            await Task.Delay(LeftOn, ct);
            using var end = scopes.CreateScope();
            await end.ServiceProvider.GetRequiredService<DemoService>().ResetAsync(ct);
            Step = 0;
            await ChangedAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "The demo flood stopped.");
        }
    }

    /// <summary>Called as signed-in people read: looks once a minute at most, and writes only when due.</summary>
    public async Task KeepCurrentAsync()
    {
        if (!gate.Enabled) return;
        lock (_state)
        {
            if (DateTime.UtcNow - _lastKept < TimeSpan.FromMinutes(1)) return;
            _lastKept = DateTime.UtcNow;
        }
        try
        {
            using var scope = scopes.CreateScope();
            await scope.ServiceProvider.GetRequiredService<DemoService>().KeepCurrentAsync(Refresh, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "The demo towers could not be refreshed.");
        }
    }

    /// <summary>Open pages read again. The message carries nothing.</summary>
    private async Task ChangedAsync(CancellationToken ct)
    {
        signal.Nudge();
        await hub.Clients.All.SendAsync(IngestController.ChangedMessage, ct);
    }

    public void Dispose() => _playing?.Cancel();
}
