using Microsoft.EntityFrameworkCore;
using RiverSentry.Api.Monitoring;
using RiverSentry.Api.Services;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Contracts.Ingest;
using RiverSentry.Domain;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;
using RiverSentry.Infrastructure.Data;
using RiverSentry.Infrastructure.Ingest;

namespace RiverSentry.Api.Notifications;

/// <summary>
/// The inbox as people read it: the stored lines grouped into one entry per incident, with what is true now
/// worked out from the towers rather than from the last line. Only towers the caller can see are used.
/// </summary>
public sealed class NotificationFeed(RiverSentryDbContext db)
{
    /// <summary>The newest updates sent inside one entry.</summary>
    private const int UpdatesShown = 20;

    public sealed record Line(
        Guid Id, Guid DeviceId, NotificationKind Kind, Guid? SubjectId, DateTime CreatedAt, DateTime? ReadAt,
        bool? Verified);

    /// <summary>Lines, oldest first.</summary>
    public sealed record Group(List<Line> Lines)
    {
        public Line Latest => Lines[^1];
        public string Category => CategoryOf(Lines[0].Kind);
        public int Unread => Lines.Count(l => l.ReadAt is null);
    }

    private sealed record AlarmPart(Guid DeviceId, string Title, bool Drill, bool Active, bool Verified);

    public static string CategoryOf(NotificationKind kind) => kind switch
    {
        NotificationKind.Alarm or NotificationKind.Drill or NotificationKind.AlarmEnded
            or NotificationKind.DrillEnded => "alarm",
        NotificationKind.RemoteRequested or NotificationKind.RemoteDisabled or NotificationKind.RemoteEnabled
            or NotificationKind.RemoteSilenced or NotificationKind.RemoteProblem => "admin",
        _ => "fault"
    };

    /// <summary>
    /// An incident is one group. Other lines group by tower and matter until it is reported over; remote commands
    /// group from the request, or for a day.
    /// </summary>
    public static List<Group> GroupLines(IEnumerable<Line> lines)
    {
        var groups = new List<Group>();
        var incidents = new Dictionary<Guid, Group>();
        var spells = new Dictionary<(Guid, int), Group>();
        foreach (var line in lines.OrderBy(l => l.CreatedAt).ThenBy(l => l.Id))
        {
            Group? group;
            if (CategoryOf(line.Kind) == "alarm")
            {
                var subject = line.SubjectId ?? line.Id;
                if (!incidents.TryGetValue(subject, out group)) groups.Add(incidents[subject] = group = new Group([]));
            }
            else
            {
                var matter = Matter(line.Kind);
                var key = (line.DeviceId, matter);
                var over = !spells.TryGetValue(key, out group)
                    || group.Latest.Kind is NotificationKind.FaultCleared or NotificationKind.HeardAgain
                        or NotificationKind.Armed
                    || matter == 3 && (line.Kind == NotificationKind.RemoteRequested
                        || line.CreatedAt - group.Latest.CreatedAt > TimeSpan.FromDays(1));
                if (over) groups.Add(spells[key] = group = new Group([]));
            }
            group!.Lines.Add(line);
        }
        return groups;

        static int Matter(NotificationKind kind) => kind switch
        {
            NotificationKind.Fault or NotificationKind.FaultCleared => 0,
            NotificationKind.NotHeard or NotificationKind.HeardAgain => 1,
            NotificationKind.Disarmed or NotificationKind.Armed => 2,
            _ => 3
        };
    }

    private async Task<List<Line>> LinesAsync(Guid user, TowerVisibility see, CancellationToken ct)
    {
        var ids = see.All.ToList();
        return await db.UserNotifications.AsNoTracking()
            .Where(n => n.UserId == user && !n.Muted && ids.Contains(n.DeviceId))
            .Select(n => new Line(n.Id, n.DeviceId, n.Kind, n.SubjectId, n.CreatedAt, n.ReadAt, n.Verified))
            .ToListAsync(ct);
    }

