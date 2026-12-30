using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RiverSentry.Api.Credentials;
using RiverSentry.Api.Security;
using RiverSentry.Application.Services;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Domain.Entities;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Api.Controllers.V1;

/// <summary>River Sentry administrators only.</summary>
[Route("api/v1/users")]
public sealed class UsersController(
    RiverSentryDbContext db, PermissionService permissions, PhoneCredentialService credentials)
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
            u.IsPlatformAdmin, u.CreatedAt, u.IsPlatformTechnician)).ToList();
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<UserDto>> Get(Guid id, CancellationToken ct)
    {
        if (await RefuseAsync(PermissionService.Platform(await AccessAsync()), "AppUser", id) is { } refused)
            return refused;

        var user = await Db.Users.AsNoTracking()
            .SingleOrDefaultAsync(u => u.Id == id && !u.ExternalId.StartsWith("deleted:"), ct);
        return user is null
            ? NotFound()
            : new UserDto(user.Id, SignedInUserMiddleware.RealEmail(user.Email), user.DisplayName,
                user.IsPlatformAdmin, user.CreatedAt, user.IsPlatformTechnician);
    }

    /// <summary>Everything one person currently has been given.</summary>
    [HttpGet("{id:guid}/grants")]
    public async Task<ActionResult<IReadOnlyList<GrantDto>>> Grants(Guid id, CancellationToken ct)
    {
        if (await RefuseAsync(PermissionService.Platform(await AccessAsync()), "AppUser", id) is { } refused)
            return refused;

        return Ok(await GrantsController.ToDtosAsync(
            Db.AccessGrants.Where(g => g.UserId == id && g.RevokedAt == null), ct));
    }

    /// <summary>Who may register and revoke tower identity keys, besides administrators.</summary>
    [HttpPut("{id:guid}/platform-technician")]
    public async Task<IActionResult> SetPlatformTechnician(
        Guid id, SetPlatformTechnicianRequest request, CancellationToken ct)
    {
        if (await RefuseAsync(PermissionService.Platform(await AccessAsync()), "AppUser", id) is { } refused)
            return refused;

        var user = await Db.Users.SingleOrDefaultAsync(u => u.Id == id && !u.ExternalId.StartsWith("deleted:"), ct);
        if (user is null) return NotFound();

        user.IsPlatformTechnician = request.IsPlatformTechnician!.Value;
        return await SaveStaffAsync(user, ct);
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
        return await SaveStaffAsync(user, ct);
    }

    /// <summary>Someone who is no longer River Sentry staff loses their technician certificates with the role.</summary>
    private async Task<IActionResult> SaveStaffAsync(AppUser user, CancellationToken ct)
    {
        IReadOnlyList<PhoneCredential> revoked = [];
        if (!user.IsPlatformAdmin && !user.IsPlatformTechnician)
            revoked = await credentials.RevokeForUserAsync(
                user.Id, PhoneCredentialKind.Technician, UserId, "No longer River Sentry staff", ct);
        await Db.SaveChangesAsync(ct);

        var now = DateTime.UtcNow;
        return revoked.Any(c => credentials.Unlisted(c, now))
            ? Clash("The role was removed. " + PhoneCredentialService.NotOnListWarning)
            : NoContent();
    }
}
