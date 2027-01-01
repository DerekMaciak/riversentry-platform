using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using RiverSentry.Api.Services;
using RiverSentry.Application.Services;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Domain.Enums;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Api.Controllers.V1;

/// <summary>Incidents, health and receipts from what towers uploaded.</summary>
[Route("api/v1")]
public sealed class LiveController(
    RiverSentryDbContext db, PermissionService permissions, LiveViews views, IMemoryCache cache)
    : V1Controller(db, permissions)
{
    public const string PublicKey = "public-live";

    /// <summary>Public towers only: alarms and drills with their cause, never who or health.</summary>
    [HttpGet("public/live")]
    [AllowAnonymous]
    public async Task<LiveDto> Public(CancellationToken ct)
    {
        if (cache.TryGetValue(PublicKey, out LiveDto? held)) return held!;
        var live = await views.LiveAsync(null, ct);
        cache.Set(PublicKey, live, TimeSpan.FromSeconds(2));
        return live;
    }

    [HttpGet("live")]
    public async Task<LiveDto> Mine(CancellationToken ct) => await views.LiveAsync(await AccessAsync(), ct);

    /// <summary>
    /// What is sounding now among the caller's towers. The same towers and incidents as /towers and /live say,
    /// without the rest: the website asks this every few seconds on every page.
    /// </summary>
    [HttpGet("live/alarms")]
    public async Task<ActiveAlarmsDto> Alarms(CancellationToken ct) => await views.AlarmsAsync(await AccessAsync(), ct);

    [HttpGet("towers/{id:guid}/live")]
    public async Task<ActionResult<TowerLiveDto>> Tower(Guid id, CancellationToken ct)
    {
        var access = await AccessAsync();
        if (await RefuseAsync(PermissionService.Tower(access, id, AccessRole.Viewer), "Device", id) is { } refused)
            return refused;
        return await views.TowerAsync(id, access, ct) is { } found ? found : NotFound();
    }
}
