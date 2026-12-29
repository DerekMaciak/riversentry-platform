using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using RiverSentry.Api.Licensing;
using RiverSentry.Api.Security;
using RiverSentry.Contracts.DTOs.Licensed;
using RiverSentry.Domain.Entities;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Api.Controllers.Licensed;

/// <summary>What outside customers read with an API key (docs/licensed-api.md). Reads only.</summary>
[ApiController]
[Route("api/licensed/v1")]
[AllowAnonymous] // the API key is checked by RequireApiKey
[RequireApiKey]
public sealed class LicensedController(RiverSentryDbContext db, LicensedViews views) : ControllerBase
{
    public const int MaxPage = 500;

    private LicensedCaller Caller => (LicensedCaller)HttpContext.Items[ApiKeyMiddleware.CallerItem]!;

    [HttpGet("me")]
    public async Task<LicensedMeDto> Me(CancellationToken ct)
    {
        var client = await db.ApiClients.AsNoTracking().SingleAsync(c => c.Id == Caller.ClientId, ct);
        return new LicensedMeDto(client.Id, client.Name, ScopeNames(client.Scopes),
            Domain.ReportedState.AsUtc(client.ExpiresAt), client.RequestsPerMinute);
    }

    [HttpGet("towers")]
    public async Task<ActionResult<IReadOnlyList<LicensedTowerDto>>> Towers(CancellationToken ct)
    {
        if (await RefuseAsync(Caller.Scopes != LicenceScope.None, "Device") is { } refused) return refused;
        return await views.TowersAsync(Caller, null, ct);
    }

    [HttpGet("towers/{id:guid}")]
    public async Task<ActionResult<LicensedTowerDto>> Tower(Guid id, CancellationToken ct)
    {
        if (await RefuseAsync(Caller.Scopes != LicenceScope.None, "Device") is { } refused) return refused;
        // Outside the grant and not existing answer the same.
        return (await views.TowersAsync(Caller, id, ct)).SingleOrDefault() is { } tower ? tower : NotFound();
    }

    /// <summary>Oldest first. Pass each answer's nextCursor to the next call; none is missed or repeated.</summary>
    [HttpGet("events")]
    public async Task<ActionResult<LicensedEventPageDto>> Events(
        string? after, int limit = 100, CancellationToken ct = default)
    {
        if (await RefuseAsync(Caller.Scopes.HasFlag(LicenceScope.Alarms), "LicensedEvent") is { } refused)
            return refused;

        long position = 0;
        if (!string.IsNullOrEmpty(after)
            && !long.TryParse(after, NumberStyles.None, CultureInfo.InvariantCulture, out position))
            return BadRequest(new { error = "That cursor was not given by this API." });
        var take = Math.Clamp(limit, 1, MaxPage);

        var bound = await views.CommittedBoundAsync(ct);
        var events = await views.EventsAsync(Caller.ClientId, position, bound, take + 1, ct);
        var more = events.Count > take;
        if (more) events.RemoveAt(take);
        return new LicensedEventPageDto(await views.DescribeAsync(events, ct),
            LicensedViews.Cursor(events.Count == 0 ? position : LicensedViews.Position(events[^1].Version)), more);
    }

    public static IReadOnlyList<string> ScopeNames(LicenceScope scopes) =>
        new[] { LicenceScope.Status, LicenceScope.Health, LicenceScope.Alarms }
            .Where(s => scopes.HasFlag(s)).Select(s => s.ToString().ToLowerInvariant()).ToList();

    private async Task<ActionResult?> RefuseAsync(bool allowed, string entity)
    {
        if (allowed) return null;
        await Refusals.RecordAsync(HttpContext, entity, null, "The key does not have this permission");
        return StatusCode(StatusCodes.Status403Forbidden);
    }
}

/// <summary>401 unless <see cref="ApiKeyMiddleware"/> accepted a key.</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class RequireApiKeyAttribute : Attribute, IAsyncAuthorizationFilter
{
    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var http = context.HttpContext;
        http.Response.Headers.CacheControl = "no-store";
        if (http.Items.ContainsKey(ApiKeyMiddleware.CallerItem)) return;
        if (http.Items[ApiKeyMiddleware.RefusalItem] is KeyRefusal refusal)
            await Refusals.RecordAsync(http, nameof(ApiClientKey), refusal.KeyId, refusal.Reason);
        http.Response.Headers.WWWAuthenticate = "ApiKey";
        context.Result = new UnauthorizedResult();
    }
}
