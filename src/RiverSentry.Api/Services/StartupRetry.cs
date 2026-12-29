namespace RiverSentry.Api.Services;

/// <summary>
/// Retries startup work (database migration and seeding) so that a dropped
/// database connection does not stop the API from starting.
/// </summary>
public static class StartupRetry
{
    // Kept short: App Service gives up on a container that takes too long to start.
    public static readonly TimeSpan[] DefaultDelays =
        [TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(20)];

    /// <summary>
    /// Runs <paramref name="action"/>, retrying once after each delay. The last failure is thrown.
    /// </summary>
    public static async Task RunAsync(Func<Task> action, IReadOnlyList<TimeSpan> delays, ILogger logger)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await action();
                return;
            }
            catch (Exception ex) when (attempt < delays.Count)
            {
                logger.LogWarning(ex, "Database startup attempt {Attempt} failed; retrying in {Delay}.",
                    attempt + 1, delays[attempt]);
                await Task.Delay(delays[attempt]);
            }
        }
    }
}
