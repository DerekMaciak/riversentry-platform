using Microsoft.AspNetCore.SignalR.Client;

namespace RiverSentry.Web.Services;

/// <summary>
/// One connection from the website to the API, which says when towers have uploaded something. The message has
/// no data: each open page reads again with its own permissions. Without the connection the pages still refresh
/// on their timers.
/// </summary>
public sealed class LiveUpdates(IConfiguration configuration, ReadCache reads, ILogger<LiveUpdates> logger)
    : BackgroundService
{
    public event Action? Changed;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var api = new Uri(configuration["Api:BaseUrl"] ?? "http://localhost:5217");
        await using var hub = new HubConnectionBuilder().WithUrl(new Uri(api, "hubs/alerts")).Build();
        hub.On("TowersChanged", () =>
        {
            // Before any page reads again.
            reads.Clear();
            Changed?.Invoke();
        });

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (hub.State == HubConnectionState.Disconnected) await hub.StartAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogDebug(ex, "Live updates are not connected; trying again.");
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}