    /// <summary>The towers' parts in these incidents and older alerts, seen towers only.</summary>
    private async Task<ILookup<Guid, AlarmPart>> AlarmsAsync(
        IReadOnlyList<Group> groups, TowerVisibility see, CancellationToken ct)
    {
        var subjects = groups.Where(g => g.Category == "alarm" && g.Latest.SubjectId != null)
            .Select(g => g.Latest.SubjectId!.Value).Distinct().ToList();
        var parts = new List<(Guid Subject, AlarmPart Part)>();
        if (subjects.Count > 0)
        {
            var towers = await db.IncidentTowers.AsNoTracking().Where(p => subjects.Contains(p.IncidentId))
                .ToListAsync(ct);
            parts.AddRange(towers.Select(p =>
            {
                var drill = TowerIngestService.IsDrill(p.AlarmKind, p.Reality);
                return (p.IncidentId, new AlarmPart(p.DeviceId,
                    LiveViews.Title((TowerAlarmKind)p.AlarmKind, drill), drill, p.IsActive, p.Verified));
            }));
            var alerts = await db.AlertEvents.AsNoTracking().Where(a => subjects.Contains(a.Id)).ToListAsync(ct);
            parts.AddRange(alerts.Select(a => (a.Id, new AlarmPart(a.DeviceId,
                a.AlarmType == AlarmType.HighWaterAlarm ? "High water alarm" : "Flood warning", false,
                a.ResolvedAt == null, true))));
        }
        return parts.Where(p => see.Sees(p.Part.DeviceId)).ToLookup(p => p.Subject, p => p.Part);
    }

    private static IEnumerable<AlarmPart> PartsOf(Group group, ILookup<Guid, AlarmPart> alarms) =>
        group.Category == "alarm" && group.Latest.SubjectId is { } subject ? alarms[subject] : [];

    public async Task<UnreadDto> UnreadAsync(Guid user, TowerVisibility see, CancellationToken ct)
    {
        var groups = GroupLines(await LinesAsync(user, see, ct));
        var alarms = await AlarmsAsync(groups, see, ct);
        var real = groups.Where(g => PartsOf(g, alarms).Any(p => p is { Active: true, Drill: false }))
            .OrderByDescending(g => g.Latest.CreatedAt).ToList();
        Guid? newest = null;
        string? title = null;
        if (real.Count > 0)
        {
            var id = newest = real[0].Latest.Id;
            title = await db.UserNotifications.Where(n => n.Id == id).Select(n => n.Title).FirstOrDefaultAsync(ct);
        }
        return new UnreadDto(groups.Sum(g => g.Unread), groups.Count(g => g.Unread > 0), real.Count, newest, title);
    }

