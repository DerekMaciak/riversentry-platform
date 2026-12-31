using System.Buffers.Binary;
using Microsoft.EntityFrameworkCore;
using RiverSentry.Api.Services;
using RiverSentry.Contracts.DTOs.Licensed;
using RiverSentry.Contracts.Ingest;
using RiverSentry.Domain;
using RiverSentry.Domain.Entities;
using RiverSentry.Infrastructure.Data;
using RiverSentry.Infrastructure.Ingest;

namespace RiverSentry.Api.Licensing;

/// <summary>
/// The one place that decides what a licensed client may see. Worked out from the database on every use:
/// the towers that are public and real, in an active family granted directly or through an active area.
/// </summary>
public sealed class LicensedViews(RiverSentryDbContext db)
{
    public async Task<HashSet<Guid>> FamilyIdsAsync(Guid clientId, CancellationToken ct)
    {
        var grants = db.ApiClientGrants.AsNoTracking().Where(g => g.ClientId == clientId);
        var direct = await grants.Where(g => g.FamilyId != null && g.Family!.IsActive)
            .Select(g => g.FamilyId!.Value).ToListAsync(ct);
        var viaArea = await (
                from grant in grants
                where grant.AreaId != null && grant.Area!.IsActive
                join link in db.AreaFamilies on grant.AreaId equals link.AreaId
                where link.Family.IsActive
                select link.FamilyId)
            .ToListAsync(ct);
        // Demo families are not there for licensed clients, not even by name.
        return [.. direct.Concat(viaArea).Where(id => !DemoData.IsDemo(id))];
    }

    /// <summary>Never a private tower (a residence) or a simulated one.</summary>
    private IQueryable<Device> Visible(HashSet<Guid> families)
    {
        var ids = families.ToList();
        return db.Devices.AsNoTracking().Where(d => d.FamilyId != null && ids.Contains(d.FamilyId.Value)
            && !d.IsSimulated && (d.PublicVisibility ?? d.ProductType.IsPublicByDefault));
    }

    public async Task<List<LicensedTowerDto>> TowersAsync(LicensedCaller caller, Guid? only, CancellationToken ct)
    {
        var query = Visible(await FamilyIdsAsync(caller.ClientId, ct));
        if (only is { } one) query = query.Where(d => d.Id == one);
        var towers = await query.OrderBy(d => d.Name).ThenBy(d => d.Id).Select(d => new
        {
            d.Id, d.Name, FamilyId = d.FamilyId!.Value, FamilyName = d.Family!.Name, TypeCode = d.ProductType.Code,
            Reports = d.ProductType.ReportsState != false || d.LastIngestAt != null,
            d.Latitude, d.Longitude, d.LocationDescription, d.RemoteDisable, d.RemoteDisabledUntil
        }).ToListAsync(ct);
        if (towers.Count == 0) return [];

        var ids = towers.Select(t => t.Id).ToList();
        // Not the tower's stored state: seeded rows claim "armed" although nothing was ever heard.
        var reports = await ReportTrust.LatestAsync(db, ids, ct);
        var parts = await db.IncidentTowers.AsNoTracking().Where(p => ids.Contains(p.DeviceId) && p.IsActive)
            .ToListAsync(ct);
        var ends = await db.IncidentTowers.AsNoTracking()
            .Where(p => ids.Contains(p.DeviceId) && (p.OffSequence != null || p.VerifiedOffSequence != null))
            .ToListAsync(ct);

        return towers.Select(t =>
        {
            var report = reports.GetValueOrDefault(t.Id)?.Shown;
            var active = parts.Where(p => p.DeviceId == t.Id).OrderBy(p => p.OnReceivedAt).ToList();
            var cleared = report is not null
                && ends.Any(p => p.DeviceId == t.Id && TowerIngestService.ClearedSince(p, report));
            var status = caller.Scopes.HasFlag(LicenceScope.Status);
            var disabled = t.RemoteDisable == 2 || t.RemoteDisable == 1
                && t.RemoteDisabledUntil is { } until && ReportedState.AsUtc(until) > DateTime.UtcNow;
            return new LicensedTowerDto(
                t.Id, t.Name, new LicensedFamilyDto(t.FamilyId, t.FamilyName), t.TypeCode,
                status ? new LicensedLocationDto(t.Latitude, t.Longitude, t.LocationDescription) : null,
                status ? NotArmed(Status(t.Reports, report, active, cleared), disabled) : null,
                caller.Scopes.HasFlag(LicenceScope.Health) ? Health(report) : null,
                caller.Scopes.HasFlag(LicenceScope.Alarms)
                    ? active.Select(p => new LicensedAlarmDto(p.IncidentId, Kind(p.AlarmKind),
                        Reality(p.AlarmKind, p.Reality), Cause(p.Cause),
                        ReportedState.AsUtc(p.OnAt ?? p.OnReceivedAt!.Value), p.OnAt is not null, null, null,
                        p.Verified)).ToList()
                    : null,
                disabled);
        }).ToList();
    }

