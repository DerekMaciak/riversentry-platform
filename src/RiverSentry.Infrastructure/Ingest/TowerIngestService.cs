using System.Buffers.Binary;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using RiverSentry.Contracts.Identity;
using RiverSentry.Contracts.Ingest;
using RiverSentry.Domain;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Infrastructure.Ingest;

/// <param name="Changed">Something a screen shows may be different now.</param>
public sealed record IngestOutcome(IngestResponse Response, bool Changed)
{
    /// <summary>Towers for which a record arrived with a signature that does not check out.</summary>
    public IReadOnlyList<Guid> BadSignatures { get; init; } = [];
}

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
        var forged = new HashSet<Guid>();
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
                    (receipt, var sectionChanged) = await ApplyAsync(deviceId, gateway.Id, section, forged, ct);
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
            new IngestResponse((uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds(), receipts), changed)
        {
            BadSignatures = [.. forged]
        };
    }

    private static TowerReceipt Refused(TowerSection section, ReceiptCode code) =>
        new(section.NodeId, section.LogId, 0, code, []);

    private async Task<(TowerReceipt, bool)> ApplyAsync(
        Guid deviceId, Guid gatewayId, TowerSection section, HashSet<Guid> forged, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var device = await db.Devices.Include(d => d.ProductType).SingleAsync(d => d.Id == deviceId, ct);
        long logId = section.LogId;
        var changed = false;

        var keys = await db.TowerIdentityKeys.AsNoTracking().Where(k => k.DeviceId == deviceId).ToListAsync(ct);
        // Once a tower has had a key, only what it signed counts towards receipts and can end its alarms.
        var strict = keys.Count > 0;
        var checker = new RecordChecker(keys, section.NodeId);

        var log = await db.TowerLogs.SingleOrDefaultAsync(l => l.DeviceId == deviceId && l.LogId == logId, ct);
        if (log is null)
        {
            log = new TowerLog { Id = Guid.CreateVersion7(), DeviceId = deviceId, LogId = logId };
            db.TowerLogs.Add(log);
        }

        // Events
        var bad = false;
        var records = new List<(TowerEventRecord Record, byte[] Bytes, string Fingerprint,
            RecordSignature? Signature, Verification State)>();
        for (var i = 0; i < section.Events.Count; i++)
        {
            var bytes = section.Events[i];
            var record = TowerEventRecord.Decode(bytes);
            if (record is null || record.TowerId != section.NodeId || record.Sequence == 0)
            {
                bad = true;
                continue;
            }
            var signature = i < section.EventSignatures.Count ? section.EventSignatures[i] : null;
            var state = checker.Check(SignedMessage.Event, logId, TowerSigning.EventBody(bytes),
                signature?.KeyId, signature?.Signature);
            records.Add((record, bytes, Convert.ToHexString(SHA256.HashData(bytes.AsSpan(8, 41))), signature, state));
        }

        var numbers = records.Select(r => (long)r.Record.Sequence).Distinct().ToList();
        var held = (await db.TowerEvents
                .Where(e => e.DeviceId == deviceId && e.LogId == logId && numbers.Contains(e.Sequence))
                .ToListAsync(ct))
            .ToDictionary(e => (e.Sequence, e.Fingerprint));
        var seen = held.Keys.Select(h => h.Sequence).ToHashSet();

        foreach (var (record, bytes, fingerprint, signature, state) in records.OrderBy(r => r.Record.Sequence))
        {
            if (state == Verification.BadSignature) forged.Add(deviceId);
            if (held.TryGetValue((record.Sequence, fingerprint), out var stored))
            {
                // A repeat. It adds nothing unless its signature says more than the stored one.
                if (!RecordChecker.Better(state, stored.Verification)) continue;
                stored.Signature = signature?.Signature;
                stored.SignatureKeyId = signature?.KeyId;
                stored.Verification = (byte)state;
                if (state != Verification.Verified) continue;
                stored.Record = bytes;
            }
            else
            {
                if (!seen.Add(record.Sequence)) log.ReusedCount++;
                stored = new TowerEvent
                {
                    Id = Guid.CreateVersion7(), DeviceId = deviceId, LogId = logId, Sequence = record.Sequence,
                    Fingerprint = fingerprint, Record = bytes, Type = (byte)record.Type,
                    AlarmKind = (byte)record.AlarmKind, Cause = (byte)record.Cause, Reality = (byte)record.Reality,
                    IncidentNode = record.IncidentTower, IncidentSequence = record.IncidentSequence,
                    ReceivedFromNode = record.ReceivedFrom, Hops = record.Hops, PhoneSession = record.PhoneSession,
                    OccurredAt = TowerClock(record.ClockQuality, record.TimeSeconds, now), ReceivedAt = now,
                    GatewayDeviceId = gatewayId, Signature = signature?.Signature, SignatureKeyId = signature?.KeyId,
                    Verification = (byte)state
                };
                db.TowerEvents.Add(stored);
                held[(record.Sequence, fingerprint)] = stored;
            }
            changed = true;
            await ApplyToIncidentAsync(device, section.NodeId, record, stored, state == Verification.Verified, ct);
        }

        changed |= await ApplyPhonesAsync(deviceId, logId, section, checker, forged, now, ct);
        await TellOfOwnerDisarmAsync(device, logId, records, held, now, ct);

        // The measured state
        var statusState = Verification.Unsigned;
        var verified = await db.TowerReports
            .Where(r => r.DeviceId == deviceId && r.Verification == ReportTrust.Verified && !r.NeedsReview)
            .OrderByDescending(r => r.MeasuredAt).ThenByDescending(r => r.UptimeSeconds)
            .ThenByDescending(r => r.NewestSequence).ThenByDescending(r => r.ReceivedAt).FirstOrDefaultAsync(ct);
        var any = await db.TowerReports.Where(r => r.DeviceId == deviceId)
            .OrderByDescending(r => r.MeasuredAt).ThenByDescending(r => r.UptimeSeconds)
            .ThenByDescending(r => r.NewestSequence).ThenByDescending(r => r.ReceivedAt).FirstOrDefaultAsync(ct);
        if (section.Status is { } status)
        {
            var signed = section.StatusSignature;
            var body = signed is null ? null : TowerSigning.StatusBody(IngestRequest.StatusBytes(status),
                signed.BootCounter, section.Newest, signed.ClockQuality, signed.TimeSeconds);
            if (signed is not null)
                statusState = checker.Check(SignedMessage.Status, logId, body!, signed.KeyId, signed.Signature);
            if (statusState == Verification.BadSignature) forged.Add(deviceId);
            var trusted = statusState == Verification.Verified;

            // The tower's signed time cannot be made to look newer by a relay; an age can.
            var measured = (trusted ? TowerClock(signed!.ClockQuality, signed.TimeSeconds, now) : null)
                ?? (status.AgeSeconds != TowerStatusBlock.AgeUnknown ? now.AddSeconds(-(double)status.AgeSeconds) : null);
            if (measured > now) measured = now;
            // A signed status already held is a replay. Only a verified copy counts as held: the signed bytes carry
            // no key or signature, so anyone could send them first and have the tower's own thrown away.
            if (measured is { } at && now - at <= OldestReport
                && !(trusted && await db.TowerReports.AnyAsync(r => r.DeviceId == deviceId
                    && r.Verification == ReportTrust.Verified && r.SignedStatus == body, ct)))
            {
                var report = ToReport(deviceId, gatewayId, logId, section.Newest, status, at, now);
                report.Verification = (byte)statusState;
                report.Signature = signed?.Signature;
                report.SignatureKeyId = signed?.KeyId;
                report.SignedStatus = body;
                report.BootCounter = signed?.BootCounter ?? 0;

                var same = trusted ? verified
                    : await db.TowerReports.Where(r => r.DeviceId == deviceId && r.Verification != ReportTrust.Verified)
                        .OrderByDescending(r => r.MeasuredAt).FirstOrDefaultAsync(ct);
                // An older measurement, by the tower's own count, never takes a newer one's place.
                if (trusted && same?.SignatureKeyId is { } previous && previous.AsSpan().SequenceEqual(report.SignatureKeyId)
                    && (report.BootCounter, report.UptimeSeconds).CompareTo((same.BootCounter, same.UptimeSeconds)) < 0
                    && report.MeasuredAt >= same.MeasuredAt)
                    report.MeasuredAt = same.MeasuredAt.AddMilliseconds(-1);

                if (same is not null && SameMeasurement(same, report)
                    && report.MeasuredAt - same.MeasuredAt is var later && later <= MergeReports && later >= -MergeReports)
                {
                    if (later > TimeSpan.Zero)
                    {
                        same.MeasuredAt = report.MeasuredAt;
                        same.ReceivedAt = now;
                        same.GatewayDeviceId = gatewayId;
                        same.NewestSequence = Math.Max(same.NewestSequence, report.NewestSequence);
                        same.FullTestAgeMinutes = report.FullTestAgeMinutes;
                        same.UptimeSeconds = report.UptimeSeconds;
                        (same.Signature, same.SignatureKeyId, same.SignedStatus, same.BootCounter) =
                            (report.Signature, report.SignatureKeyId, report.SignedStatus, report.BootCounter);
                        var legacy = await db.DeviceStatuses.FindAsync([same.Id], ct);
                        if (legacy is not null) legacy.ReceivedAt = report.MeasuredAt;
                        changed = true;
                    }
                }
                else
                {
                    db.TowerReports.Add(report);
                    // The older status routes have no "unverified", so they only get what may stand for the tower.
                    if ((!strict || trusted || verified is null || ReportTrust.Alarming((TowerState)report.State))
                        && LegacyStatus(report) is { } legacy) db.DeviceStatuses.Add(legacy);
                    if (trusted && (verified is null || report.MeasuredAt >= verified.MeasuredAt)) verified = report;
                    if (any is null || report.MeasuredAt >= any.MeasuredAt) any = report;
                    changed = true;
                }
            }
        }

        // The receipt
        var highest = records.Count == 0 ? 0 : records.Max(r => (long)r.Record.Sequence);
        log.Newest = Math.Max(log.Newest, Math.Max(section.Newest, highest));
        var saved = new SortedSet<long>(await db.TowerEvents.AsNoTracking()
            .Where(e => e.DeviceId == deviceId && e.LogId == logId && e.Sequence > log.SavedUpTo
                && (!strict || e.Verification == ReportTrust.Verified))
            .Select(e => e.Sequence)
            .ToListAsync(ct));
        saved.UnionWith(held.Values
            .Where(e => e.Sequence > log.SavedUpTo && (!strict || e.Verification == ReportTrust.Verified))
            .Select(e => e.Sequence));

        // What the tower no longer has can never arrive: count it as lost and move on. The claim is not signed,
        // so for a tower with a key it is only taken alongside something the tower did sign.
        long first = section.FirstAvailable;
        var vouched = !strict || statusState == Verification.Verified
            || records.Any(r => r.State == Verification.Verified);
        if (vouched && first > log.SavedUpTo + 1 && first <= log.Newest + 1)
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

        var parts = await db.IncidentTowers.Where(t => t.DeviceId == deviceId
                && (t.IsActive || t.EndedByReportAt != null || t.OffSequence != null || t.VerifiedOnSequence != null))
            .ToListAsync(ct);
        parts = parts.Union(db.IncidentTowers.Local.Where(t => t.DeviceId == deviceId)).ToList();
        foreach (var part in parts)
        {
            Resolve(part, verified, any);
            Publish(device, part, now);
        }

        changed |= Show(device, ReportTrust.Pick(verified, any), parts, now);

        log.UpdatedAt = now;
        log.GatewayDeviceId = gatewayId;
        await db.SaveChangesAsync(ct);

        var notVerified = strict && records.Any(r =>
            held[(r.Record.Sequence, r.Fingerprint)].Verification != ReportTrust.Verified);
        return (new TowerReceipt(section.NodeId, section.LogId, (uint)log.SavedUpTo,
            notVerified ? ReceiptCode.NotVerified : bad ? ReceiptCode.BadRecord : ReceiptCode.Ok, missing), changed);
    }

    /// <summary>
    /// A notice to River Sentry for each new record of a tower disarmed from a phone, unless the phone is known to
    /// be a technician's. A timed disable is recorded by the tower as a disarm. Unsigned records count too: to be
    /// told of one that was not so costs a look, and not being told leaves a tower silent unnoticed.
    /// </summary>
    private async Task TellOfOwnerDisarmAsync(
        Device device, long logId,
        List<(TowerEventRecord Record, byte[] Bytes, string Fingerprint, RecordSignature? Signature, Verification State)> records,
        Dictionary<(long, string), TowerEvent> held, DateTime now, CancellationToken ct)
    {
        foreach (var (record, _, fingerprint, _, state) in records)
        {
            if (record.Type != TowerEventType.Disarm || record.Cause != TowerCause.Phone
                || state == Verification.BadSignature) continue;
            // Only when first stored: a repeat of the same record says nothing new.
            var stored = held[(record.Sequence, fingerprint)];
            if (db.Entry(stored).State != EntityState.Added) continue;

            var phone = db.TowerPhones.Local.FirstOrDefault(
                    p => p.DeviceId == device.Id && p.LogId == logId && p.Session == record.PhoneSession)
                ?? await db.TowerPhones.AsNoTracking().FirstOrDefaultAsync(
                    p => p.DeviceId == device.Id && p.LogId == logId && p.Session == record.PhoneSession, ct);
            if (phone?.Role == TechnicianRole) continue;

            var who = phone?.Role switch { 2 => "an owner admin", 3 => "an owner", _ => "a phone of unknown role" };
            if (!string.IsNullOrWhiteSpace(phone?.Person)) who += $" ({phone!.Person})";
            var mac = device.MacAddress;
            db.AdminNotices.Add(new AdminNotice
            {
                Id = Guid.CreateVersion7(), At = stored.OccurredAt ?? now, Kind = AdminNotice.OwnerDisarmed,
                DeviceId = device.Id, TowerName = device.Name.Length > 200 ? device.Name[..200] : device.Name,
                PermanentId = mac.Length >= 10 ? "RS_" + mac.Replace(":", "")[^10..] : string.Empty,
                Reason = who.Length > 500 ? who[..500] : who
            });
        }
    }

    /// <summary>The role a tower gives a technician's phone in its phone records.</summary>
    private const byte TechnicianRole = 1;

    private async Task<bool> ApplyPhonesAsync(
        Guid deviceId, long logId, TowerSection section, RecordChecker checker, HashSet<Guid> forged, DateTime now,
        CancellationToken ct)
    {
        var changed = false;
        for (var i = 0; i < section.Phones.Count; i++)
        {
            var phone = section.Phones[i];
            int session = phone.Session;
            var signature = i < section.PhoneSignatures.Count ? section.PhoneSignatures[i] : null;
            var hash = phone.ContentHash;
            var state = hash is null ? Verification.Unsigned
                : checker.Check(SignedMessage.Phone, logId, hash, signature?.KeyId, signature?.Signature);
            if (state == Verification.BadSignature) forged.Add(deviceId);

            var row = db.TowerPhones.Local.FirstOrDefault(
                    p => p.DeviceId == deviceId && p.LogId == logId && p.Session == session)
                ?? await db.TowerPhones.SingleOrDefaultAsync(
                    p => p.DeviceId == deviceId && p.LogId == logId && p.Session == session, ct);
            if (row is null)
            {
                row = new TowerPhone
                {
                    Id = Guid.CreateVersion7(), DeviceId = deviceId, LogId = logId, Session = session, ReceivedAt = now
                };
                db.TowerPhones.Add(row);
            }
            else if (!RecordChecker.Better(state, row.Verification))
            {
                continue;
            }
            row.Role = phone.Role;
            row.BondId = phone.BondId;
            row.PhoneTime = TowerClock(1, phone.PhoneTimeSeconds, now);
            row.Latitude = Degrees(phone.LatitudeE7, 90);
            row.Longitude = Degrees(phone.LongitudeE7, 180);
            (row.InstallId, row.Manufacturer, row.Model, row.Os, row.AppVersion, row.Person) =
                (phone.InstallId, phone.Manufacturer, phone.Model, phone.Os, phone.AppVersion, phone.Person);
            row.ContentHash = hash;
            row.Signature = signature?.Signature;
            row.SignatureKeyId = signature?.KeyId;
            row.Verification = (byte)state;
            changed = true;
        }
        return changed;
    }

    /// <summary>
    /// After a tower's identity keys change: stored records are checked against them again, records dated after
    /// a key was compromised are flagged, and what is shown is worked out afresh. Verified records stay verified.
    /// </summary>
    public async Task RecheckAsync(Guid deviceId, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            db.ChangeTracker.Clear();
            try
            {
                await RecheckOnceAsync(deviceId, ct);
                break;
            }
            catch (DbUpdateException ex) when (attempt < 4)
            {
                logger.LogInformation(ex, "Rechecking records collided with an upload; trying again.");
            }
        }
        db.ChangeTracker.Clear();
    }

    private async Task RecheckOnceAsync(Guid deviceId, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var device = await db.Devices.Include(d => d.ProductType).SingleAsync(d => d.Id == deviceId, ct);
        if (TowerNodeId.FromMac(device.MacAddress) is not { } node) return;
        var keys = await db.TowerIdentityKeys.AsNoTracking().Where(k => k.DeviceId == deviceId).ToListAsync(ct);
        var checker = new RecordChecker(keys, node);

        // What was compromised, and since when.
        var compromised = keys.Where(k => k.CompromisedSince != null)
            .ToDictionary(k => Convert.ToHexString(k.KeyId), k => k.CompromisedSince!.Value);
        bool Doubtful(byte[]? keyId, DateTime at) =>
            keyId is not null && compromised.TryGetValue(Convert.ToHexString(keyId), out var since) && at >= since;

        var events = await db.TowerEvents
            .Where(e => e.DeviceId == deviceId && e.SignatureKeyId != null)
            .OrderBy(e => e.LogId).ThenBy(e => e.Sequence).ToListAsync(ct);
        foreach (var row in events)
        {
            if (row.Verification == ReportTrust.Verified)
            {
                row.NeedsReview |= Doubtful(row.SignatureKeyId, row.OccurredAt ?? row.ReceivedAt);
                continue;
            }
            var state = checker.Check(SignedMessage.Event, row.LogId, TowerSigning.EventBody(row.Record),
                row.SignatureKeyId, row.Signature);
            row.Verification = (byte)state;
            if (state == Verification.Verified && TowerEventRecord.Decode(row.Record) is { } record)
                await ApplyToIncidentAsync(device, node, record, row, true, ct);
        }

        foreach (var row in await db.TowerReports.Where(r => r.DeviceId == deviceId && r.SignatureKeyId != null)
                     .ToListAsync(ct))
        {
            if (row.Verification == ReportTrust.Verified)
            {
                row.NeedsReview |= Doubtful(row.SignatureKeyId, row.MeasuredAt);
                continue;
            }
            var state = checker.Check(SignedMessage.Status, row.LogId, row.SignedStatus!, row.SignatureKeyId,
                row.Signature);
            row.Verification = (byte)state;
            if (state != Verification.Verified || row.SignedStatus is not { } signed) continue;
            var clock = TowerClock(signed[48], BinaryPrimitives.ReadUInt32LittleEndian(signed.AsSpan(49)), row.ReceivedAt);
            if (clock < row.MeasuredAt) row.MeasuredAt = clock.Value;
        }

        foreach (var row in await db.TowerPhones.Where(p => p.DeviceId == deviceId && p.SignatureKeyId != null)
                     .ToListAsync(ct))
        {
            if (row.Verification == ReportTrust.Verified)
                row.NeedsReview |= Doubtful(row.SignatureKeyId, row.ReceivedAt);
            else if (row.ContentHash is { } hash)
                row.Verification = (byte)checker.Check(SignedMessage.Phone, row.LogId, hash, row.SignatureKeyId,
                    row.Signature);
        }
        await db.SaveChangesAsync(ct);

        var parts = await db.IncidentTowers.Include(t => t.Incident).Where(t => t.DeviceId == deviceId).ToListAsync(ct);
        foreach (var part in parts.Where(p => p.VerifiedOffSequence != null))
        {
            // Only ends that are still believed count: doubt may bring an alarm back, never take one away.
            part.VerifiedOffSequence = events
                .Where(e => e.LogId == part.VerifiedLogId && e.Type == (byte)TowerEventType.AlarmOff
                    && e.IncidentNode == part.Incident.OriginNode && e.IncidentSequence == part.Incident.OriginSequence
                    && e.Verification == ReportTrust.Verified && !e.NeedsReview)
                .Max(e => (long?)e.Sequence);
        }

        var latest = (await ReportTrust.LatestAsync(db, [deviceId], ct)).GetValueOrDefault(deviceId);
        foreach (var part in parts)
        {
            Resolve(part, latest?.Verified, latest?.Any);
            Publish(device, part, now);
        }
        Show(device, latest?.Shown, parts, now);
        await db.SaveChangesAsync(ct);
    }

    private async Task ApplyToIncidentAsync(
        Device device, uint node, TowerEventRecord record, TowerEvent stored, bool verified, CancellationToken ct)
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

        long sequence = record.Sequence;

        // What verified records say is kept apart, so that nothing unverified can change it.
        if (verified)
        {
            if (on)
            {
                if (part.VerifiedLogId != stored.LogId)
                {
                    part.VerifiedLogId = stored.LogId;
                    part.VerifiedOnSequence = part.VerifiedOffSequence = null;
                }
                if (part.VerifiedOnSequence is null || sequence > part.VerifiedOnSequence)
                {
                    part.VerifiedOnSequence = sequence;
                    part.VerifiedOnReceivedAt = stored.ReceivedAt;
                }
            }
            else
            {
                part.VerifiedLogId ??= stored.LogId;
                if (part.VerifiedLogId == stored.LogId
                    && (part.VerifiedOffSequence is null || sequence > part.VerifiedOffSequence))
                    part.VerifiedOffSequence = sequence;
            }
        }

        if (part.LogId != stored.LogId)
        {
            if (!on) return; // numbers of another log say nothing about this one
            part.LogId = stored.LogId;
            part.OnSequence = part.OffSequence = null;
        }

        if (on)
        {
            var newer = part.OnSequence is null || sequence > part.OnSequence;
            var drill = IsDrill((byte)record.AlarmKind, (byte)record.Reality);
            var shownDrill = IsDrill(part.AlarmKind, part.Reality);
            // What describes the alarm comes from the newest "on"; an unverified one may make a verified drill
            // real, and a verified drill does not make a newer real one a drill.
            var verifiedAlarm = part.VerifiedOnSequence is { } start
                && (part.VerifiedOffSequence is not { } end || start > end);
            var describes = verified
                ? part.VerifiedOnSequence == sequence && !(part.OnSequence > sequence && !shownDrill && drill)
                : newer && (!verifiedAlarm || shownDrill && !drill);
            if (newer) part.OnSequence = sequence;
            if (!describes) return;
            part.AlarmKind = (byte)record.AlarmKind;
            part.Cause = (byte)record.Cause;
            part.Reality = (byte)record.Reality;
            part.ReceivedFromNode = record.ReceivedFrom;
            part.Hops = record.Hops;
            part.PhoneSession = record.PhoneSession;
            part.OnAt = stored.OccurredAt;
            part.OnReceivedAt = stored.ReceivedAt;
        }
        else if (part.OffSequence is null || sequence > part.OffSequence)
        {
            part.OffSequence = sequence;
            part.OffAt = stored.OccurredAt;
            part.OffReceivedAt = stored.ReceivedAt;
        }
    }

    private static bool Alarming(TowerState state) => ReportTrust.Alarming(state);

    /// <summary>
    /// Whether this tower's part is still going. It never ends by age: only by its "off" event, or by a report
    /// measured after the "on" that says the tower is not alarming. What was verified is ended only by verified
    /// records; what is unverified raises an alarm on top of that, and verified or unverified records may end it.
    /// </summary>
    private static void Resolve(IncidentTower part, TowerReport? verified, TowerReport? any)
    {
        var verifiedOpen = part.VerifiedOnSequence is { } start
            && (part.VerifiedOffSequence is not { } end || start > end);
        DateTime? verifiedEnd = null;
        if (verifiedOpen && verified is not null && !Alarming((TowerState)verified.State)
            && (verified.LogId == part.VerifiedLogId
                ? verified.NewestSequence >= part.VerifiedOnSequence
                // Another log: only the tower's own clock shows that it was measured later.
                : ReportTrust.HasSignedTime(verified) && verified.MeasuredAt > part.VerifiedOnReceivedAt))
            verifiedEnd = verified.MeasuredAt;

        var on = part.OnSequence is { } began && (part.OffSequence is not { } ended || began > ended);
        var covered = part.LogId == part.VerifiedLogId
            && Math.Max(part.VerifiedOnSequence ?? 0, part.VerifiedOffSequence ?? 0) >= part.OnSequence;
        DateTime? reportEnd = null;
        if (on && !covered)
            foreach (var report in new[] { verified, any })
                if (report is not null && !Alarming((TowerState)report.State)
                    && (report.LogId == part.LogId
                        ? report.NewestSequence >= part.OnSequence
                        : report.MeasuredAt > part.OnReceivedAt))
                {
                    reportEnd = report.MeasuredAt;
                    break;
                }

        var verifiedActive = verifiedOpen && verifiedEnd is null;
        part.IsActive = verifiedActive || on && !covered && reportEnd is null;
        part.EndedByReportAt = part.IsActive ? null : verifiedEnd ?? reportEnd;
        part.Verified = part.IsActive ? verifiedActive
            : part.VerifiedOnSequence != null && (part.VerifiedOffSequence > part.VerifiedOnSequence || verifiedEnd != null);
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
            EndedByReport = !part.IsActive && part.EndedByReportAt is not null, RecordedAt = now,
            Verified = part.Verified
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
            var cleared = Alarming(measured) && parts.Any(p => ClearedSince(p, latest));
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

    /// <summary>Whether an "off" newer than the report has been heard; an unverified one never clears a verified report.</summary>
    public static bool ClearedSince(IncidentTower part, TowerReport report) => ReportTrust.IsTrusted(report)
        ? part.VerifiedLogId == report.LogId && part.VerifiedOffSequence > report.NewestSequence
        : part.LogId == report.LogId && part.OffSequence > report.NewestSequence;

    public static bool IsDrill(byte kind, byte reality) =>
        kind == (byte)TowerAlarmKind.Drill || reality == (byte)TowerReality.Drill;

    private static TowerReport ToReport(
        Guid deviceId, Guid gatewayId, long logId, long newest, TowerStatusBlock s, DateTime measured, DateTime now) => new()
    {
        Id = Guid.CreateVersion7(), DeviceId = deviceId, MeasuredAt = measured, UptimeSeconds = s.UptimeSeconds,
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
        a.Verification == b.Verification && (a.SignatureKeyId ?? []).AsSpan().SequenceEqual(b.SignatureKeyId) && (a.LogId, a.State, a.WaterInputs, a.BatteryVolts, a.DcVolts, a.FirmwareVersion, a.HealthFormat,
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
