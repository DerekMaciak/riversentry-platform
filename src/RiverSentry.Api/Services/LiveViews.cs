using RiverSentry.Api.Demo;
using RiverSentry.Api.FollowLists;
using Microsoft.EntityFrameworkCore;
using RiverSentry.Api.Security;
using RiverSentry.Application.Interfaces;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Contracts.Ingest;
using RiverSentry.Domain;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;
using RiverSentry.Infrastructure.Data;
using RiverSentry.Infrastructure.Ingest;

namespace RiverSentry.Api.Services;

/// <summary>
/// Turns what towers uploaded into what may be said about it. <c>access</c> null is the public: public towers
/// only, and nothing about phones, health or receipts.
/// </summary>
public sealed class LiveViews(RiverSentryDbContext db, PublicListing listing)
{
    private static readonly TimeSpan RecentlyEnded = TimeSpan.FromDays(7);

    private sealed record Tower(
        Guid Id, string Name, Guid? FamilyId, string? FamilyName, string Mac, bool Public, bool Simulated,
        DateTime? LastIngestAt, bool Reports)
    {
        public uint? Node => TowerNodeId.FromMac(Mac);
        public byte RemoteDisable { get; init; }
        public DateTime? RemoteDisabledUntil { get; init; }

        public bool Disabled => RemoteDisable == 2 || RemoteDisable == 1
            && RemoteDisabledUntil is { } until && ReportedState.AsUtc(until) > DateTime.UtcNow;
    }

    private async Task<List<Tower>> TowersAsync(CancellationToken ct)
    {
        var listed = (await db.Devices.Where(listing.Listed).Select(d => d.Id).ToListAsync(ct)).ToHashSet();
        var towers = await db.Devices.AsNoTracking()
            .Select(d => new Tower(d.Id, d.Name, d.FamilyId, d.Family != null ? d.Family.Name : null, d.MacAddress,
                false, d.IsSimulated, d.LastIngestAt, d.ProductType.ReportsState != false || d.LastIngestAt != null)
            {
                RemoteDisable = d.RemoteDisable,
                RemoteDisabledUntil = d.RemoteDisabledUntil
            })
            .ToListAsync(ct);
        return towers.Select(t => t with { Public = listed.Contains(t.Id) && !t.Simulated }).ToList();
    }

    /// <summary>
    /// Only River Sentry staff and those who manage a tower are told whether it was verified; never for a model
    /// that signs nothing.
    /// </summary>
    private static bool Told(EffectiveAccess? access, Tower t) => access is not null && t.Reports
        && (access.IsPlatformAdmin || access.IsPlatformTechnician
            || access.Devices.TryGetValue(t.Id, out var d) && d.Role >= AccessRole.Administrator);

    private static bool Sees(EffectiveAccess? access, Tower t) =>
        access is null ? t.Public : access.IsPlatformAdmin || access.Devices.ContainsKey(t.Id);

    public async Task<LiveDto> LiveAsync(EffectiveAccess? access, CancellationToken ct)
    {
        var towers = await TowersAsync(ct);
        var seen = towers.Where(t => Sees(access, t)).ToList();
        var ids = seen.Select(t => t.Id).ToHashSet();

        var since = DateTime.UtcNow - RecentlyEnded;
        var incidents = await IncidentsAsync(
            db.Incidents.Where(i => i.Towers.Any(t => t.IsActive) || i.UpdatedAt >= since), towers, ids, access, ct);

        var reported = seen.Where(t => t.LastIngestAt != null).Select(t => t.Id).ToList();
        var latest = await ReportTrust.LatestAsync(db, reported, ct);
        var flags = seen.Where(t => t.LastIngestAt != null || t.Simulated || t.Disabled)
            .Select(t => Flags(t, latest.GetValueOrDefault(t.Id)?.Shown, access is not null, Told(access, t)))
            .ToList();

        return new LiveDto(DateTime.UtcNow, incidents, flags);
    }

