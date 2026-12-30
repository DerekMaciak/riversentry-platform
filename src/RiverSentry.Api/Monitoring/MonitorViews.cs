using Microsoft.EntityFrameworkCore;
using RiverSentry.Api.Services;
using RiverSentry.Application.Interfaces;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Contracts.Ingest;
using RiverSentry.Domain;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;
using RiverSentry.Infrastructure.Data;
using RiverSentry.Infrastructure.Ingest;

namespace RiverSentry.Api.Monitoring;

/// <summary>The central monitor: every tower the caller may see, with what may be said about each now.</summary>
public sealed class MonitorViews(RiverSentryDbContext db, PublicListing listing, LiveViews live)
{
    private static readonly TimeSpan RecentlyEnded = TimeSpan.FromDays(7);
    private const long WaterChecks = (1 << 4) | (1 << 5);

    public async Task<MonitorDto> ReadAsync(EffectiveAccess? access, CancellationToken ct)
    {
        var see = await TowerVisibility.ReadAsync(db, listing, access, ct);
        var devices = (await db.Devices.AsNoTracking().Include(d => d.ProductType).Include(d => d.Family)
                .ToListAsync(ct))
            .Where(d => see.Sees(d.Id)).ToList();

        var since = DateTime.UtcNow - RecentlyEnded;
        var incidents = await live.IncidentsForAsync(
            db.Incidents.Where(i => i.Towers.Any(t => t.IsActive) || i.UpdatedAt >= since), see.All, access, ct, 200);
        var causes = incidents.Where(i => i.Active).SelectMany(i => i.Towers.Where(t => t.Active))
            .GroupBy(t => t.TowerId).ToDictionary(g => g.Key, g => g.First().Cause);

        var reported = devices.Where(d => d.LastIngestAt != null && see.All.Contains(d.Id)).Select(d => d.Id).ToList();
        var latest = await ReportTrust.LatestAsync(db, reported, ct);

        var links = await db.AreaFamilies.AsNoTracking().Where(l => l.Area.IsActive && l.Family.IsActive)
            .Select(l => new { l.AreaId, l.FamilyId, l.Area.Name }).ToListAsync(ct);
        var familiesShown = devices.Where(d => d.FamilyId != null).Select(d => d.FamilyId!.Value).ToHashSet();
        if (access is not null) familiesShown.UnionWith(access.Families.Keys);
        // Area names are for signed-in people: the public lists have never carried them.
        var areas = access is null ? [] : links
            .Where(l => familiesShown.Contains(l.FamilyId) || access.Areas.ContainsKey(l.AreaId))
            .GroupBy(l => (l.AreaId, l.Name))
            .Select(g => new MonitorAreaDto(g.Key.AreaId, g.Key.Name,
                g.Select(l => l.FamilyId).Where(familiesShown.Contains).ToList()))
            .OrderBy(a => a.Name).ToList();
        var areaIds = areas.SelectMany(a => a.FamilyIds.Select(f => (Family: f, a.Id)))
            .ToLookup(x => x.Family, x => x.Id);

        var follows = access is null ? [] : await db.Follows.AsNoTracking()
            .Where(f => f.UserId == access.UserId).ToListAsync(ct);
        var followedAreas = follows.Where(f => f.AreaId != null).Select(f => f.AreaId!.Value).ToHashSet();

        var towers = devices.OrderBy(d => d.Name).Select(d =>
        {
            var report = latest.GetValueOrDefault(d.Id)?.Shown;
            var mine = see.Mine(d.Id);
            var heard = Later(report?.MeasuredAt, d.LastStatusAt);
            var current = d.ReportsState && ReportedState.IsFresh(heard);
            var state = d.ShownStateAt(heard);
            var water = report?.WaterInputs;
            // Wet stays on screen however old; dry is only said of a current report.
            bool? Wet(int bit) => !mine || water is null ? null
                : (water.Value & bit) != 0 ? true : current ? false : null;
            var areaList = d.FamilyId is { } f ? areaIds[f].ToList() : [];

            return new MonitorTowerDto(
                d.Id, d.Name, d.FamilyId, d.Family?.Name, areaList, d.ProductType.Code, d.ProductType.Name,
                d.Latitude, d.Longitude, d.LocationDescription, state, d.ReportsState, current,
                heard is { } h ? ReportedState.AsUtc(h) : null,
                current && report?.State == (byte)TowerState.Disarmed,
                report is not null && (report.FaultMask & WaterChecks) != 0,
                mine ? report is null ? "unknown" : LiveViews.Overall(report) : null,
                mine && current ? report?.BatteryVolts : null,
                mine && current ? report?.DcVolts : null,
                Wet(1), Wet(2),
                mine && report is not null ? LiveViews.FirmwareText(report.FirmwareVersion) : null,
                causes.GetValueOrDefault(d.Id) ?? CauseOf(state),
                see.Role(d.Id), d.IsPubliclyVisible,
                mine && !d.IsSimulated && !listing.Registered(d),
                d.IsSimulated,
                follows.Any(x => x.DeviceId == d.Id || x.FamilyId != null && x.FamilyId == d.FamilyId)
                    || areaList.Any(followedAreas.Contains),
                d.ReportsState && see.Told(d.Id) && report is not null ? ReportTrust.IsTrusted(report) : null,
                d.IsDisabled,
                d.IsDisabled && d.RemoteDisabledUntil is { } until ? ReportedState.AsUtc(until) : null);
        }).ToList();

        var names = devices.ToDictionary(d => d.Id, d => d.Name);
        var shownIds = names.Keys.ToList();
        var alerts = (await db.AlertEvents.AsNoTracking()
                .Where(a => a.ResolvedAt == null && shownIds.Contains(a.DeviceId))
                .OrderByDescending(a => a.TriggeredAt).ToListAsync(ct))
            .Select(a => new MonitorAlertDto(a.Id, a.DeviceId, names[a.DeviceId], a.AlarmType,
                ReportedState.AsUtc(a.TriggeredAt)))
            .ToList();

        return new MonitorDto(DateTime.UtcNow, (int)ReportedState.StaleAfter.TotalMinutes, towers, incidents, alerts,
            devices.Where(d => d.Family is not null).Select(d => new MonitorGroupDto(d.Family!.Id, d.Family.Name))
                .Distinct().OrderBy(g => g.Name).ToList(),
            areas,
            devices.Select(d => new MonitorTypeDto(d.ProductType.Code, d.ProductType.Name)).Distinct()
                .OrderBy(t => t.Code).ToList());
    }

    private static DateTime? Later(DateTime? a, DateTime? b) => a is null ? b : b is null || a > b ? a : b;

    private static string? CauseOf(DeviceState state) => state switch
    {
        DeviceState.AlarmWater => "Water detected at this tower",
        DeviceState.AlarmUpstream => "Triggered by another tower (which one is not reported)",
        DeviceState.AlarmSilent => "Silent alarm: no siren at the tower",
        DeviceState.AlarmDrill => "Drill or test, not a real alarm",
        _ => null
    };
}
