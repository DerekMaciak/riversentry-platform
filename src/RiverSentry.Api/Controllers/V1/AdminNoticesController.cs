using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RiverSentry.Application.Services;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Domain;
using RiverSentry.Domain.Entities;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Api.Controllers.V1;

/// <summary>What administrators must be told: tower keys that were replaced or revoked.</summary>
[Route("api/v1/admin-notices")]
public sealed class AdminNoticesController(RiverSentryDbContext db, PermissionService permissions)
    : V1Controller(db, permissions)
{
    /// <summary>Those the caller has not acknowledged, newest first.</summary>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<AdminNoticeDto>>> List(CancellationToken ct)
    {
        if (await RefuseAsync(PermissionService.Platform(await AccessAsync()), "AdminNotice", null) is { } no)
            return no;

        var user = UserId;
        var rows = await Db.AdminNotices.AsNoTracking()
            .Where(n => !Db.AdminNoticeAcknowledgements.Any(a => a.NoticeId == n.Id && a.UserId == user))
            .OrderByDescending(n => n.At).Take(100).ToListAsync(ct);
        var by = rows.Select(n => n.ByUserId).Distinct().ToList();
        var names = await Db.Users.AsNoTracking().Where(u => by.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => Blank(u.DisplayName) ?? Blank(u.Email), ct);

        return rows.Select(n => new AdminNoticeDto(n.Id, ReportedState.AsUtc(n.At), n.Kind, n.DeviceId, n.TowerName,
            n.PermanentId, n.KeyId, names.GetValueOrDefault(n.ByUserId), n.Reason)).ToList();
    }

    [HttpPost("{id:guid}/acknowledge")]
    public async Task<IActionResult> Acknowledge(Guid id, CancellationToken ct)
    {
        if (await RefuseAsync(PermissionService.Platform(await AccessAsync()), "AdminNotice", id) is { } no)
            return no;

        var user = UserId;
        if (!await Db.AdminNotices.AnyAsync(n => n.Id == id, ct)) return NotFound();
        if (await Db.AdminNoticeAcknowledgements.AnyAsync(a => a.NoticeId == id && a.UserId == user, ct))
            return NoContent();

        Db.AdminNoticeAcknowledgements.Add(new AdminNoticeAcknowledgement
        {
            Id = Guid.CreateVersion7(), NoticeId = id, UserId = user, At = DateTime.UtcNow
        });
        await Db.SaveChangesAsync(ct);
        return NoContent();
    }
}