    public async Task<ActiveAlarmsDto> AlarmsAsync(EffectiveAccess access, CancellationToken ct)
    {
        // An alarm is shown as one however old the report, disabled or not: the stored state is enough.
        var sounding = await db.Devices.AsNoTracking()
            .Where(d => d.State == DeviceState.AlarmWater || d.State == DeviceState.AlarmUpstream
                || d.State == DeviceState.AlarmSilent || d.State == DeviceState.AlarmDrill)
            .Select(d => new { d.Id, d.Name, d.State })
            .ToListAsync(ct);

        var incidents = await db.Incidents.Where(i => i.Towers.Any(t => t.IsActive)).Select(i => i.Id).AnyAsync(ct)
            ? await IncidentsForAsync(db.Incidents.Where(i => i.Towers.Any(t => t.IsActive)),
                access.Devices.Keys.ToHashSet(), access, ct)
            : [];

        var listed = sounding.Select(d => d.Id).Concat(incidents.SelectMany(i => i.Towers.Select(t => t.TowerId))).ToList();
        var guards = listed.Count == 0 ? [] : (await db.Devices.AsNoTracking()
            .Where(d => listed.Contains(d.Id) && d.ProductType.Code == DemoData.RiverGuardType)
            .Select(d => d.Id)
            .ToListAsync(ct)).ToHashSet();

        return new ActiveAlarmsDto(
            sounding.Where(d => access.Devices.ContainsKey(d.Id))
                .Select(d => new AlarmTowerDto(d.Id, d.Name, d.State, guards.Contains(d.Id))).ToList(),
            incidents.Where(i => i.Active)
                .Select(i => new ActiveIncidentDto(i.Title, i.Drill,
                    i.Towers.Where(t => t.Active).Select(t => new ActiveIncidentTowerDto(t.TowerId, t.Name, guards.Contains(t.TowerId))).ToList()))
                .ToList());
    }

    public async Task<TowerLiveDto?> TowerAsync(Guid id, EffectiveAccess access, CancellationToken ct)
    {
        var towers = await TowersAsync(ct);
        var tower = towers.FirstOrDefault(t => t.Id == id);
        if (tower is null) return null;
        var names = towers.ToDictionary(t => t.Id, t => t.Name);
        var latest = (await ReportTrust.LatestAsync(db, [id], ct)).GetValueOrDefault(id);
        var report = latest?.Shown;
        string? Name(Guid gateway) => gateway == id ? "its own connection"
            : access.IsPlatformAdmin || access.Devices.ContainsKey(gateway) ? names.GetValueOrDefault(gateway) : "another tower";

        var told = Told(access, tower);
        TowerHealthDto? health = null;
        if (report is not null)
        {
            var fresh = ReportedState.IsFresh(report.MeasuredAt);
            health = new TowerHealthDto(
                ReportedState.AsUtc(report.MeasuredAt), fresh, StateWord((TowerState)report.State), Overall(report),
                Checks(report), report.BatteryVolts, report.DcVolts,
                report.WaterInputs is { } w ? (w & 1) != 0 : null, report.WaterInputs is { } x ? (x & 2) != 0 : null,
                report.FullTestAgeMinutes, FirmwareText(report.FirmwareVersion), Name(report.GatewayDeviceId),
                told ? ReportTrust.IsTrusted(report) : null,
                told && latest!.Any is var newer && newer.Id != report.Id && newer.MeasuredAt > report.MeasuredAt
                    && !ReportTrust.IsTrusted(newer)
                    ? new UnverifiedReportDto(ReportedState.AsUtc(newer.MeasuredAt),
                        StateWord((TowerState)newer.State), Name(newer.GatewayDeviceId))
                    : null);
        }

        var log = await db.TowerLogs.AsNoTracking().Where(l => l.DeviceId == id)
            .OrderByDescending(l => l.UpdatedAt).FirstOrDefaultAsync(ct);
        var cloud = log is null ? null : new TowerCloudDto(log.SavedUpTo, log.Newest, log.LostCount, log.ReusedCount,
            ReportedState.AsUtc(log.UpdatedAt), Name(log.GatewayDeviceId));

        var stored = log is null ? [] : await db.TowerEvents.AsNoTracking()
            .Where(e => e.DeviceId == id && e.LogId == log.LogId)
            .OrderByDescending(e => e.Sequence).Take(50)
            .ToListAsync(ct);
        var events = stored.Select(e => new TowerLogEntryDto(
            e.Sequence, EventWord((TowerEventType)e.Type), EventDetail(e),
            e.OccurredAt is { } at ? ReportedState.AsUtc(at) : null, ReportedState.AsUtc(e.ReceivedAt),
            Name(e.GatewayDeviceId),
            told ? e.Verification == ReportTrust.Verified : null, told && e.NeedsReview)).ToList();

        var seen = towers.Where(t => Sees(access, t)).Select(t => t.Id).ToHashSet();
        var incidents = await IncidentsAsync(db.Incidents.Where(i => i.Towers.Any(t => t.DeviceId == id)),
            towers, seen, access, ct, 20);

        return new TowerLiveDto(Flags(tower, report, true, told), health, cloud, events, incidents);
    }

