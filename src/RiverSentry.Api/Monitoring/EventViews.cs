using System.Data.SqlTypes;
using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using RiverSentry.Api.Services;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Contracts.Ingest;
using RiverSentry.Domain;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;
using RiverSentry.Infrastructure.Data;
using RiverSentry.Infrastructure.Ingest;

namespace RiverSentry.Api.Monitoring;

public static class EventKinds
{
    public const string Alarm = "alarm";
    public const string Drill = "drill";
    public const string ArmDisarm = "armDisarm";
    public const string Remote = "remote";
    public const string Command = "command";
    public const string Restart = "restart";
    public const string Fault = "fault";
    public const string Connection = "connection";
    public const string Maintenance = "maintenance";
    public const string Key = "key";
    public const string Other = "other";

    public static readonly string[] All =
        [Alarm, Drill, ArmDisarm, Remote, Command, Restart, Fault, Connection, Maintenance, Key, Other];
}

/// <param name="Towers">The towers asked about, already cut down to those the caller may see.</param>
public sealed record EventQuery(
    IReadOnlyList<Guid> Towers, IReadOnlySet<string> Kinds, DateTime? From, DateTime? To);

/// <summary>
/// Everything that happened to towers, newest first, from every place it is kept. Towers the caller sees only
/// as the public does give their alarms, drills and maintenance work, as the public pages do, and no more.
/// </summary>
public sealed class EventViews(RiverSentryDbContext db)
{
    public async Task<(List<TowerHistoryEventDto> Events, bool More)> ReadAsync(
        TowerVisibility see, EventQuery query, int skip, int take, CancellationToken ct)
    {
        // Each source gives its newest skip+take+1: enough to merge into any page up to this one.
        var need = skip + take + 1;
        var devices = await db.Devices.AsNoTracking()
            .Select(d => new { d.Id, d.Name, d.FamilyId, FamilyName = d.Family != null ? d.Family.Name : null, d.MacAddress })
            .ToListAsync(ct);
        var byId = devices.ToDictionary(d => d.Id);
        var all = query.Towers.Where(see.Sees).ToList();
        var mine = all.Where(see.Mine).ToList();
        bool Wants(params string[] kinds) => kinds.Any(query.Kinds.Contains);
        var from = query.From ?? DateTime.MinValue;
        var to = query.To ?? DateTime.MaxValue;

        var found = new List<TowerHistoryEventDto>();
        TowerHistoryEventDto Make(
            string id, Guid tower, DateTime at, string kind, string what, string? detail, DateTime? received = null,
            bool receipt = false, Guid? incident = null, string? number = null, bool? verified = null,
            bool review = false) =>
            new(id, ReportedState.AsUtc(at), receipt, received is { } r ? ReportedState.AsUtc(r) : null, kind, what,
                detail, tower, byId[tower].Name, byId[tower].FamilyName, incident, number, verified, review);

        string SenderName(Guid at, long node)
        {
            var family = byId[at].FamilyId;
            var senders = devices.Where(d => d.FamilyId == family && TowerNodeId.FromMac(d.MacAddress) == (uint)node)
                .ToList();
            return senders.Count == 1 && see.Sees(senders[0].Id) ? senders[0].Name : "another tower";
        }

        // What towers recorded themselves.
        var types = new List<byte>();
        if (Wants(EventKinds.Alarm, EventKinds.Drill)) types.AddRange([1, 2]);
        if (Wants(EventKinds.ArmDisarm)) types.AddRange([3, 4]);
        if (Wants(EventKinds.Command)) types.AddRange([5, 6]);
        if (Wants(EventKinds.Restart)) types.Add(7);
        if (Wants(EventKinds.Fault)) types.Add(8);
        if (types.Count > 0 || Wants(EventKinds.Other))
        {
            var records = db.TowerEvents.AsNoTracking().Where(e => all.Contains(e.DeviceId)
                && (e.Type == 1 || e.Type == 2 || mine.Contains(e.DeviceId))
                && (e.OccurredAt ?? e.ReceivedAt) >= from && (e.OccurredAt ?? e.ReceivedAt) <= to);
            var other = Wants(EventKinds.Other);
            records = records.Where(e => types.Contains(e.Type) || other && (e.Type == 0 || e.Type > 8));
            // Drills and real alarms are told apart in the query, so that a page of one is not eaten by the other.
            if (!query.Kinds.Contains(EventKinds.Drill))
                records = records.Where(e => e.Type > 2 || e.AlarmKind != 7 && e.Reality != 2);
            if (!query.Kinds.Contains(EventKinds.Alarm))
                records = records.Where(e => e.Type > 2 || e.AlarmKind == 7 || e.Reality == 2);

            var rows = await records.OrderByDescending(e => e.OccurredAt ?? e.ReceivedAt).ThenByDescending(e => e.Id)
                .Take(need).ToListAsync(ct);

            var origins = rows.Where(e => e.IncidentNode != 0).Select(e => e.IncidentNode).Distinct().ToList();
            var incidents = (await db.Incidents.AsNoTracking().Where(i => origins.Contains(i.OriginNode))
                    .Select(i => new { i.Id, i.ScopeId, i.OriginNode, i.OriginSequence }).ToListAsync(ct))
                .ToDictionary(i => (i.ScopeId, i.OriginNode, i.OriginSequence), i => i.Id);

            foreach (var e in rows)
            {
                var type = (TowerEventType)e.Type;
                var alarm = type is TowerEventType.AlarmOn or TowerEventType.AlarmOff;
                var drill = alarm && TowerIngestService.IsDrill(e.AlarmKind, e.Reality);
                var kind = type switch
                {
                    TowerEventType.AlarmOn or TowerEventType.AlarmOff => drill ? EventKinds.Drill : EventKinds.Alarm,
                    TowerEventType.Arm or TowerEventType.Disarm => EventKinds.ArmDisarm,
                    TowerEventType.CommandReceived or TowerEventType.CommandRefused => EventKinds.Command,
                    TowerEventType.Restart => EventKinds.Restart,
                    TowerEventType.Fault => EventKinds.Fault,
                    _ => EventKinds.Other
                };
                var title = alarm ? LiveViews.Title((TowerAlarmKind)e.AlarmKind, drill) : null;
                var what = type switch
                {
                    TowerEventType.AlarmOn => $"{title} started",
                    TowerEventType.AlarmOff => $"{title} cleared",
                    TowerEventType.Arm => "Armed",
                    TowerEventType.Disarm => "Disarmed",
                    TowerEventType.CommandReceived => "Command received",
                    TowerEventType.CommandRefused => "Command refused",
                    TowerEventType.Restart => "Restarted",
                    TowerEventType.Fault => "Fault recorded by the tower",
                    _ => "Unrecognised event"
                };
                var cause = type != TowerEventType.AlarmOn ? null : (TowerCause)e.Cause switch
                {
                    TowerCause.WaterSensor => "Water detected at this tower",
                    TowerCause.Relay => (e.ReceivedFromNode == 0
                            ? "Set off by another tower (which one is not reported)"
                            : $"Set off by {SenderName(e.DeviceId, e.ReceivedFromNode)}")
                        + (e.Hops > 0 ? $" ({e.Hops} {(e.Hops == 1 ? "step" : "steps")} along the chain)" : ""),
                    TowerCause.Phone => "Started from a phone",
                    TowerCause.Cloud => "Started from River Sentry",
                    TowerCause.Timer => "Started by a timer",
                    TowerCause.Restart => "Resumed after a restart",
                    _ => "Cause not known"
                };
                var scope = byId[e.DeviceId].FamilyId ?? e.DeviceId;
                Guid? incident = e.IncidentNode != 0
                    && incidents.TryGetValue((scope, e.IncidentNode, e.IncidentSequence), out var found_) ? found_ : null;
                var told = see.Told(e.DeviceId);
                found.Add(Make($"t{e.Id:N}", e.DeviceId, e.OccurredAt ?? e.ReceivedAt, kind, what, cause,
                    e.ReceivedAt, e.OccurredAt is null, incident,
                    e.IncidentNode == 0 ? null : $"{TowerNodeId.Text((uint)e.IncidentNode)}-{e.IncidentSequence}",
                    told ? e.Verification == ReportTrust.Verified : null, told && e.NeedsReview));
            }
        }

        // Alarms that ended without a "cleared" record: a later report said the tower was no longer alarming.
        if (Wants(EventKinds.Alarm, EventKinds.Drill))
        {
            var parts = db.IncidentTowers.AsNoTracking().Include(p => p.Incident)
                .Where(p => all.Contains(p.DeviceId) && p.EndedByReportAt != null
                    && p.EndedByReportAt >= from && p.EndedByReportAt <= to);
            if (!query.Kinds.Contains(EventKinds.Drill)) parts = parts.Where(p => p.AlarmKind != 7 && p.Reality != 2);
            if (!query.Kinds.Contains(EventKinds.Alarm)) parts = parts.Where(p => p.AlarmKind == 7 || p.Reality == 2);
            foreach (var p in await parts.OrderByDescending(p => p.EndedByReportAt).ThenByDescending(p => p.Id).Take(need).ToListAsync(ct))
            {
                var drill = TowerIngestService.IsDrill(p.AlarmKind, p.Reality);
                found.Add(Make($"e{p.Id:N}", p.DeviceId, p.EndedByReportAt!.Value,
                    drill ? EventKinds.Drill : EventKinds.Alarm,
                    $"{LiveViews.Title((TowerAlarmKind)p.AlarmKind, drill)} ended",
                    "No clear record arrived: a later report says the tower is not alarming",
                    incident: p.IncidentId,
                    number: $"{TowerNodeId.Text((uint)p.Incident.OriginNode)}-{p.Incident.OriginSequence}",
                    verified: see.Told(p.DeviceId) ? p.Verified : null));
            }
        }

        // Alarms of towers that do not upload records.
        if (Wants(EventKinds.Alarm))
        {
            var started = await db.AlertEvents.AsNoTracking()
                .Where(a => all.Contains(a.DeviceId) && a.TriggeredAt >= from && a.TriggeredAt <= to)
                .OrderByDescending(a => a.TriggeredAt).ThenByDescending(a => a.Id).Take(need).ToListAsync(ct);
            found.AddRange(started.Select(a => Make($"a{a.Id:N}", a.DeviceId, a.TriggeredAt, EventKinds.Alarm,
                $"{Alert(a.AlarmType)} started", a.Description)));
            var ended = await db.AlertEvents.AsNoTracking()
                .Where(a => all.Contains(a.DeviceId) && a.ResolvedAt != null && a.ResolvedAt >= from && a.ResolvedAt <= to)
                .OrderByDescending(a => a.ResolvedAt).ThenByDescending(a => a.Id).Take(need).ToListAsync(ct);
            found.AddRange(ended.Select(a => Make($"r{a.Id:N}", a.DeviceId, a.ResolvedAt!.Value, EventKinds.Alarm,
                $"{Alert(a.AlarmType)} cleared", null)));
        }

        // What the cloud noticed.
        // Disable, enable and remote silence: for those who know the tower, not the public.
        if (Wants(EventKinds.Remote))
        {
            var rows = await db.RemoteEvents.AsNoTracking()
                .Where(e => mine.Contains(e.DeviceId) && e.At >= from && e.At <= to)
                .OrderByDescending(e => e.At).ThenByDescending(e => e.Id).Take(need).ToListAsync(ct);
            found.AddRange(rows.Select(e => Make($"x{e.Id:N}", e.DeviceId, e.At, EventKinds.Remote, e.What, e.Detail)));
        }

        if (Wants(EventKinds.Connection, EventKinds.Fault))
        {
            var noticed = db.TowerHistory.AsNoTracking()
                .Where(h => mine.Contains(h.DeviceId) && h.At >= from && h.At <= to);
            if (!query.Kinds.Contains(EventKinds.Connection))
                noticed = noticed.Where(h => h.Kind != TowerHistoryKind.Offline && h.Kind != TowerHistoryKind.Online);
            if (!query.Kinds.Contains(EventKinds.Fault))
                noticed = noticed.Where(h => h.Kind != TowerHistoryKind.FaultRaised && h.Kind != TowerHistoryKind.FaultCleared);
            foreach (var h in await noticed.OrderByDescending(h => h.At).ThenByDescending(h => h.Id).Take(need).ToListAsync(ct))
            {
                var (kind, what, detail) = h.Kind switch
                {
                    TowerHistoryKind.Offline => (EventKinds.Connection, "Stopped being heard from",
                        "Nothing for longer than a report stays current. The tower may still be working."),
                    TowerHistoryKind.Online => (EventKinds.Connection, "Heard from again", (string?)null),
                    TowerHistoryKind.FaultRaised => (EventKinds.Fault, "Health fault reported", FaultNames(h.FaultMask)),
                    _ => (EventKinds.Fault, "Health faults no longer reported", FaultNames(h.FaultMask))
                };
                found.Add(Make($"h{h.Id:N}", h.DeviceId, h.At, kind, what, detail));
            }
        }

        if (Wants(EventKinds.Maintenance))
        {
            var rows = await db.MaintenanceRecords.AsNoTracking()
                .Where(m => all.Contains(m.DeviceId) && m.PerformedAt >= from && m.PerformedAt <= to)
                .OrderByDescending(m => m.PerformedAt).ThenByDescending(m => m.Id).Take(need).ToListAsync(ct);
            found.AddRange(rows.Select(m => Make($"m{m.Id:N}", m.DeviceId, m.PerformedAt, EventKinds.Maintenance,
                Service(m.ServiceType),
                // Who did it and the notes are for those with access to the tower.
                see.Mine(m.DeviceId)
                    ? Join(m.PerformedBy is null ? null : $"By {m.PerformedBy}", m.Notes)
                    : null)));
        }

        if (see.Staff && Wants(EventKinds.Key))
        {
            var keys = db.TowerIdentityKeys.AsNoTracking().Where(k => all.Contains(k.DeviceId));
            var registered = await keys.Where(k => k.RegisteredAt >= from && k.RegisteredAt <= to)
                .OrderByDescending(k => k.RegisteredAt).ThenByDescending(k => k.Id).Take(need).ToListAsync(ct);
            var revoked = await keys.Where(k => k.RevokedAt != null && k.RevokedAt >= from && k.RevokedAt <= to)
                .OrderByDescending(k => k.RevokedAt).ThenByDescending(k => k.Id).Take(need).ToListAsync(ct);
            var people = registered.Select(k => k.RegisteredByUserId).Concat(revoked.Select(k => k.RevokedByUserId))
                .OfType<Guid>().Distinct().ToList();
            var names = await db.Users.AsNoTracking().Where(u => people.Contains(u.Id))
                .ToDictionaryAsync(u => u.Id, u => u.DisplayName ?? u.Email, ct);
            string? By(Guid? user) => user is { } id && names.TryGetValue(id, out var name) ? $"By {name}" : null;

            found.AddRange(registered.Select(k => Make($"k{k.Id:N}", k.DeviceId, k.RegisteredAt, EventKinds.Key,
                k.ReplacedKeyId is null ? "Tower registered" : "Tower key replaced",
                Join($"Key {Convert.ToHexString(k.KeyId)}", By(k.RegisteredByUserId)))));
            found.AddRange(revoked.Select(k => Make($"v{k.Id:N}", k.DeviceId, k.RevokedAt!.Value, EventKinds.Key,
                "Tower key revoked",
                Join($"Key {Convert.ToHexString(k.KeyId)}", By(k.RevokedByUserId), k.RevokedReason))));
        }

        // Within one moment in the order the database uses, so that pages neither repeat nor lose a line.
        var ordered = found.OrderByDescending(e => e.At)
            .ThenByDescending(e => new SqlGuid(Guid.ParseExact(e.Id[1..], "N")))
            .ThenByDescending(e => e.Id[0]).ToList();
        return (ordered.Skip(skip).Take(take).ToList(), ordered.Count > skip + take);
    }

