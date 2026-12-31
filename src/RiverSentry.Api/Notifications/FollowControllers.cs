using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RiverSentry.Api.Controllers.V1;
using RiverSentry.Api.Monitoring;
using RiverSentry.Application.Services;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Domain;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Api.Notifications;

/// <summary>What the caller asked to be told about. Following gives no access: only what they may see is told.</summary>
[Route("api/v1/follows")]
public sealed class FollowsController(
    RiverSentryDbContext db, PermissionService permissions, PublicListing listing,
    FollowEntitlements entitlements, NotificationSignal signal)
    : V1Controller(db, permissions)
{
    [HttpGet]
    public async Task<IReadOnlyList<FollowDto>> List(CancellationToken ct)
    {
        var see = await TowerVisibility.ReadAsync(Db, listing, await AccessAsync(), ct);
        var follows = await Db.Follows.AsNoTracking().Where(f => f.UserId == UserId).OrderBy(f => f.CreatedAt)
            .ToListAsync(ct);
        var result = new List<FollowDto>();
        foreach (var f in follows) result.Add(await ToDtoAsync(f, see, ct));
        return result;
    }

    /// <summary>Follows, or changes the choice for something already followed.</summary>
    [HttpPut]
    public async Task<ActionResult<FollowDto>> Put(FollowRequest request, CancellationToken ct)
    {
        if (new[] { request.TowerId, request.FamilyId, request.AreaId }.Count(x => x is not null) != 1)
            return Invalid("Choose one tower, family or area.");

        var events = FollowEvents.Default;
        if (request.Events is not null)
        {
            events = FollowEvents.None;
            foreach (var name in request.Events)
            {
                if (!Names.TryGetValue(name, out var bit)) return Invalid("Unknown kind of notification.");
                events |= bit;
            }
            if (events == FollowEvents.None) return Invalid("Choose at least one thing to be told about, or unfollow.");
        }

        var access = await AccessAsync();
        var see = await TowerVisibility.ReadAsync(Db, listing, access, ct);
        var (scope, id) = request.TowerId is { } t ? ("Device", t)
            : request.FamilyId is { } fa ? ("Family", fa) : ("Area", request.AreaId!.Value);
        if (await NameAsync(request.TowerId, request.FamilyId, request.AreaId, see, ct) is null)
            return (await RefuseAsync(Permit.Hidden, scope, id))!;

        var mine = Db.Follows.Where(f => f.UserId == UserId);
        var follow = await mine.FirstOrDefaultAsync(f => request.TowerId != null ? f.DeviceId == request.TowerId
            : request.FamilyId != null ? f.FamilyId == request.FamilyId : f.AreaId == request.AreaId, ct);
        if (follow is null)
        {
            if (await entitlements.RefusalAsync(UserId, ct) is { } refusal) return Invalid(refusal);
            follow = new Follow
            {
                Id = Guid.CreateVersion7(), UserId = UserId, DeviceId = request.TowerId, FamilyId = request.FamilyId,
                AreaId = request.AreaId
            };
            Db.Follows.Add(follow);
        }
        follow.Events = events;
        try
        {
            await Db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            return Clash("This was just followed from somewhere else. Read the list again.");
        }

        signal.Nudge();
        return await ToDtoAsync(follow, see, ct);
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var follow = await Db.Follows.SingleOrDefaultAsync(f => f.Id == id && f.UserId == UserId, ct);
        if (follow is null) return NotFound();
        Db.Follows.Remove(follow);
        await Db.SaveChangesAsync(ct);
        return NoContent();
    }

    private static readonly Dictionary<string, FollowEvents> Names = new()
    {
        ["alarm"] = FollowEvents.Alarm, ["alarmEnded"] = FollowEvents.AlarmEnded, ["drill"] = FollowEvents.Drill,
        ["fault"] = FollowEvents.Fault, ["connection"] = FollowEvents.Connection,
        ["disarmed"] = FollowEvents.Disarmed
    };

    private async Task<FollowDto> ToDtoAsync(Follow f, TowerVisibility see, CancellationToken ct)
    {
        var (scope, target) = f.DeviceId is { } d ? ("tower", d)
            : f.FamilyId is { } fa ? ("family", fa) : ("area", f.AreaId!.Value);
        return new FollowDto(f.Id, scope, target, await NameAsync(f.DeviceId, f.FamilyId, f.AreaId, see, ct),
            Names.Where(n => f.Events.HasFlag(n.Value)).Select(n => n.Key).ToList(),
            ReportedState.AsUtc(f.CreatedAt));
    }

    /// <summary>The name of what is followed, or null when the caller may not see it.</summary>
    private async Task<string?> NameAsync(
        Guid? tower, Guid? family, Guid? area, TowerVisibility see, CancellationToken ct)
    {
        var access = see.Access!;
        if (tower is { } t)
            return see.Sees(t) ? await Db.Devices.Where(d => d.Id == t).Select(d => d.Name).FirstOrDefaultAsync(ct) : null;

        if (family is { } f)
        {
            var devices = await Db.Devices.Where(d => d.FamilyId == f).Select(d => d.Id).ToListAsync(ct);
            return access.IsPlatformAdmin || access.Families.ContainsKey(f) || devices.Any(see.Sees)
                ? await Db.Families.Where(x => x.Id == f && x.IsActive).Select(x => x.Name).FirstOrDefaultAsync(ct)
                : null;
        }

        var inside = await Db.Devices
            .Where(d => Db.AreaFamilies.Any(l => l.AreaId == area && l.Family.IsActive && l.FamilyId == d.FamilyId))
            .Select(d => d.Id).ToListAsync(ct);
        return access.IsPlatformAdmin || access.Areas.ContainsKey(area!.Value) || inside.Any(see.Sees)
            ? await Db.Areas.Where(x => x.Id == area && x.IsActive).Select(x => x.Name).FirstOrDefaultAsync(ct)
            : null;
    }
}