    /// <summary>Incidents as the caller is told them, for the towers in <paramref name="visible"/> only.</summary>
    public async Task<IReadOnlyList<IncidentDto>> IncidentsForAsync(
        IQueryable<Incident> query, IReadOnlySet<Guid> visible, EffectiveAccess? access, CancellationToken ct,
        int take = 100) =>
        await IncidentsAsync(query, await TowersAsync(ct), visible.ToHashSet(), access, ct, take);

    private static TowerFlagsDto Flags(Tower tower, TowerReport? report, bool signedIn, bool told)
    {
        const long waterChecks = (1 << 4) | (1 << 5);
        var fresh = report is not null && ReportedState.IsFresh(report.MeasuredAt);
        return new TowerFlagsDto(tower.Id, tower.Simulated,
            fresh && report!.State == (byte)TowerState.Disarmed,
            report is not null && (report.FaultMask & waterChecks) != 0,
            signedIn ? (report is null ? "unknown" : Overall(report)) : null,
            report is null ? null : ReportedState.AsUtc(report.MeasuredAt),
            told ? report is not null && ReportTrust.IsTrusted(report) : null,
            tower.Disabled,
            tower.Disabled && tower.RemoteDisabledUntil is { } until ? ReportedState.AsUtc(until) : null);
    }

    /// <summary>The tower's own verdict, never read as better than its masks, and unknown once old.</summary>
    public static string Overall(TowerReport r)
    {
        if (r.HealthFormat != 1 || !ReportedState.IsFresh(r.MeasuredAt)) return "unknown";
        if (r.FaultMask != 0 || r.HealthOverall is 3 or 4) return r.HealthOverall == 3 ? "warning" : "fault";
        return r.HealthOverall == 1 && r.UnknownMask == 0 && r.PassMask != 0 ? "ok" : "incomplete";
    }

    public static List<HealthCheckDto> Checks(TowerReport r)
    {
        if (r.HealthFormat != 1) return [];
        var fresh = ReportedState.IsFresh(r.MeasuredAt);
        return TowerChecks.All.Select((check, bit) =>
        {
            var mask = 1L << bit;
            var fault = (r.FaultMask & mask) != 0;
            // A fault stays on screen when the report is old; a pass does not.
            var status = fault ? "fault"
                : (r.UnknownMask & mask) != 0 ? "unchecked"
                : (r.PassMask & mask) != 0 ? (fresh ? "ok" : "unchecked")
                : "notMeasurable";
            var cause = !fault ? null
                : ((r.FirmwareMask & mask) != 0, (r.ConfigMask & mask) != 0) switch
                {
                    (true, false) => "firmware",
                    (false, true) => "set-up",
                    (true, true) => "cause not determined",
                    _ => bit == 1 ? "site power" : "hardware"
                };
            return new HealthCheckDto(check.Name, check.Label, status, cause);
        }).ToList();
    }

