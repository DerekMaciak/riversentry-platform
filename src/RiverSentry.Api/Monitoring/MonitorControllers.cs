using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using RiverSentry.Api.Controllers.V1;
using RiverSentry.Application.Services;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Domain;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Api.Monitoring;

[Route("api/v1")]
public sealed class MonitorController(
    RiverSentryDbContext db, PermissionService permissions, MonitorViews views, IMemoryCache cache)
    : V1Controller(db, permissions)
{
    public const string PublicKey = "public-monitor";

    /// <summary>Public towers only, with no health or readings.</summary>
    [HttpGet("public/monitor")]
    [AllowAnonymous]
    public async Task<MonitorDto> Public(CancellationToken ct)
    {
        if (cache.TryGetValue(PublicKey, out MonitorDto? held)) return held!;
        var monitor = await views.ReadAsync(null, ct);
        cache.Set(PublicKey, monitor, TimeSpan.FromSeconds(2));
        return monitor;
    }

    [HttpGet("monitor")]
    public async Task<MonitorDto> Mine(CancellationToken ct) => await views.ReadAsync(await AccessAsync(), ct);
}

/// <summary>Event history of one tower, a family, an area or everything the caller may see.</summary>
[Route("api/v1/events")]
public sealed class EventsController(
    RiverSentryDbContext db, PermissionService permissions, EventViews views, PublicListing listing)
    : V1Controller(db, permissions)
{
    public const int PageSize = 50;
    private const int MaxPageSize = 200;
    private const int Deepest = 10_000;
    public const int ExportLimit = 5000;

    [HttpGet]
    public async Task<ActionResult<EventPageDto>> List(
        Guid? towerId, Guid? familyId, Guid? areaId, string? types, DateTime? from, DateTime? to,
        int page = 1, int pageSize = PageSize, CancellationToken ct = default)
    {
        var (see, query, refused) = await ReadAsync(towerId, familyId, areaId, types, from, to, ct);
        if (refused is not null) return refused;

        var size = Math.Clamp(pageSize, 1, MaxPageSize);
        if (page < 1 || (long)(page - 1) * size >= Deepest)
            return Invalid("That page is too far back. Narrow the dates instead.");

        var at = DateTime.UtcNow;
        var (events, more) = await views.ReadAsync(see!, query!, (page - 1) * size, size, ct);
        return new EventPageDto(at, page, size, more, events);
    }

    [HttpGet("export.csv")]
    public async Task<IActionResult> Export(
        Guid? towerId, Guid? familyId, Guid? areaId, string? types, DateTime? from, DateTime? to,
        CancellationToken ct = default)
    {
        var (see, query, refused) = await ReadAsync(towerId, familyId, areaId, types, from, to, ct);
        if (refused is not null) return refused;

        var (events, more) = await views.ReadAsync(see!, query!, 0, ExportLimit, ct);
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(EventViews.Csv(events, more))).ToArray();
        return File(bytes, "text/csv; charset=utf-8", $"riversentry-events-{DateTime.UtcNow:yyyyMMdd-HHmm}.csv");
    }

    private async Task<(TowerVisibility?, EventQuery?, ActionResult?)> ReadAsync(
        Guid? towerId, Guid? familyId, Guid? areaId, string? types, DateTime? from, DateTime? to, CancellationToken ct)
    {
        if (new[] { towerId, familyId, areaId }.Count(x => x is not null) > 1)
            return (null, null, Invalid("Choose a tower, a family or an area, not several."));

        var kinds = string.IsNullOrWhiteSpace(types)
            ? EventKinds.All.ToHashSet()
            : types.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet();
        if (!kinds.IsSubsetOf(EventKinds.All)) return (null, null, Invalid("Unknown event type."));

        var see = await TowerVisibility.ReadAsync(Db, listing, await AccessAsync(), ct);
        var towers = Db.Devices.AsNoTracking();
        if (towerId is { } tower) towers = towers.Where(d => d.Id == tower);
        if (familyId is { } family) towers = towers.Where(d => d.FamilyId == family);
        if (areaId is { } area)
            towers = towers.Where(d => Db.AreaFamilies.Any(l => l.AreaId == area && l.Area.IsActive
                && l.Family.IsActive && l.FamilyId == d.FamilyId));
        var ids = (await towers.Select(d => d.Id).ToListAsync(ct)).Where(see.Sees).ToList();

        // Something with nothing in it that the caller may see is not told apart from something that is not there.
        if (ids.Count == 0 && (towerId ?? familyId ?? areaId) is { } asked)
        {
            var scope = towerId is not null ? "Device" : familyId is not null ? "Family" : "Area";
            var permit = familyId is { } f ? PermissionService.Family(see.Access!, f, Domain.Enums.AccessRole.Viewer)
                : areaId is { } a ? PermissionService.Area(see.Access!, a, Domain.Enums.AccessRole.Viewer)
                : Permit.Hidden;
            if (permit != Permit.Allowed) return (null, null, await RefuseAsync(Permit.Hidden, scope, asked));
        }

        return (see, new EventQuery(ids, kinds, Utc(from), Utc(to)), null);
    }

    private static DateTime? Utc(DateTime? at) => at is { } value ? ReportedState.AsUtc(value) : null;
}
