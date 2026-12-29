using RiverSentry.Application.Services;

namespace RiverSentry.Api.Services;

/// <summary>
/// Runs the public device and family queries once before requests arrive. Just after a deployment the
/// first one took over 30 s on the Basic database and the caller got an error.
/// </summary>
public static class StartupWarmUp
{
    public static async Task RunAsync(IServiceProvider services, ILogger logger)
    {
        // Kept well inside the time App Service allows a container to start.
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        try
        {
            using var scope = services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<DeviceService>().GetAllDevicesAsync(limit.Token);
            await scope.ServiceProvider.GetRequiredService<FamilyService>().GetAllFamiliesAsync(limit.Token);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Warm-up did not finish; the first requests may be slow.");
        }
    }
}