    private async Task<List<IncidentDto>> IncidentsAsync(
        IQueryable<Incident> query, List<Tower> towers, HashSet<Guid> visible, EffectiveAccess? access,
        CancellationToken ct, int take = 100)
    {
        // Someone who may see every tower needs no filter, and hundreds of ids make a slow query.
        var everything = towers.All(t => visible.Contains(t.Id));
        var seen = query.AsNoTracking().Include(i => i.Towers)
            .Where(i => i.Towers.Any(t => everything || visible.Contains(t.DeviceId)));
        // Real ones are read on their own, so that a simulation can never push one off the list.
        var demo = DemoPlan.Families.Select(f => f.Id).ToList();
        async Task<List<Incident>> Newest(IQueryable<Incident> of) => await of
            .OrderByDescending(i => i.Towers.Any(t => t.IsActive)).ThenByDescending(i => i.StartedAt)
            .Take(take).ToListAsync(ct);
        var rows = await Newest(seen.Where(i => !demo.Contains(i.ScopeId)));
        rows.AddRange(await Newest(seen.Where(i => demo.Contains(i.ScopeId))));
        if (rows.Count == 0) return [];
        var byId = towers.ToDictionary(t => t.Id);

        var phoneTowers = access is null ? [] : visible
            .Where(id => access.IsPlatformAdmin
                || access.Devices.TryGetValue(id, out var d) && d.Role >= AccessRole.Administrator)
            .ToHashSet();
        var involved = rows.SelectMany(i => i.Towers).Where(t => t.PhoneSession != 0 && phoneTowers.Contains(t.DeviceId))
            .Select(t => t.DeviceId).Distinct().ToList();
        var phones = involved.Count == 0 ? [] : await db.TowerPhones.AsNoTracking()
            .Where(p => involved.Contains(p.DeviceId)).ToListAsync(ct);

        var scopes = rows.Select(i => i.ScopeId).Distinct().ToList();
        var follows = access is null ? [] : await db.FollowEntries.AsNoTracking()
            .Where(e => scopes.Contains(e.FamilyId)).ToListAsync(ct);

        // Names, pictures and model names for the towers of any "why is it sounding" answer.
        var named = follows.Count == 0 ? [] : await db.Devices.AsNoTracking().Include(d => d.ProductType)
            .Where(d => scopes.Contains(d.FamilyId ?? d.Id)
                || follows.Select(f => f.SourceDeviceId).Contains(d.Id)).ToListAsync(ct);
        var models = named.ToDictionary(d => d.Id, d => FollowRules.Model(d.ProductType));
        // The list's label is cut to what a tower can show; people are told the whole name.
        string SourceName(FollowEntry entry) =>
            named.FirstOrDefault(d => d.Id == entry.SourceDeviceId)?.Name ?? entry.Label;

        var result = new List<IncidentDto>();
        foreach (var incident in rows)
        {
            var family = towers.Where(t => (t.FamilyId ?? t.Id) == incident.ScopeId).ToList();
            var origins = family.Where(t => t.Node == (uint)incident.OriginNode).ToList();
            var origin = origins.Count == 1 ? origins[0] : null;
            var originName = origin is not null && visible.Contains(origin.Id) ? origin.Name : "another tower";
            string SenderName(long node)
            {
                var found = family.Where(t => t.Node == (uint)node).ToList();
                return found.Count == 1 && visible.Contains(found[0].Id) ? found[0].Name : "another tower";
            }

            var parts = incident.Towers.Where(p => visible.Contains(p.DeviceId) && byId.ContainsKey(p.DeviceId))
                .OrderBy(p => p.Hops).ThenBy(p => p.OnReceivedAt ?? p.OffReceivedAt)
                .Select(p =>
                {
                    var phone = phones.FirstOrDefault(x => x.DeviceId == p.DeviceId && x.LogId == p.LogId
                        && x.Session == p.PhoneSession);
                    var ended = p.IsActive ? null : p.EndedByReportAt ?? p.OffAt ?? p.OffReceivedAt;
                    var cause = p.OnSequence is null ? "Only the end has arrived from this tower"
                        : (TowerCause)p.Cause switch
                        {
                            TowerCause.WaterSensor => "Water detected at this tower",
                            TowerCause.Relay => p.ReceivedFromNode == 0
                                ? "Set off by another tower (which one is not reported)"
                                : $"Set off by {SenderName(p.ReceivedFromNode)}",
                            TowerCause.Phone => "Started from a phone",
                            TowerCause.Cloud => "Started from River Sentry",
                            TowerCause.Timer => "Started by a timer",
                            TowerCause.Restart => "Resumed after a restart",
                            _ => "Cause not known"
                        };
                    return new IncidentTowerDto(p.DeviceId, byId[p.DeviceId].Name, p.IsActive, cause, p.Hops,
                        Utc(p.OnAt), Utc(p.OnReceivedAt ?? p.OffReceivedAt)!.Value, Utc(ended),
                        p.EndedByReportAt is not null,
                        phone is null ? null : Phone(phone), Told(access, byId[p.DeviceId]) ? p.Verified : null);
                })
                .ToList();

            var first = incident.Towers.FirstOrDefault(p => p.DeviceId == origin?.Id && p.OnSequence != null);
            var any = incident.Towers.Where(p => p.OnSequence != null).ToList();
            var drill = any.Count > 0 && any.All(p => TowerIngestService.IsDrill(p.AlarmKind, p.Reality));
            var kind = (TowerAlarmKind)(first?.AlarmKind
                ?? any.Select(p => p.AlarmKind).FirstOrDefault(k => k != (byte)TowerAlarmKind.Upstream));
            var causeText = first is null ? "Cause not received yet (started at another tower)"
                : (TowerCause)first.Cause switch
                {
                    TowerCause.WaterSensor => $"Water detected at {originName}",
                    TowerCause.Phone => $"Started from a phone at {originName}",
                    TowerCause.Cloud => "Started from River Sentry",
                    TowerCause.Timer => $"Timer at {originName}",
                    _ => "Cause not known"
                };
            // Started by a tower of another family that this one follows. Told only to the family's own people.
            var followed = origins.Count == 0 && access is not null
                && (access.IsPlatformAdmin || access.IsPlatformTechnician || access.Families.ContainsKey(incident.ScopeId))
                    ? follows.FirstOrDefault(e => e.FamilyId == incident.ScopeId && e.Node == incident.OriginNode)
                    : null;
            if (followed is not null) causeText = $"Water at {SourceName(followed)}, a tower this family follows";
            if (drill) causeText = "Test or drill. " + causeText;

            var active = incident.Towers.Any(p => p.IsActive);
            var recorded = incident.Towers.Select(p => p.DeviceId).ToHashSet();
            result.Add(new IncidentDto(
                incident.Id, $"{TowerNodeId.Text((uint)incident.OriginNode)}-{incident.OriginSequence}",
                (DemoData.IsDemo(incident.ScopeId) ? DemoData.SimulationPrefix : "") + Title(kind, drill), drill, active, Utc(incident.StartedAt)!.Value,
                active || parts.Count == 0 ? null : parts.Max(p => p.EndedAt),
                family.FirstOrDefault()?.FamilyName, causeText,
                origin is not null && visible.Contains(origin.Id) ? origin.Id : null, parts,
                !active ? [] : family.Where(t => visible.Contains(t.Id) && !recorded.Contains(t.Id))
                    .Select(t => t.Name).OrderBy(n => n).ToList(),
                !incident.Towers.Any(p => byId.TryGetValue(p.DeviceId, out var t) && visible.Contains(t.Id)
                    && Told(access, t)) ? null
                    : incident.Towers.Any(p => (!active || p.IsActive) && p.Verified),
                followed is null ? null : Followed(followed, SourceName(followed), incident, family.Where(t => visible.Contains(t.Id)
                    && t.Reports), models)));
        }
        return result;
    }

