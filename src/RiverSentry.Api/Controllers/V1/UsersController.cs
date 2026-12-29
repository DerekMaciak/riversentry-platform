using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RiverSentry.Api.Security;
using RiverSentry.Application.Services;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Api.Controllers.V1;

/// <summary>River Sentry administrators only.</summary>
[Route("api/v1/users")]
public sealed class UsersController(RiverSentryDbContext db, PermissionService permissions)
    : V1Controller(db, permissions)
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<UserDto>>> List(
        string? search, int skip, int take = 50, CancellationToken ct = default)
    {
        if (await RefuseAsync(PermissionService.Platform(await AccessAsync()), "AppUser", null) is { } refused)
            return refused;

        var users = Db.Users.AsNoTracking().Where(u => !u.ExternalId.StartsWith("deleted:"));
        if (Blank(search) is { } text)
            users = users.Where(u => u.Email.Contains(text) || u.DisplayName!.Contains(text));

        var rows = await users.OrderBy(u => u.CreatedAt).Skip(Math.Max(skip, 0)).Take(Math.Clamp(take, 1, 200))
            .ToListAsync(ct);
        return rows.Select(u => new UserDto(u.Id, SignedInUserMiddleware.RealEmail(u.Email), u.DisplayName,
            u.IsPlatformAdmin, u.CreatedAt)).ToList();
    }

    [HttpPut("{id:guid}/platform-admin")]
    public async Task<IActionResult> SetPlatformAdmin(Guid id, SetPlatformAdminRequest request, CancellationToken ct)
    {
        if (await RefuseAsync(PermissionService.Platform(await AccessAsync()), "AppUser", id) is { } refused)
            return refused;

        var user = await Db.Users.SingleOrDefaultAsync(u => u.Id == id && !u.ExternalId.StartsWith("deleted:"), ct);
        if (user is null) return NotFound();

        var make = request.IsPlatformAdmin!.Value;
        if (!make && user.IsPlatformAdmin && !await Db.Users.AnyAsync(u => u.IsPlatformAdmin && u.Id != id, ct))
            return Clash("There must be at least one River Sentry administrator.");

        user.IsPlatformAdmin = make;
        await Db.SaveChangesAsync(ct);
        return NoContent();
    }
}
