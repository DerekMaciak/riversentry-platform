using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using RiverSentry.Contracts.Ingest;
using RiverSentry.Domain;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Infrastructure.Ingest;

/// <param name="Changed">Something a screen shows may be different now.</param>
public sealed record IngestOutcome(IngestResponse Response, bool Changed);

/// <summary>
/// Stores what towers upload (docs/tower-ingest-api.md). Every rule is independent of the order of arrival:
/// the same records in any order, any number of times, through any gateway, leave the same result.
/// </summary>
public sealed class TowerIngestService(RiverSentryDbContext db, ILogger<TowerIngestService> logger)
{
    private static readonly TimeSpan OldestReport = TimeSpan.FromDays(30);
    private static readonly TimeSpan MergeReports = TimeSpan.FromHours(1);

    // The tower's row keeps history, so it is not rewritten for every heartbeat.
    private static readonly TimeSpan RowRefresh = TimeSpan.FromMinutes(5);

    public async Task<IngestOutcome> IngestAsync(Device gateway, IngestRequest request, CancellationToken ct)
    {
        var scope = await db.Devices.AsNoTracking()
            .Where(d => d.Id == gateway.Id || (gateway.FamilyId != null && d.FamilyId == gateway.FamilyId))
            // A test key must never be able to write a real tower's data, nor the other way round.
            .Where(d => d.IsSimulated == gateway.IsSimulated)
            .Select(d => new { d.Id, d.MacAddress })
            .ToListAsync(ct);
        var byNode = scope.Select(d => (d.Id, Node: TowerNodeId.FromMac(d.MacAddress)))
            .Where(d => d.Node is not null)
            .GroupBy(d => d.Node!.Value)
            .Where(g => g.Count() == 1) // two towers with one number: neither can be told apart
            .ToDictionary(g => g.Key, g => g.Single().Id);

        var receipts = new List<TowerReceipt>();
        var changed = false;
        foreach (var section in request.Sections)
        {
            if (!byNode.TryGetValue(section.NodeId, out var deviceId))
            {
                receipts.Add(Refused(section, ReceiptCode.UnknownTower));
                continue;
            }

            TowerReceipt? receipt = null;
            for (var attempt = 0; attempt < 4 && receipt is null; attempt++)
            {
                db.ChangeTracker.Clear();
                try
                {
                    (receipt, var sectionChanged) = await ApplyAsync(deviceId, gateway.Id, section, ct);
                    changed |= sectionChanged;
                }
                catch (DbUpdateException ex)
                {
                    // Usually another gateway saving the same records at the same moment: look again.
                    logger.LogInformation(ex, "Tower upload collided; trying again.");
                }
            }
            receipts.Add(receipt ?? Refused(section, ReceiptCode.TryAgain));
        }

        db.ChangeTracker.Clear();
        return new IngestOutcome(
            new IngestResponse((uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds(), receipts), changed);
    }

    private static TowerReceipt Refused(TowerSection section, ReceiptCode code) =>
        new(section.NodeId, section.LogId, 0, code, []);

    private async Task<(TowerReceipt, bool)> ApplyAsync(
        Guid deviceId, Guid gatewayId, TowerSection section, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var device = await db.Devices.Include(d => d.ProductType).SingleAsync(d => d.Id == deviceId, ct);
        long logId = section.LogId;
        var changed = false;

        var log = await db.TowerLogs.SingleOrDefaultAsync(l => l.DeviceId == deviceId && l.LogId == logId, ct);
        if (log is null)
        {
            log = new TowerLog { Id = Guid.CreateVersion7(), DeviceId = deviceId, LogId = logId };
            db.TowerLogs.Add(log);
        }

        // Events
        var bad = false;
        var records = new List<(TowerEventRecord Record, byte[] Bytes, string Fingerprint)>();
        foreach (var bytes in section.Events)
        {
            var record = TowerEventRecord.Decode(bytes);
            if (record is null || record.TowerId != section.NodeId || record.Sequence == 0)
            {
                bad = true;
                continue;
            }
            records.Add((record, bytes, Convert.ToHexString(SHA256.HashData(bytes.AsSpan(8, 41)))));
        }

        var numbers = records.Select(r => (long)r.Record.Sequence).Distinct().ToList();
        var held = (await db.TowerEvents.AsNoTracking()
                .Where(e => e.DeviceId == deviceId && e.LogId == logId && numbers.Contains(e.Sequence))
                .Select(e => new { e.Sequence, e.Fingerprint })
                .ToListAsync(ct))
            .Select(e => (e.Sequence, e.Fingerprint))
            .ToHashSet();
        var seen = held.Select(h => h.Sequence).ToHashSet();

        foreach (var (record, bytes, fingerprint) in records.OrderBy(r => r.Record.Sequence))
        {
            if (!held.Add((record.Sequence, fingerprint))) continue;
            if (!seen.Add(record.Sequence)) log.ReusedCount++;

            var stored = new TowerEvent
            {
                Id = Guid.CreateVersion7(), DeviceId = deviceId, LogId = logId, Sequence = record.Sequence,
                Fingerprint = fingerprint, Record = bytes, Type = (byte)record.Type,
                AlarmKind = (byte)record.AlarmKind, Cause = (byte)record.Cause, Reality = (byte)record.Reality,
                IncidentNode = record.IncidentTower, IncidentSequence = record.IncidentSequence,
                ReceivedFromNode = record.ReceivedFrom, Hops = record.Hops, PhoneSession = record.PhoneSession,
                OccurredAt = TowerClock(record.ClockQuality, record.TimeSeconds, now), ReceivedAt = now,
                GatewayDeviceId = gatewayId
            };
            db.TowerEvents.Add(stored);
            changed = true;
            await ApplyToIncidentAsync(device, section.NodeId, record, stored, ct);
        }

        foreach (var phone in section.Phones)
        {
            int session = phone.Session;
            if (db.TowerPhones.Local.Any(p => p.DeviceId == deviceId && p.LogId == logId && p.Session == session)
                || await db.TowerPhones.AnyAsync(p => p.DeviceId == deviceId && p.LogId == logId && p.Session == session, ct))
                continue;
            db.TowerPhones.Add(new TowerPhone
            {
                Id = Guid.CreateVersion7(), DeviceId = deviceId, LogId = logId, Session = session, Role = phone.Role,
                BondId = phone.BondId, PhoneTime = TowerClock(1, phone.PhoneTimeSeconds, now),
                Latitude = Degrees(phone.LatitudeE7, 90), Longitude = Degrees(phone.LongitudeE7, 180),
                InstallId = phone.InstallId, Manufacturer = phone.Manufacturer, Model = phone.Model, Os = phone.Os,
                AppVersion = phone.AppVersion, Person = phone.Person, ReceivedAt = now
            });
            changed = true;
        }

        // The receipt
        var highest = records.Count == 0 ? 0 : records.Max(r => (long)r.Record.Sequence);
        log.Newest = Math.Max(log.Newest, Math.Max(section.Newest, highest));
        var saved = new SortedSet<long>(await db.TowerEvents.AsNoTracking()
            .Where(e => e.DeviceId == deviceId && e.LogId == logId && e.Sequence > log.SavedUpTo)
            .Select(e => e.Sequence)
            .ToListAsync(ct));
        saved.UnionWith(records.Select(r => (long)r.Record.Sequence).Where(n => n > log.SavedUpTo));

        // What the tower no longer has can never arrive: count it as lost and move on.
        long first = section.FirstAvailable;
        if (first > log.SavedUpTo + 1 && first <= log.Newest + 1)
        {
            var below = saved.Count(n => n < first);
            log.LostCount += first - 1 - log.SavedUpTo - below;
            log.SavedUpTo = first - 1;
            changed = true;
        }
        foreach (var number in saved)
        {
            if (number <= log.SavedUpTo) continue;
            if (number != log.SavedUpTo + 1) break;
            log.SavedUpTo = number;
        }

        var missing = new List<(uint, uint)>();
        var next = log.SavedUpTo + 1;
        foreach (var number in saved.Where(n => n > log.SavedUpTo).Append(log.Newest + 1))
        {
            if (missing.Count == TowerReceipt.MaxGaps) break;
            if (number > next) missing.Add(((uint)next, (uint)(number - 1)));
            next = number + 1;
        }

        // The measured state
        var latest = await db.TowerReports.Where(r => r.DeviceId == deviceId)
            .OrderByDescending(r => r.MeasuredAt).FirstOrDefaultAsync(ct);
        if (section.Status is { } status && status.AgeSeconds != TowerStatusBlock.AgeUnknown
            && status.AgeSeconds <= OldestReport.TotalSeconds)
        {
            var report = ToReport(deviceId, gatewayId, logId, section.Newest, status, now);
            if (latest is not null && SameMeasurement(latest, report)
                && report.MeasuredAt - latest.MeasuredAt is var later && later <= MergeReports && later >= -MergeReports)
            {
                if (later > TimeSpan.Zero)
                {
                    latest.MeasuredAt = report.MeasuredAt;
                    latest.ReceivedAt = now;
                    latest.GatewayDeviceId = gatewayId;
                    latest.NewestSequence = Math.Max(latest.NewestSequence, report.NewestSequence);
                    latest.FullTestAgeMinutes = report.FullTestAgeMinutes;
                    var legacy = await db.DeviceStatuses.FindAsync([latest.Id], ct);
                    if (legacy is not null) legacy.ReceivedAt = report.MeasuredAt;
                    changed = true;
                }
            }
            else
            {
                db.TowerReports.Add(report);
                if (LegacyStatus(report) is { } legacy) db.DeviceStatuses.Add(legacy);
                if (latest is null || report.MeasuredAt >= latest.MeasuredAt) latest = report;
                changed = true;
            }
        }

        var parts = await db.IncidentTowers.Where(t => t.DeviceId == deviceId
                && (t.IsActive || t.EndedByReportAt != null || t.OffSequence != null))
            .ToListAsync(ct);
        parts = parts.Union(db.IncidentTowers.Local.Where(t => t.DeviceId == deviceId)).ToList();
        foreach (var part in parts)
        {
            Resolve(part, latest);
            Publish(device, part, now);
        }

        changed |= Show(device, latest, parts, now);

        log.UpdatedAt = now;
        log.GatewayDeviceId = gatewayId;
        await db.SaveChangesAsync(ct);

        return (new TowerReceipt(section.NodeId, section.LogId, (uint)log.SavedUpTo,
            bad ? ReceiptCode.BadRecord : ReceiptCode.Ok, missing), changed);
    }

    private async Task ApplyToIncidentAsync(
        Device device, uint node, TowerEventRecord record, TowerEvent stored, CancellationToken ct)
    {
        var on = record.Type == TowerEventType.AlarmOn;
        if (!on && record.Type != TowerEventType.AlarmOff) return;

        var named = record.IncidentTower != 0 && record.IncidentSequence != 0;
        // An "off" ends only what it names. An "on" without a name is its own cause.
        if (!on && (!named || (record.IncidentTower == node && record.IncidentSequence == record.Sequence))) return;

        long originNode = named ? record.IncidentTower : node;
        long originSequence = named ? record.IncidentSequence : record.Sequence;
        var scope = device.FamilyId ?? device.Id;
        var at = stored.OccurredAt ?? stored.ReceivedAt;

        var incident = db.Incidents.Local.FirstOrDefault(i =>
                i.ScopeId == scope && i.OriginNode == originNode && i.OriginSequence == originSequence)
            ?? await db.Incidents.Include(i => i.Towers).SingleOrDefaultAsync(i =>
                i.ScopeId == scope && i.OriginNode == originNode && i.OriginSequence == originSequence, ct);
        if (incident is null)
        {
            incident = new Incident
            {
                Id = Guid.CreateVersion7(), ScopeId = scope, OriginNode = originNode,
                OriginSequence = originSequence, StartedAt = at
            };
            db.Incidents.Add(incident);
        }
        if (at < incident.StartedAt) incident.StartedAt = at;
        incident.UpdatedAt = stored.ReceivedAt;

        var part = incident.Towers.FirstOrDefault(t => t.DeviceId == device.Id);
        if (part is null)
        {
            part = new IncidentTower
            {
                Id = Guid.CreateVersion7(), IncidentId = incident.Id, DeviceId = device.Id, LogId = stored.LogId,
                Incident = incident
            };
            incident.Towers.Add(part);
            db.IncidentTowers.Add(part);
        }
        else if (part.LogId != stored.LogId)
        {
            if (!on) return; // numbers of another log say nothing about this one
            part.LogId = stored.LogId;
            part.OnSequence = part.OffSequence = null;
        }

        if (on && (part.OnSequence is null || record.Sequence > part.OnSequence))
        {
            part.OnSequence = record.Sequence;
            part.AlarmKind = (byte)record.AlarmKind;
            part.Cause = (byte)record.Cause;
            part.Reality = (byte)record.Reality;
            part.ReceivedFromNode = record.ReceivedFrom;
            part.Hops = record.Hops;
            part.PhoneSession = record.PhoneSession;
            part.OnAt = stored.OccurredAt;
            part.OnReceivedAt = stored.ReceivedAt;
        }
        else if (!on && (part.OffSequence is null || record.Sequence > part.OffSequence))
        {
            part.OffSequence = record.Sequence;
            part.OffAt = stored.OccurredAt;
            part.OffReceivedAt = stored.ReceivedAt;
        }
    }

    private static bool Alarming(TowerState state) =>
        state is >= TowerState.AlarmWater and <= TowerState.AlarmShooter;

    /// <summary>
    /// Whether this tower's part is still going. It never ends by age: only by its "off" event, or by a report
    /// measured after the "on" that says the tower is not alarming.
    /// </summary>
    private static void Resolve(IncidentTower part, TowerReport? latest)
    {
        part.EndedByReportAt = null;
        var on = part.OnSequence is { } start && (part.OffSequence is not { } end || start > end);
        if (on && latest is not null && !Alarming((TowerState)latest.State))
        {
            var after = latest.LogId == part.LogId
                ? latest.NewestSequence >= part.OnSequence
                : latest.MeasuredAt > part.OnReceivedAt;
            if (after) part.EndedByReportAt = latest.MeasuredAt;
        }
        part.IsActive = on && part.EndedByReportAt is null;
    }

    /// <summary>
    /// Adds the change to the licensed clients' feed, in the same save as the change itself. Each entry says how
    /// this tower's part stands now; an alarm that started and ended before the cloud heard of it is one "ended".
    /// </summary>
    private void Publish(Device device, IncidentTower part, DateTime now)
    {
        if (part.OnSequence is not { } on) return; // nothing is known of a start yet
        var state = part.IsActive ? LicensedEvent.Started : LicensedEvent.Ended;
        if (state == part.PublishedState && (state == LicensedEvent.Started || part.PublishedOnSequence == on)) return;

        db.LicensedEvents.Add(new LicensedEvent
        {
            Id = Guid.CreateVersion7(), Type = state, IncidentId = part.IncidentId, DeviceId = device.Id,
            FamilyId = device.FamilyId, WasPublic = device.IsPubliclyVisible, AlarmKind = part.AlarmKind,
            Reality = part.Reality, Cause = part.Cause,
            StartedAt = part.OnAt ?? part.OnReceivedAt ?? now, StartedByTowerClock = part.OnAt is not null,
            EndedAt = part.IsActive ? null : part.EndedByReportAt ?? part.OffAt ?? part.OffReceivedAt,
            EndedByReport = !part.IsActive && part.EndedByReportAt is not null, RecordedAt = now
        });
        part.PublishedState = state;
        part.PublishedOnSequence = on;
    }

    /// <summary>The tower's row as the older screens and the store app read it.</summary>
    private static bool Show(Device device, TowerReport? latest, List<IncidentTower> parts, DateTime now)
    {
        var active = parts.Where(p => p.IsActive).ToList();
        DeviceState state;
        if (active.Count > 0)
        {
            var real = active.Where(p => !IsDrill(p.AlarmKind, p.Reality)).ToList();
            state = real.Count == 0 ? DeviceState.AlarmDrill
                : real.Any(p => p.AlarmKind == (byte)TowerAlarmKind.Water && p.Cause == (byte)TowerCause.WaterSensor)
                    ? DeviceState.AlarmWater
                    : DeviceState.AlarmUpstream;
        }
        else if (latest is null)
        {
            state = DeviceState.Unknown;
        }
        else
        {
            var measured = (TowerState)latest.State;
            var cleared = Alarming(measured)
                && parts.Any(p => p.LogId == latest.LogId && p.OffSequence > latest.NewestSequence);
            // Disarmed is not armed: the old states have no word for it, so it is Unknown to them.
            state = cleared ? DeviceState.Unknown : measured switch
            {
                TowerState.Armed => DeviceState.Armed,
                TowerState.AlarmWater => DeviceState.AlarmWater,
                TowerState.AlarmDrill => DeviceState.AlarmDrill,
                _ when Alarming(measured) => DeviceState.AlarmUpstream,
                _ => DeviceState.Unknown
            };
        }

        var changed = device.State != state;
        device.State = state;

        var heard = latest is null ? (DateTime?)null : ReportedState.AsUtc(latest.MeasuredAt);
        if (heard is not null && (device.LastStatusAt is not { } was || heard - ReportedState.AsUtc(was) >= RowRefresh
                || changed && heard > ReportedState.AsUtc(was)))
        {
            device.LastStatusAt = heard;
            device.LastCommunicationCheckAt = heard;
            changed = true;
        }
        if (heard is not null)
        {
            var online = ReportedState.IsFresh(heard, now);
            if (device.IsOnline != online) device.IsOnline = online;
        }
        if (latest is { FirmwareVersion: > 0 and var v })
        {
            var text = $"{v >> 24}.{(v >> 16) & 0xFF}.{v & 0xFFFF}";
            if (device.FirmwareVersion != text) device.FirmwareVersion = text;
        }
        if (device.LastIngestAt is not { } last || now - ReportedState.AsUtc(last) >= RowRefresh)
            device.LastIngestAt = now;
        return changed;
    }

    public static bool IsDrill(byte kind, byte reality) =>
        kind == (byte)TowerAlarmKind.Drill || reality == (byte)TowerReality.Drill;

    private static TowerReport ToReport(
        Guid deviceId, Guid gatewayId, long logId, long newest, TowerStatusBlock s, DateTime now) => new()
    {
        Id = Guid.CreateVersion7(), DeviceId = deviceId, MeasuredAt = now.AddSeconds(-(double)s.AgeSeconds),
        ReceivedAt = now, GatewayDeviceId = gatewayId, LogId = logId, NewestSequence = newest, State = (byte)s.State,
        WaterInputs = s.WaterInputs == TowerEventRecord.Unmeasured ? null : s.WaterInputs,
        BatteryVolts = Volts(s.BatteryVoltsX10), DcVolts = Volts(s.DcVoltsX10), FirmwareVersion = s.FirmwareVersion,
        HealthFormat = s.Health.Format, HealthOverall = s.Health.Overall,
        FullTestAgeMinutes = s.Health.Format == 0 || s.Health.FullTestAgeMinutes == 0xFFFF
            ? null
            : s.Health.FullTestAgeMinutes,
        FaultMask = s.Health.FaultMask, PassMask = s.Health.PassMask, UnknownMask = s.Health.UnknownMask,
        FirmwareMask = s.Health.FirmwareMask, ConfigMask = s.Health.ConfigMask
    };

    private static double? Volts(byte x10) => x10 == TowerEventRecord.Unmeasured ? null : x10 / 10.0;

    private static bool SameMeasurement(TowerReport a, TowerReport b) =>
        (a.LogId, a.State, a.WaterInputs, a.BatteryVolts, a.DcVolts, a.FirmwareVersion, a.HealthFormat,
            a.HealthOverall, a.FaultMask, a.PassMask, a.UnknownMask, a.FirmwareMask, a.ConfigMask)
        == (b.LogId, b.State, b.WaterInputs, b.BatteryVolts, b.DcVolts, b.FirmwareVersion, b.HealthFormat,
            b.HealthOverall, b.FaultMask, b.PassMask, b.UnknownMask, b.FirmwareMask, b.ConfigMask);

    /// <summary>
    /// The row the older status routes read. It has no way to say "not measured" for a water input, so without
    /// that measurement there is no row. Zero volts is how those routes say a voltage was not measured.
    /// </summary>
    private static DeviceStatus? LegacyStatus(TowerReport r) => r.WaterInputs is not { } water ? null : new DeviceStatus
    {
        Id = r.Id, DeviceId = r.DeviceId, ReceivedAt = r.MeasuredAt,
        State = (TowerState)r.State switch
        {
            TowerState.Armed => DeviceState.Armed,
            TowerState.AlarmWater => DeviceState.AlarmWater,
            TowerState.AlarmDrill => DeviceState.AlarmDrill,
            var s when Alarming(s) => DeviceState.AlarmUpstream,
            _ => DeviceState.Unknown
        },
        MainVolts = r.DcVolts ?? 0, BatteryVolts = r.BatteryVolts ?? 0,
        WaterWitch1 = (water & 1) != 0, WaterWitch2 = (water & 2) != 0
    };

    private static DateTime? TowerClock(byte quality, uint seconds, DateTime now)
    {
        if (quality == 0) return null;
        var at = DateTime.UnixEpoch.AddSeconds(seconds);
        return at >= new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc) && at <= now.AddMinutes(10) ? at : null;
    }

    private static double? Degrees(int e7, int limit)
    {
        var degrees = e7 / 1e7;
        return e7 == TowerPhoneRecord.NoLocation || Math.Abs(degrees) > limit ? null : degrees;
    }
}