    /// <summary>A tower is counted as sounding only when its own record says so.</summary>
    private static FollowedSourceDto Followed(
        FollowEntry source, string sourceName, Incident incident, IEnumerable<Tower> own,
        IReadOnlyDictionary<Guid, DeviceModelDto?> models)
    {
        var on = incident.Towers.Where(p => p.IsActive && p.OnSequence != null).Select(p => p.DeviceId).ToHashSet();
        var towers = own.OrderBy(t => t.Name).ToList();
        SoundingTowerDto Shown(Tower t) => new(t.Name, models.GetValueOrDefault(t.Id));
        return new FollowedSourceDto(sourceName, models.GetValueOrDefault(source.SourceDeviceId),
            towers.Where(t => on.Contains(t.Id)).Select(Shown).ToList(),
            towers.Where(t => !on.Contains(t.Id)).Select(Shown).ToList());
    }

    private static PhoneDto Phone(TowerPhone p)
    {
        static string? Text(string value) => value.Length == 0 ? null : value;
        var role = p.Role switch { 1 => "Technician", 2 => "Owner administrator", 3 => "Owner member", _ => "Role not reported" };
        return new PhoneDto(role, Text(p.Person), Text(p.Manufacturer), Text(p.Model), Text(p.Os), Text(p.AppVersion),
            Text(p.InstallId), p.BondId, Utc(p.PhoneTime), p.Latitude, p.Longitude,
            p.Verification == ReportTrust.Verified);
    }

