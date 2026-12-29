using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RiverSentry.Api.Security;
using RiverSentry.Application.Services;
using RiverSentry.Application.Interfaces;
using RiverSentry.Domain.Entities;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Api.Controllers.V1;

/// <summary>Everything under /api/v1 needs sign-in unless a route says otherwise.</summary>
[ApiController]
[Authorize]
public abstract class V1Controller(RiverSentryDbContext db, PermissionService permissions) : ControllerBase
{
    protected RiverSentryDbContext Db => db;

    protected Guid UserId => SignedInUserMiddleware.UserIdOf(HttpContext)
        ?? throw new InvalidOperationException("An authorized request without a user.");

    protected Task<EffectiveAccess> AccessAsync() => permissions.AccessAsync(UserId, HttpContext.RequestAborted);

    /// <summary>The answer to a refusal, which is also recorded. Null when allowed.</summary>
    protected async Task<ActionResult?> RefuseAsync(Permit permit, string entityType, object? entityKey)
    {
        if (permit == Permit.Allowed) return null;

        await Refusals.RecordAsync(HttpContext, entityType, entityKey?.ToString(),
            permit == Permit.Hidden ? "No access" : "Role is not enough");

        return permit == Permit.Hidden ? NotFound() : StatusCode(StatusCodes.Status403Forbidden);
    }

    protected ActionResult Invalid(string error) => BadRequest(new { error });

    protected ActionResult Clash(string error) => Conflict(new { error });

    protected static CapabilitiesDto Capabilities(ProductType t) =>
        new(t.HasWaterSensor, t.HasLights, t.HasSpeaker, t.HasBattery, t.HasCharger, t.HasWifi, t.HasCellular);

    /// <summary>Links are shown on public pages, so only web addresses are stored.</summary>
    protected static bool IsWebAddress(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && (uri.Scheme == "https" || uri.Scheme == "http");

    protected static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
