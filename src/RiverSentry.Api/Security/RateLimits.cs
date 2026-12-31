using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace RiverSentry.Api.Security;

/// <summary>
/// Limits /api/v1, every write and the maintenance records. The older public reads are not limited: the store app
/// uses them, and the website calls them for all its visitors from one address, so a limit could hide flood
/// information.
/// </summary>
public static class RateLimits
{
    public const string PerUserSetting = "RateLimits:SignedInPerMinute";
    public const string AnonymousSetting = "RateLimits:AnonymousPerMinute";
    public const string IngestSetting = "RateLimits:TowerUploadsPerMinute";

    public static void AddRiverSentryRateLimits(this IServiceCollection services) =>
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = (context, _) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var wait))
                    context.HttpContext.Response.Headers.RetryAfter =
                        ((int)Math.Ceiling(wait.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
                return ValueTask.CompletedTask;
            };
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(Partition);
        });

    private static RateLimitPartition<string> Partition(HttpContext context)
    {
        var request = context.Request;
        var licensed = request.Path.StartsWithSegments("/api/licensed");
        var write = !(HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method)
            || HttpMethods.IsOptions(request.Method));
        // Public alarms are flood information, like the older reads; the answer is cached instead.
        // /api/maintenance is not public: every attempt without its key is counted and recorded.
        var limitedRead = licensed || request.Path.StartsWithSegments("/api/v1")
            || request.Path.StartsWithSegments("/api/maintenance");
        if (request.Path.StartsWithSegments("/api/v1/public/live")
            || request.Path.StartsWithSegments("/api/v1/public/monitor")
            || request.Path.StartsWithSegments("/hubs") || (!write && !limitedRead))
            return RateLimitPartition.GetNoLimiter("unlimited");

        var configuration = context.RequestServices.GetRequiredService<IConfiguration>();
        // Towers have their own allowance: a whole family may sit behind one address.
        if (request.Path.StartsWithSegments("/api/v1/ingest")
            || request.Path.StartsWithSegments("/api/v1/tower-commands"))
            return RateLimitPartition.GetFixedWindowLimiter("tower:" + context.Connection.RemoteIpAddress,
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = configuration.GetValue(IngestSetting, 600),
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0
                });
        // A licensed client's own allowance, however many keys or addresses it uses.
        if (context.Items[Licensing.ApiKeyMiddleware.CallerItem] is Licensing.LicensedCaller caller)
            // The limit is part of the key: a limiter keeps the number it was made with, so a changed one needs its own.
            return RateLimitPartition.GetFixedWindowLimiter($"client:{caller.ClientId}:{caller.RequestsPerMinute}",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = caller.RequestsPerMinute,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0
                });
        var user = SignedInUserMiddleware.UserIdOf(context);
        var limit = user is null
            ? configuration.GetValue(AnonymousSetting, 60)
            : configuration.GetValue(PerUserSetting, 300);
        var key = user is null ? "ip:" + context.Connection.RemoteIpAddress : "user:" + user;

        return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = limit,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        });
    }
}
