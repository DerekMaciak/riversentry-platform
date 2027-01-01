using Microsoft.EntityFrameworkCore;
using RiverSentry.Api.Monitoring;
using RiverSentry.Api.Services;
using RiverSentry.Application.Interfaces;
using RiverSentry.Contracts.Ingest;
using RiverSentry.Domain;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;
using RiverSentry.Infrastructure.Data;
using RiverSentry.Infrastructure.Ingest;

namespace RiverSentry.Api.Notifications;

/// <param name="Told">New lines in people's inboxes.</param>
/// <param name="Busy">Something may change soon: look again shortly.</param>
public sealed record Evaluation(int Told, bool Busy);

/// <summary>
/// Looks at what is known now, notes what changed since last time and tells the followers. It can run any
/// number of times: a thing is told once. All of one run is saved together or not at all.
/// </summary>
public sealed class NotificationEvaluator(
    RiverSentryDbContext db, IAccessQuery access, PublicListing listing,
    IEnumerable<INotificationChannel> channels, ILogger<NotificationEvaluator> logger)
{
    /// <summary>An alarm that ended longer ago than this is history, not news.</summary>
    private static readonly TimeSpan News = TimeSpan.FromHours(24);

    public static readonly TimeSpan KeptFor = TimeSpan.FromDays(90);

    private sealed record Part(
        Guid DeviceId, bool Active, bool Drill, string Title, string? Cause, DateTime StartedAt, DateTime? EndedAt,
        bool? Verified);

    private sealed record Change(Guid DeviceId, NotificationKind Kind, int Number, DateTime At, string? Detail);

    public async Task<Evaluation> RunAsync(CancellationToken ct = default)
    {
        db.ChangeTracker.Clear();
        var now = DateTime.UtcNow;
        var devices = await db.Devices.AsNoTracking().Include(d => d.ProductType).ToListAsync(ct);
        var byId = devices.ToDictionary(d => d.Id);
        var (changes, heardLately) = await WatchAsync(devices, now, ct);

        var follows = await db.Follows.AsNoTracking().ToListAsync(ct);
        var told = new List<UserNotification>();
        if (follows.Count > 0)
        {
            var subjects = await SubjectsAsync(byId, now, ct);
            var links = await db.AreaFamilies.AsNoTracking().Where(l => l.Area.IsActive && l.Family.IsActive)
                .Select(l => new { l.AreaId, l.FamilyId }).ToListAsync(ct);
            var areaFamilies = links.ToLookup(l => l.AreaId, l => l.FamilyId);
            var listed = await TowerVisibility.ListedAsync(db, listing, ct);

            foreach (var person in follows.GroupBy(f => f.UserId))
            {
                // Read now: what a person lost access to is not told to them.
                var see = TowerVisibility.For(await access.GetAsync(person.Key, ct), listed);
                var wanted = new Dictionary<Guid, (FollowEvents Events, DateTime Since)>();
                foreach (var follow in person)
                {
                    var families = follow.AreaId is { } area ? areaFamilies[area].ToHashSet() : null;
                    foreach (var d in devices)
                    {
                        var matches = follow.DeviceId == d.Id
                            || follow.FamilyId is not null && follow.FamilyId == d.FamilyId
                            || families is not null && d.FamilyId is { } f && families.Contains(f);
                        if (!matches || !see.Sees(d.Id)) continue;
                        var held = wanted.GetValueOrDefault(d.Id, (FollowEvents.None, DateTime.MaxValue));
                        wanted[d.Id] = (held.Item1 | follow.Events,
                            follow.CreatedAt < held.Item2 ? follow.CreatedAt : held.Item2);
                    }
                }
                if (wanted.Count == 0) continue;

                var about = subjects.Where(s => s.Value.Any(p => wanted.ContainsKey(p.DeviceId))).ToList();
                var ids = about.Select(s => s.Key).ToList();
                var earlier = ids.Count == 0 ? [] : await db.UserNotifications.AsNoTracking()
                    .Where(n => n.UserId == person.Key && n.SubjectId != null && ids.Contains(n.SubjectId.Value))
                    .OrderBy(n => n.CreatedAt).ToListAsync(ct);

                foreach (var (subject, parts) in about)
                {
                    var mine = parts.Where(p => wanted.ContainsKey(p.DeviceId)).ToList();
                    var prior = earlier.Where(n => n.SubjectId == subject).ToList();
                    if (Alarm(person.Key, subject, mine, prior, wanted, byId, see, now) is { } line) told.Add(line);
                }

                foreach (var change in changes)
                {
                    if (!wanted.TryGetValue(change.DeviceId, out var want) || (want.Events & BitFor(change.Kind)) == 0)
                        continue;
                    // Health and state are for those given the tower, as everywhere else.
                    if (!see.Mine(change.DeviceId)) continue;
                    told.Add(Line(person.Key, change, byId[change.DeviceId].Name, now));
                }
            }
        }

        db.UserNotifications.AddRange(told);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
        {
            // Usually another instance told the same thing at the same moment. The next run looks again.
            logger.LogInformation(ex, "Notifications collided; they will be looked at again.");
            db.ChangeTracker.Clear();
            return new Evaluation(0, true);
        }

        var shown = told.Where(n => !n.Muted).ToList();
        // A simulation stays in the platform's own inbox: nothing about it is sent anywhere.
        await DeliverAsync(shown.Where(n => !DemoData.IsDemo(n.DeviceId)).ToList(), ct);
        db.ChangeTracker.Clear();
        return new Evaluation(shown.Count, follows.Count > 0 || heardLately);
    }

    public Task<int> ForgetOldAsync(CancellationToken ct)
    {
        var before = DateTime.UtcNow - KeptFor;
        // However old, what is about an alarm still on is kept: it is pinned until the alarm ends.
        return db.UserNotifications.Where(n => n.CreatedAt < before
                && !db.IncidentTowers.Any(p => p.IncidentId == n.SubjectId && p.IsActive)
                && !db.AlertEvents.Any(a => a.Id == n.SubjectId && a.ResolvedAt == null))
            .ExecuteDeleteAsync(ct);
    }

    private static FollowEvents BitFor(NotificationKind kind) => kind switch
    {
        NotificationKind.NotHeard or NotificationKind.HeardAgain => FollowEvents.Connection,
        NotificationKind.Fault or NotificationKind.FaultCleared => FollowEvents.Fault,
        NotificationKind.Disarmed or NotificationKind.Armed => FollowEvents.Disarmed,
        _ => FollowEvents.None
    };

    private static UserNotification Line(Guid user, Change change, string tower, DateTime now)
    {
        var (title, body) = change.Kind switch
        {
            NotificationKind.NotHeard => ($"Not heard from: {tower}",
                "Its state is not known. It may or may not be working."),
            NotificationKind.HeardAgain => ($"Heard from again: {tower}", "A new report has arrived."),
            NotificationKind.Fault => ($"Fault reported: {tower}", change.Detail ?? "A health check failed."),
            NotificationKind.FaultCleared => ($"Fault no longer reported: {tower}",
                $"Its latest health report passes: {change.Detail}."),
            NotificationKind.Disarmed => ($"Disarmed: {tower}", "It is not watching for water."),
            _ => ($"Armed again: {tower}", "It reported that it is armed.")
        };
        // A made-up fault or silence is labelled like a made-up alarm.
        if (DemoData.IsDemo(change.DeviceId)) title = DemoData.SimulationPrefix + title;
        return new UserNotification
        {
            Id = Guid.CreateVersion7(), UserId = user, DeviceId = change.DeviceId, Kind = change.Kind,
            Title = Fit(title, 300), Body = Fit(body, 600), OccurredAt = change.At, CreatedAt = now,
            DedupKey = $"w:{change.DeviceId:N}:{change.Number}:{(byte)change.Kind}"
        };
    }

    /// <summary>What, if anything, to tell one person about one alarm now.</summary>
    private static UserNotification? Alarm(
        Guid user, Guid subject, List<Part> mine, List<UserNotification> prior,
        Dictionary<Guid, (FollowEvents Events, DateTime Since)> wanted, Dictionary<Guid, Device> devices,
        TowerVisibility see, DateTime now)
    {
        var last = prior.LastOrDefault();
        var started = last?.Kind is NotificationKind.Alarm or NotificationKind.Drill;
        var active = mine.Where(p => p.Active).ToList();
        var parts = active.Count > 0 ? active : mine;
        var drill = parts.All(p => p.Drill);
        var events = parts.Aggregate(FollowEvents.None, (all, p) => all | wanted[p.DeviceId].Events);
        var first = parts.OrderBy(p => p.StartedAt).First();
        var tower = devices[first.DeviceId].Name;
        var others = parts.Count == 1 ? "" : $" and {parts.Count - 1} more";

        NotificationKind kind;
        bool muted;
        string title, body;
        DateTime at;
        if (active.Count > 0)
        {
            // Told once; again after it ended, or when what was a drill turns out to be real.
            var again = last is null || !started || last.Kind == NotificationKind.Drill && !drill;
            if (!again) return null;
            kind = drill ? NotificationKind.Drill : NotificationKind.Alarm;
            muted = (events & (drill ? FollowEvents.Drill : FollowEvents.Alarm)) == 0;
            // Nothing was told and nothing is wanted: leave no line, so that asking later still tells.
            if (muted && last is null) return null;
            title = drill ? $"Drill (not a real alarm): {tower}{others}" : $"{first.Title}: {tower}{others}";
            body = first.Cause ?? "Cause not known";
            at = first.StartedAt;
        }
        else
        {
            var ended = mine.Max(p => p.EndedAt);
            if (ended is null || now - ended > News) return null;
            if (started)
            {
                muted = (events & (drill ? FollowEvents.Drill : FollowEvents.AlarmEnded)) == 0;
                title = drill ? $"Drill ended: {tower}{others}" : $"{first.Title} ended: {tower}{others}";
                body = "Cleared at the tower. This is not an all clear for the area.";
            }
            else
            {
                // It started and ended before anyone was told it had started.
                if (last is not null || ended < mine.Min(p => wanted[p.DeviceId].Since)) return null;
                if ((events & (drill ? FollowEvents.Drill : FollowEvents.Alarm | FollowEvents.AlarmEnded)) == 0)
                    return null;
                muted = false;
                title = drill ? $"Drill (already ended): {tower}{others}" : $"{first.Title} (already ended): {tower}{others}";
                body = $"{first.Cause ?? "Cause not known"}. It was over before River Sentry heard of it starting.";
            }
            kind = drill ? NotificationKind.DrillEnded : NotificationKind.AlarmEnded;
            at = ended.Value;
        }

        return new UserNotification
        {
            Id = Guid.CreateVersion7(), UserId = user, DeviceId = first.DeviceId, Kind = kind, SubjectId = subject,
            Title = Fit(title, 300), Body = Fit(body, 600), OccurredAt = at, CreatedAt = now, Muted = muted,
            ReadAt = muted ? now : null,
            Verified = see.Told(first.DeviceId) ? first.Verified : null,
            DedupKey = $"s:{subject:N}:{(byte)kind}:{prior.Count}"
        };
    }

    private static string Fit(string text, int length) => text.Length <= length ? text : text[..length];

    /// <summary>Alarms going on, and those that ended within a day: incidents and the older kind of alert.</summary>
    private async Task<Dictionary<Guid, List<Part>>> SubjectsAsync(
        Dictionary<Guid, Device> devices, DateTime now, CancellationToken ct)
    {
        var since = now - News;
        var rows = await db.IncidentTowers.AsNoTracking().Include(p => p.Incident)
            .Where(p => p.IsActive || p.OnReceivedAt >= since || p.OffReceivedAt >= since || p.EndedByReportAt >= since)
            .ToListAsync(ct);
        // The whole incident, so that one tower ending does not end it for someone following another.
        var incidents = rows.Select(p => p.IncidentId).Distinct().ToList();
        var parts = incidents.Count == 0 ? [] : await db.IncidentTowers.AsNoTracking()
            .Where(p => incidents.Contains(p.IncidentId)).ToListAsync(ct);

        var result = parts.GroupBy(p => p.IncidentId).ToDictionary(g => g.Key, g => g.Select(p =>
        {
            var drill = TowerIngestService.IsDrill(p.AlarmKind, p.Reality);
            var cause = p.OnSequence is null ? null : (TowerCause)p.Cause switch
            {
                TowerCause.WaterSensor => $"Water detected at {devices[p.DeviceId].Name}",
                TowerCause.Relay => "Set off by another tower",
                TowerCause.Phone => "Started from a phone",
                TowerCause.Cloud => "Started from River Sentry",
                TowerCause.Timer => "Started by a timer",
                TowerCause.Restart => "Resumed after a restart",
                _ => "Cause not known"
            };
            var ended = p.IsActive ? null : p.EndedByReportAt ?? p.OffAt ?? p.OffReceivedAt;
            return new Part(p.DeviceId, p.IsActive, drill,
                (DemoData.IsDemo(p.DeviceId) ? DemoData.SimulationPrefix : "")
                    + LiveViews.Title((TowerAlarmKind)p.AlarmKind, drill), cause,
                p.OnAt ?? p.OnReceivedAt ?? p.OffReceivedAt ?? now, ended, p.Verified);
        }).ToList());

        var alerts = await db.AlertEvents.AsNoTracking()
            .Where(a => a.ResolvedAt == null || a.ResolvedAt >= since).ToListAsync(ct);
        foreach (var a in alerts)
            result[a.Id] =
            [
                new Part(a.DeviceId, a.ResolvedAt == null, false,
                    a.AlarmType == AlarmType.HighWaterAlarm ? "High water alarm" : "Flood warning",
                    a.Description, a.TriggeredAt, a.ResolvedAt, null)
            ];
        return result;
    }

    /// <summary>Notes what changed in each reporting tower, in the history and in what was last seen.</summary>
    private async Task<(List<Change> Changes, bool HeardLately)> WatchAsync(
        List<Device> devices, DateTime now, CancellationToken ct)
    {
        var reporting = devices.Where(d => d.ReportsState).ToList();
        var latest = await ReportTrust.LatestAsync(db,
            reporting.Where(d => d.LastIngestAt != null).Select(d => d.Id).ToList(), ct);
        var watches = await db.TowerWatches.ToDictionaryAsync(w => w.DeviceId, ct);
        var changes = new List<Change>();
        var heardLately = false;

        foreach (var device in reporting)
        {
            var report = latest.GetValueOrDefault(device.Id)?.Shown;
            var heard = report is null || device.LastStatusAt > report.MeasuredAt
                ? device.LastStatusAt
                : report.MeasuredAt;
            if (heard is not { } last) continue;
            var silent = !ReportedState.IsFresh(last, now);
            heardLately |= !silent;

            if (!watches.TryGetValue(device.Id, out var watch))
            {
                // First seen already long silent: that is how things stand, not something that just happened.
                watch = new TowerWatch
                {
                    DeviceId = device.Id, Silent = silent, FaultMask = silent ? report?.FaultMask ?? 0 : 0
                };
                db.TowerWatches.Add(watch);
            }

            void Note(NotificationKind kind, DateTime at, TowerHistoryKind? history, long faults = 0, string? detail = null)
            {
                changes.Add(new Change(device.Id, kind, ++watch.Changes, at, detail));
                if (history is { } what)
                    db.TowerHistory.Add(new TowerHistory
                    {
                        Id = Guid.CreateVersion7(), DeviceId = device.Id, Kind = what, At = at, FaultMask = faults
                    });
            }

            var at = ReportedState.AsUtc(last);
            if (silent && !watch.Silent)
                Note(NotificationKind.NotHeard, at + ReportedState.StaleAfter, TowerHistoryKind.Offline);
            else if (!silent && watch.Silent)
                Note(NotificationKind.HeardAgain, at, TowerHistoryKind.Online);
            watch.Silent = silent;

            // Only a current report changes what is said of faults and arming.
            if (silent || report is null || !ReportedState.IsFresh(report.MeasuredAt, now)) continue;
            if (report.HealthFormat == 1)
            {
                var added = report.FaultMask & ~watch.FaultMask;
                if (added != 0)
                {
                    Note(NotificationKind.Fault, report.MeasuredAt, TowerHistoryKind.FaultRaised, added,
                        EventViews.FaultNames(added));
                    watch.FaultMask = report.FaultMask;
                }
                else if (report.FaultMask != 0)
                {
                    watch.FaultMask = report.FaultMask;
                }
                // Gone only when the tower passes, not when it merely could not check.
                else if (watch.FaultMask != 0 && LiveViews.Overall(report) == "ok")
                {
                    Note(NotificationKind.FaultCleared, report.MeasuredAt, TowerHistoryKind.FaultCleared,
                        watch.FaultMask, EventViews.FaultNames(watch.FaultMask));
                    watch.FaultMask = 0;
                }
            }

            var state = (TowerState)report.State;
            if (state == TowerState.Disarmed && !watch.Disarmed)
            {
                Note(NotificationKind.Disarmed, report.MeasuredAt, null);
                watch.Disarmed = true;
            }
            else if (state == TowerState.Armed && watch.Disarmed)
            {
                Note(NotificationKind.Armed, report.MeasuredAt, null);
                watch.Disarmed = false;
            }
        }
        return (changes, heardLately);
    }

    private async Task DeliverAsync(List<UserNotification> told, CancellationToken ct)
    {
        if (!channels.Any() || told.Count == 0) return;
        var ids = told.Select(n => n.UserId).Distinct().ToList();
        var users = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, ct);
        foreach (var notification in told)
        foreach (var channel in channels)
        {
            try
            {
                await channel.SendAsync(users[notification.UserId], notification, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning(ex, "A notification could not be sent by {Channel}.", channel.Key);
            }
        }
    }
}