/// <summary>The caller's inbox.</summary>
[Route("api/v1/notifications")]
public sealed class NotificationsController(
    RiverSentryDbContext db, PermissionService permissions, PublicListing listing,
    IEnumerable<INotificationChannel> channels, NotificationFeed feed)
    : V1Controller(db, permissions)
{
    [HttpGet]
    public async Task<NotificationPageDto> List(
        int page = 1, int pageSize = 50, bool unreadOnly = false, CancellationToken ct = default)
    {
        var size = Math.Clamp(pageSize, 1, 200);
        var mine = await MineAsync(ct);
        var unread = await mine.CountAsync(n => n.ReadAt == null, ct);
        if (unreadOnly) mine = mine.Where(n => n.ReadAt == null);
        var rows = await mine.OrderByDescending(n => n.CreatedAt).ThenByDescending(n => n.Id)
            .Skip((Math.Clamp(page, 1, 1000) - 1) * size).Take(size + 1).ToListAsync(ct);

        static DateTime Utc(DateTime at) => ReportedState.AsUtc(at);
        var items = rows.Take(size).Select(n => new NotificationDto(
            n.Id, NotificationFeed.KindName(n.Kind), n.DeviceId, n.Title, n.Body, Utc(n.OccurredAt), Utc(n.CreatedAt),
            n.ReadAt is { } read ? Utc(read) : null,
            n.Kind is <= NotificationKind.DrillEnded ? n.SubjectId : null, n.Verified)).ToList();
        return new NotificationPageDto(unread, items, rows.Count > size, Channels());
    }

    /// <summary>One entry per incident, alarms that are on first. Filtered and paged here.</summary>
    [HttpGet("feed")]
    public async Task<ActionResult<NotificationFeedDto>> Feed(
        string tab = "all", Guid? familyId = null, Guid? areaId = null, int page = 1, int pageSize = 20,
        CancellationToken ct = default) =>
        tab is "all" or "unread" or "alarms" or "faults" or "admin"
            ? await feed.ReadAsync(UserId, await SeeAsync(ct), tab, familyId, areaId, page, pageSize, Channels(), ct)
            : Invalid("Unknown tab.");

    /// <summary>Reads the entry this line belongs to, up to this line.</summary>
    [HttpPost("entries/{id:guid}/read")]
    public async Task<IActionResult> ReadEntry(Guid id, CancellationToken ct) =>
        await feed.ReadEntryAsync(UserId, await SeeAsync(ct), id, ct) ? NoContent() : NotFound();

    [HttpGet("unread")]
    public async Task<UnreadDto> Unread(CancellationToken ct) =>
        await feed.UnreadAsync(UserId, await SeeAsync(ct), ct);

    [HttpPost("{id:guid}/read")]
    public async Task<IActionResult> Read(Guid id, CancellationToken ct)
    {
        var line = await Db.UserNotifications.SingleOrDefaultAsync(n => n.Id == id && n.UserId == UserId, ct);
        if (line is null) return NotFound();
        line.ReadAt ??= DateTime.UtcNow;
        await Db.SaveChangesAsync(ct);
        return NoContent();
    }

    /// <param name="before">Only what had arrived by then, so that nothing unseen is marked as seen.</param>
    [HttpPost("read-all")]
    public async Task<IActionResult> ReadAll(DateTime before, CancellationToken ct)
    {
        var upTo = ReportedState.AsUtc(before);
        var now = DateTime.UtcNow;
        await Db.UserNotifications.Where(n => n.UserId == UserId && n.ReadAt == null && n.CreatedAt <= upTo)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.ReadAt, now), ct);
        return NoContent();
    }

    /// <summary>Lines about towers the caller can still see: access that was taken away hides them too.</summary>
    private async Task<IQueryable<UserNotification>> MineAsync(CancellationToken ct)
    {
        var see = await SeeAsync(ct);
        var ids = see.All.ToList();
        var user = UserId;
        return Db.UserNotifications.AsNoTracking().Where(n => n.UserId == user && !n.Muted && ids.Contains(n.DeviceId));
    }

    private async Task<TowerVisibility> SeeAsync(CancellationToken ct) =>
        await TowerVisibility.ReadAsync(Db, listing, await AccessAsync(), ct);

    private NotificationChannelsDto Channels() =>
        new(true, channels.Any(c => c.Key == "push"), channels.Any(c => c.Key == "email"));
}