    private static LicensedStatusDto NotArmed(LicensedStatusDto status, bool disabled) =>
        disabled && status.State is "armed" or "unknown" ? status with { State = "disarmed" } : status;

    private static LicensedStatusDto Status(
        bool reports, TowerReport? report, List<IncidentTower> active, bool cleared)
    {
        var measured = report is null ? (DateTime?)null : ReportedState.AsUtc(report.MeasuredAt);
        if (active.Count > 0)
            return new LicensedStatusDto("alarm",
                active.All(p => TowerIngestService.IsDrill(p.AlarmKind, p.Reality)), measured,
                active.Any(p => p.Verified));
        // A model with no software is armed and nothing else; it is never measured.
        if (!reports) return new LicensedStatusDto("armed", false, null, false);
        var verified = report is not null && ReportTrust.IsTrusted(report);

        var state = report is null ? TowerState.Init : (TowerState)report.State;
        if (report is not null && state is >= TowerState.AlarmWater and <= TowerState.AlarmShooter)
            // An alarm is not cleared by age; an "off" heard since it was measured does clear it.
            return new LicensedStatusDto(cleared ? "unknown" : "alarm",
                !cleared && state == TowerState.AlarmDrill, measured, verified);

        var word = report is null || !ReportedState.IsFresh(report.MeasuredAt) ? "unknown"
            : state == TowerState.Armed ? "armed"
            : state == TowerState.Disarmed ? "disarmed"
            : "unknown";
        return new LicensedStatusDto(word, false, measured, verified);
    }

    private static LicensedHealthDto Health(TowerReport? r)
    {
        if (r is null) return new LicensedHealthDto("unknown", false, null, [], null, null, null, null, null);
        var fresh = ReportedState.IsFresh(r.MeasuredAt);
        // Old measurements are withheld rather than shown as if current; known faults stay listed.
        var water = fresh ? r.WaterInputs : null;
        return new LicensedHealthDto(LiveViews.Overall(r), fresh, ReportedState.AsUtc(r.MeasuredAt),
            LiveViews.Checks(r), fresh ? r.BatteryVolts : null, fresh ? r.DcVolts : null,
            water is { } a ? (a & 1) != 0 : null, water is { } b ? (b & 2) != 0 : null,
            LiveViews.FirmwareText(r.FirmwareVersion), ReportTrust.IsTrusted(r));
    }

    // Events

    public static string Cursor(long position) => position.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public static long Position(byte[] version) => BinaryPrimitives.ReadInt64BigEndian(version);

    private static byte[] Version(long position)
    {
        var bytes = new byte[8];
        BinaryPrimitives.WriteInt64BigEndian(bytes, position);
        return bytes;
    }

    /// <summary>
    /// Every event numbered below this is committed or never will be. Read before the events themselves, so a
    /// slow save can delay an event but never make a reader skip it.
    /// </summary>
    public async Task<long> CommittedBoundAsync(CancellationToken ct) =>
        Position((await db.Database
            .SqlQuery<byte[]>($"SELECT CAST(MIN_ACTIVE_ROWVERSION() AS varbinary(8)) AS [Value]")
            .ToListAsync(ct))[0]);

