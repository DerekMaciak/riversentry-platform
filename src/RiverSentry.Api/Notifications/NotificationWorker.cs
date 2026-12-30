using Microsoft.AspNetCore.SignalR;
using RiverSentry.Api.Controllers.V1;
using RiverSentry.Api.Hubs;

namespace RiverSentry.Api.Notifications;

/// <summary>
/// Runs the evaluator after uploads and on a timer (silence sends nothing by itself). With nobody following and
/// no tower heard from lately it waits long, so that it does not keep the database awake.
/// </summary>
public sealed class NotificationWorker(
    IServiceScopeFactory scopes, NotificationSignal signal, IHubContext<AlertHub> hub,
    IConfiguration configuration, ILogger<NotificationWorker> logger) : BackgroundService
{
    public const string Setting = "Notifications:Worker";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (configuration.GetValue<bool?>(Setting) == false) return;

        var often = TimeSpan.FromSeconds(Math.Max(1, configuration.GetValue("Notifications:IntervalSeconds", 60)));
        var cleaned = DateTime.MinValue;
        while (!stoppingToken.IsCancellationRequested)
        {
            var wait = often;
            try
            {
                using var scope = scopes.CreateScope();
                var evaluator = scope.ServiceProvider.GetRequiredService<NotificationEvaluator>();
                var result = await evaluator.RunAsync(stoppingToken);
                if (!result.Busy) wait = TimeSpan.FromHours(1);
                if (result.Told > 0)
                    await hub.Clients.All.SendAsync(IngestController.ChangedMessage, stoppingToken);
                if (DateTime.UtcNow - cleaned > TimeSpan.FromHours(12))
                {
                    await evaluator.ForgetOldAsync(stoppingToken);
                    cleaned = DateTime.UtcNow;
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Notifications were not worked out; trying again.");
            }

            try
            {
                await signal.WaitAsync(wait, stoppingToken);
                // Uploads come in bursts.
                await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}