    private static DateTime? Utc(DateTime? at) => at is { } value ? ReportedState.AsUtc(value) : null;

    public static string Title(TowerAlarmKind kind, bool drill) => drill ? "Drill" : kind switch
    {
        TowerAlarmKind.Fire => "Fire alarm",
        TowerAlarmKind.Tornado => "Tornado alarm",
        TowerAlarmKind.Storm => "Storm alarm",
        TowerAlarmKind.Shooter => "Active shooter alarm",
        TowerAlarmKind.Water or TowerAlarmKind.Upstream => "Flood alarm",
        _ => "Alarm"
    };

    private static string StateWord(TowerState state) => state switch
    {
        TowerState.Init => "Starting up",
        TowerState.Armed => "Armed",
        TowerState.Disarmed => "Disarmed",
        TowerState.AlarmWater => "Water alarm",
        TowerState.AlarmMessage or TowerState.AlarmUpstream => "Upstream alarm",
        TowerState.AlarmDrill => "Drill",
        TowerState.AlarmFire => "Fire alarm",
        TowerState.AlarmTornado => "Tornado alarm",
        TowerState.AlarmStorm => "Storm alarm",
        TowerState.AlarmShooter => "Active shooter alarm",
        _ => "Unknown"
    };

    public static string? FirmwareText(long v) => v == 0 ? null : $"{v >> 24}.{(v >> 16) & 0xFF}.{v & 0xFFFF}";

    private static string EventWord(TowerEventType type) => type switch
    {
        TowerEventType.AlarmOn => "Alarm started",
        TowerEventType.AlarmOff => "Alarm ended",
        TowerEventType.Arm => "Armed",
        TowerEventType.Disarm => "Disarmed",
        TowerEventType.CommandReceived => "Command received",
        TowerEventType.CommandRefused => "Command refused",
        TowerEventType.Restart => "Restarted",
        TowerEventType.Fault => "Fault",
        _ => "Unrecognised event"
    };

    private static string? EventDetail(TowerEvent e)
    {
        if ((TowerEventType)e.Type is not (TowerEventType.AlarmOn or TowerEventType.AlarmOff)) return null;
        var title = Title((TowerAlarmKind)e.AlarmKind, TowerIngestService.IsDrill(e.AlarmKind, e.Reality));
        return e.IncidentNode == 0 ? title : $"{title} {TowerNodeId.Text((uint)e.IncidentNode)}-{e.IncidentSequence}";
    }
}