    /// <summary>Marks the entry holding this line as read, up to this line: nothing that arrived later.</summary>
    public async Task<bool> ReadEntryAsync(Guid user, TowerVisibility see, Guid line, CancellationToken ct)
    {
        var group = GroupLines(await LinesAsync(user, see, ct)).FirstOrDefault(g => g.Lines.Any(l => l.Id == line));
        if (group is null) return false;
        var upTo = group.Lines.First(l => l.Id == line).CreatedAt;
        var ids = group.Lines.Where(l => l.ReadAt is null && l.CreatedAt <= upTo).Select(l => l.Id).ToList();
        var now = DateTime.UtcNow;
        foreach (var row in await db.UserNotifications.Where(n => n.UserId == user && ids.Contains(n.Id))
                     .ToListAsync(ct))
            row.ReadAt = now;
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <param name="tab">all, unread, alarms, faults or admin.</param>
    public async Task<NotificationFeedDto> ReadAsync(
        Guid user, TowerVisibility see, string tab, Guid? familyId, Guid? areaId, int page, int pageSize,
        NotificationChannelsDto channels, CancellationToken ct)
    {
        var at = DateTime.UtcNow;
        var groups = GroupLines(await LinesAsync(user, see, ct));
        var alarms = await AlarmsAsync(groups, see, ct);
        var active = groups.Where(g => PartsOf(g, alarms).Any(p => p.Active))
            .OrderBy(g => PartsOf(g, alarms).Where(p => p.Active).All(p => p.Drill))
            .ThenByDescending(g => g.Latest.CreatedAt).ToList();

        // What can be filtered by: the families and areas of the towers in the caller's own lines.
        var lineTowers = groups.SelectMany(g => g.Lines).Select(l => l.DeviceId).Distinct().ToList();
        var familyOf = await db.Devices.AsNoTracking()
            .Where(d => lineTowers.Contains(d.Id) && d.FamilyId != null && d.Family!.IsActive)
            .Select(d => new { d.Id, FamilyId = d.FamilyId!.Value, d.Family!.Name })
            .ToDictionaryAsync(d => d.Id, ct);
        var familyIds = familyOf.Values.Select(f => f.FamilyId).Distinct().ToList();
        var links = await db.AreaFamilies.AsNoTracking()
            .Where(l => familyIds.Contains(l.FamilyId) && l.Area.IsActive)
            .Select(l => new { l.AreaId, l.Area.Name, l.FamilyId }).ToListAsync(ct);
        var inArea = areaId is { } area ? links.Where(l => l.AreaId == area).Select(l => l.FamilyId).ToHashSet() : null;

        bool InScope(Group g) => familyId is null && inArea is null || g.Lines.Any(l =>
            familyOf.TryGetValue(l.DeviceId, out var f)
            && (familyId is null || f.FamilyId == familyId) && (inArea is null || inArea.Contains(f.FamilyId)));

        var pinned = active.ToHashSet();
        var matching = groups.Where(g => !pinned.Contains(g) && InScope(g) && tab switch
        {
            "unread" => g.Unread > 0,
            "alarms" => g.Category == "alarm",
            "faults" => g.Category == "fault",
            "admin" => g.Category == "admin",
            _ => true
        }).OrderByDescending(g => g.Latest.CreatedAt).ThenByDescending(g => g.Latest.Id).ToList();

        var size = Math.Clamp(pageSize, 1, 100);
        var number = Math.Clamp(page, 1, 1000);
        var shown = matching.Skip((number - 1) * size).Take(size).ToList();
        var entries = await EntriesAsync([.. active, .. shown], alarms, see, at, ct);

        return new NotificationFeedDto(at, number, matching.Count > number * size, groups.Sum(g => g.Unread),
            entries.Take(active.Count).ToList(), entries.Skip(active.Count).ToList(),
            familyOf.Values.Select(f => new MonitorGroupDto(f.FamilyId, f.Name)).Distinct().OrderBy(f => f.Name)
                .ToList(),
            links.Select(l => new MonitorGroupDto(l.AreaId, l.Name)).Distinct().OrderBy(a => a.Name).ToList(),
            channels);
    }

    private async Task<List<NotificationEntryDto>> EntriesAsync(
        List<Group> groups, ILookup<Guid, AlarmPart> alarms, TowerVisibility see, DateTime now, CancellationToken ct)
    {
        var rowIds = groups.SelectMany(g => g.Lines.TakeLast(UpdatesShown)).Select(l => l.Id).ToList();
        var rows = await db.UserNotifications.AsNoTracking().Where(n => rowIds.Contains(n.Id))
            .ToDictionaryAsync(n => n.Id, ct);
        var towerIds = groups.Select(g => g.Latest.DeviceId)
            .Concat(groups.SelectMany(g => PartsOf(g, alarms)).Select(p => p.DeviceId)).Distinct().ToList();
        var devices = await db.Devices.AsNoTracking().Include(d => d.ProductType).Where(d => towerIds.Contains(d.Id))
            .ToDictionaryAsync(d => d.Id, ct);
        var watches = await db.TowerWatches.AsNoTracking().Where(w => towerIds.Contains(w.DeviceId))
            .ToDictionaryAsync(w => w.DeviceId, ct);
        var reports = await ReportTrust.LatestAsync(db,
            devices.Values.Where(d => d.LastIngestAt != null).Select(d => d.Id).ToList(), ct);

        // As the evaluator reads it: nothing recent means the state now is not known.
        bool Current(Guid id)
        {
            if (!devices.TryGetValue(id, out var device) || !device.ReportsState) return false;
            var report = reports.GetValueOrDefault(id)?.Shown;
            var heard = report is null || device.LastStatusAt > report.MeasuredAt
                ? device.LastStatusAt
                : report.MeasuredAt;
            return ReportedState.IsFresh(heard, now);
        }

        static DateTime Utc(DateTime time) => ReportedState.AsUtc(time);

        var result = new List<NotificationEntryDto>();
        foreach (var group in groups)
        {
            var updates = group.Lines.TakeLast(UpdatesShown).Reverse().Where(l => rows.ContainsKey(l.Id))
                .Select(l => rows[l.Id])
                .Select(n => new NotificationDto(n.Id, KindName(n.Kind), n.DeviceId, n.Title, n.Body,
                    Utc(n.OccurredAt), Utc(n.CreatedAt), n.ReadAt is { } read ? Utc(read) : null,
                    group.Category == "alarm" ? n.SubjectId : null, n.Verified))
                .ToList();
            if (updates.Count == 0) continue;

            var latest = group.Latest;
            var title = updates[0].Title;
            var body = updates[0].Body;
            var towerId = latest.DeviceId;
            var drill = latest.Kind is NotificationKind.Drill or NotificationKind.DrillEnded;
            var unverified = group.Lines.Any(l => l.Verified == false);
            string state;

            if (group.Category == "alarm")
            {
                var parts = PartsOf(group, alarms).ToList();
                var on = parts.Where(p => p.Active).ToList();
                if (parts.Count == 0)
                {
                    state = "notKnown";
                    body = "Whether it is still on is not known.";
                }
                else
                {
                    // What it is now, not what the last line called it: a drill may have turned real.
                    var telling = on.Count > 0 ? on : parts;
                    drill = telling.All(p => p.Drill);
                    var first = telling.OrderBy(p => p.Drill).First();
                    towerId = first.DeviceId;
                    var name = devices.GetValueOrDefault(towerId)?.Name ?? "a tower";
                    var others = telling.Count == 1 ? "" : $" and {telling.Count - 1} more";
                    if (on.Count > 0)
                    {
                        state = on.All(p => Current(p.DeviceId)) ? "on" : "onNotCurrent";
                        title = $"{first.Title}{(drill ? " (not a real alarm)" : "")}: {name}{others}";
                        body = updates.FirstOrDefault(u => u.Kind == (drill ? "drill" : "alarm"))?.Body
                            ?? "Open the tower for the cause.";
                        unverified |= on.Any(p => !p.Verified && see.Told(p.DeviceId)
                            && devices.GetValueOrDefault(p.DeviceId)?.ReportsState == true);
                    }
                    else
                    {
                        state = "ended";
                        title = $"{first.Title} ended: {name}{others}";
                        body = "Ended at the tower. This is not an all clear for the area.";
                    }
                }
            }
            else if (group.Category == "admin")
            {
                state = "info";
            }
            else
            {
                var watch = watches.GetValueOrDefault(latest.DeviceId);
                state = latest.Kind switch
                {
                    NotificationKind.FaultCleared or NotificationKind.HeardAgain or NotificationKind.Armed => "cleared",
                    NotificationKind.Fault when Current(latest.DeviceId) && watch is { FaultMask: not 0 } => "open",
                    NotificationKind.Disarmed when Current(latest.DeviceId) && watch is { Disarmed: true } => "open",
                    _ => "notKnown"
                };
            }

            result.Add(new NotificationEntryDto(latest.Id, group.Category, state, drill, title, body, towerId,
                updates[0].OccurredAt, updates[0].CreatedAt, group.Unread,
                unverified ? false : group.Lines.Any(l => l.Verified == true) ? true : null, updates));
        }
        return result;
    }

    public static string KindName(NotificationKind kind)
    {
        var text = kind.ToString();
        return char.ToLowerInvariant(text[0]) + text[1..];
    }
}
