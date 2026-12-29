using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using RiverSentry.Application.Interfaces;

namespace RiverSentry.Api.Security;

/// <summary>Writes refused attempts to the audit log. A failure to write never changes the answer.</summary>
public static class Refusals
{
    public static async Task RecordAsync(
        HttpContext context, string entityType, string? entityKey, string reason)
    {
        try
        {
            var action = $"{context.Request.Method} {context.GetEndpoint()?.DisplayName ?? "request"}";
            if (context.GetEndpoint() is RouteEndpoint route)
                action = $"{context.Request.Method} {route.RoutePattern.RawText}";
            if (action.Length > 100) action = action[..100];

            // Not the request's token: a caller who hangs up must still be recorded.
            await context.RequestServices.GetRequiredService<IAuditLog>()
                .RecordRefusedAsync(action, entityType, entityKey, reason, CancellationToken.None);
        }
        catch (Exception ex)
        {
            context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(Refusals))
                .LogError(ex, "A refused attempt could not be recorded.");
        }
    }
}

/// <summary>Records the refusals made by [Authorize], which no controller sees.</summary>
public sealed class AuditingAuthorizationResultHandler : IAuthorizationMiddlewareResultHandler
{
    private readonly AuthorizationMiddlewareResultHandler _default = new();

    public async Task HandleAsync(
        RequestDelegate next, HttpContext context, AuthorizationPolicy policy, PolicyAuthorizationResult result)
    {
        if (!result.Succeeded)
            await Refusals.RecordAsync(context, "Request", null, result.Challenged ? "Not signed in" : "Not allowed");

        await _default.HandleAsync(next, context, policy, result);
    }
}