    private static string? Join(params string?[] parts) =>
        string.Join(". ", parts.Where(p => !string.IsNullOrWhiteSpace(p))) is { Length: > 0 } text ? text : null;

    private static string Alert(AlarmType type) => type == AlarmType.HighWaterAlarm ? "High water alarm" : "Flood warning";

    private static string Service(ServiceType type) => type switch
    {
        ServiceType.FirmwareUpdate => "Maintenance: firmware update",
        ServiceType.BatteryReplacement => "Maintenance: battery replacement",
        ServiceType.SensorCalibration => "Maintenance: sensor calibration",
        _ => $"Maintenance: {type.ToString().ToLowerInvariant()}"
    };

    public static string FaultNames(long mask) => string.Join(", ",
        TowerChecks.All.Where((_, bit) => (mask & (1L << bit)) != 0).Select(c => c.Label));

    /// <summary>For spreadsheets: a cell a person typed never starts a formula.</summary>
    public static string Csv(IEnumerable<TowerHistoryEventDto> events, bool truncated)
    {
        static string Cell(string? value)
        {
            var text = value ?? "";
            if (text.Length > 0 && text[0] is '=' or '+' or '-' or '@' or '\t' or '\r') text = "'" + text;
            return '"' + text.Replace("\"", "\"\"") + '"';
        }

        var csv = new StringBuilder("Time (UTC),Time source,Received (UTC),Type,Event,Detail,Tower,Family,Incident,Verified\r\n");
        static string Time(DateTime? at) => at?.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) ?? "";
        foreach (var e in events)
            csv.AppendJoin(',', Cell(Time(e.At)), Cell(e.TimeIsReceipt ? "received by River Sentry" : "when it happened"),
                Cell(Time(e.ReceivedAt)), Cell(e.Kind), Cell(e.What), Cell(e.Detail), Cell(e.TowerName),
                Cell(e.FamilyName), Cell(e.IncidentNumber),
                Cell(e.Verified switch { true => "yes", false => "no", null => "" })).Append("\r\n");
        if (truncated)
            csv.Append(Cell("NOT COMPLETE: more events match. Narrow the dates and export again.")).Append("\r\n");
        return csv.ToString();
    }
}