    /// <summary>Events after <paramref name="after"/> and below <paramref name="bound"/> the client may see.</summary>
    public async Task<List<LicensedEvent>> EventsAsync(
        Guid clientId, long after, long bound, int take, CancellationToken ct)
    {
        var families = await FamilyIdsAsync(clientId, ct);
        var ids = families.ToList();
        var from = Version(after);
        var to = Version(bound);
        return await Allowed(db.LicensedEvents
                .FromSql($"SELECT * FROM [LicensedEvents] WHERE [Version] > {from} AND [Version] < {to}")
                .AsNoTracking(), families, ids)
            .OrderBy(e => e.Version).Take(take).ToListAsync(ct);
    }

    private IQueryable<LicensedEvent> Allowed(IQueryable<LicensedEvent> events, HashSet<Guid> families, List<Guid> ids)
    {
        var towers = Visible(families).Select(d => d.Id);
        // Also then: a time when the tower was a residence, or in someone else's family, stays private.
        return events.Where(e => e.WasPublic && e.FamilyId != null && ids.Contains(e.FamilyId.Value)
            && towers.Contains(e.DeviceId));
    }

    public async Task<bool> MayStillSeeAsync(Guid clientId, Guid eventId, CancellationToken ct)
    {
        var families = await FamilyIdsAsync(clientId, ct);
        return await Allowed(db.LicensedEvents.AsNoTracking().Where(e => e.Id == eventId), families,
            families.ToList()).AnyAsync(ct);
    }

    public async Task<List<LicensedEventDto>> DescribeAsync(IReadOnlyList<LicensedEvent> events, CancellationToken ct)
    {
        var ids = events.Select(e => e.DeviceId).Distinct().ToList();
        var towers = await db.Devices.AsNoTracking().Where(d => ids.Contains(d.Id))
            .Select(d => new { d.Id, d.Name, d.FamilyId, FamilyName = d.Family != null ? d.Family.Name : null })
            .ToDictionaryAsync(d => d.Id, ct);
        return events.Select(e =>
        {
            var tower = towers[e.DeviceId];
            var ended = e.Type == LicensedEvent.Ended;
            return new LicensedEventDto(e.Id, ended ? "alarm.ended" : "alarm.started",
                ReportedState.AsUtc(e.RecordedAt), e.DeviceId, tower.Name,
                e.FamilyId is { } family && family == tower.FamilyId
                    ? new LicensedFamilyDto(family, tower.FamilyName!)
                    : null,
                new LicensedAlarmDto(e.IncidentId, Kind(e.AlarmKind), Reality(e.AlarmKind, e.Reality), Cause(e.Cause),
                    ReportedState.AsUtc(e.StartedAt), e.StartedByTowerClock,
                    e.EndedAt is { } at ? ReportedState.AsUtc(at) : null,
                    ended ? e.EndedByReport ? "report" : "event" : null, e.Verified));
        }).ToList();
    }

    private static string Kind(byte kind) => (TowerAlarmKind)kind switch
    {
        TowerAlarmKind.Water => "water",
        TowerAlarmKind.Upstream => "upstream",
        TowerAlarmKind.Fire => "fire",
        TowerAlarmKind.Tornado => "tornado",
        TowerAlarmKind.Storm => "storm",
        TowerAlarmKind.Shooter => "shooter",
        TowerAlarmKind.Drill => "drill",
        _ => "unknown"
    };

    private static string Reality(byte kind, byte reality) =>
        TowerIngestService.IsDrill(kind, reality) ? "drill"
        : reality == (byte)TowerReality.Real ? "real"
        : "unknown";

    private static string Cause(byte cause) => (TowerCause)cause switch
    {
        TowerCause.WaterSensor => "waterSensor",
        TowerCause.Relay => "relayed",
        TowerCause.Phone => "phone",
        TowerCause.Cloud => "cloud",
        TowerCause.Timer => "timer",
        TowerCause.Restart => "restart",
        _ => "unknown"
    };
}
