using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RiverSentry.Api.Credentials;
using RiverSentry.Api.Security;
using RiverSentry.Application.Services;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Api.Controllers.V1;

[Route("api/v1/me")]
public sealed class MeController(
    RiverSentryDbContext db, PermissionService permissions, PhoneCredentialService credentials)
    : V1Controller(db, permissions)
{
    [HttpGet]
    public async Task<ActionResult<MeDto>> Get(CancellationToken ct)
    {
        var user = await Db.Users.AsNoTracking().SingleAsync(u => u.Id == UserId, ct);
        var grants = await GrantsController.ToDtosAsync(
            Db.AccessGrants.Where(g => g.UserId == user.Id && g.RevokedAt == null), ct);

        return new MeDto(user.Id, SignedInUserMiddleware.RealEmail(user.Email), user.DisplayName,
            user.IsPlatformAdmin, grants, user.IsPlatformTechnician);
    }

    /// <summary>
    /// Removes the person's data and access. The row stays, emptied, because the history of who was
    /// granted what points to it.
    /// </summary>
    [HttpDelete]
    public async Task<ActionResult<AccountDeletedDto>> Delete(CancellationToken ct)
    {
        var id = UserId;
        var user = await Db.Users.SingleAsync(u => u.Id == id, ct);

        if (user.IsPlatformAdmin && !await Db.Users.AnyAsync(u => u.IsPlatformAdmin && u.Id != id, ct))
        {
            await Refusals.RecordAsync(HttpContext, "AppUser", id.ToString(), "The only River Sentry administrator");
            return Clash("You are the only River Sentry administrator. Appoint another one first.");
        }

        foreach (var grant in await Db.AccessGrants.Where(g => g.UserId == id && g.RevokedAt == null).ToListAsync(ct))
        {
            grant.RevokedAt = DateTime.UtcNow;
            grant.RevokedByUserId = id;
        }

        Db.Subscriptions.RemoveRange(await Db.Subscriptions.Where(s => s.UserId == id).ToListAsync(ct));
        Db.Follows.RemoveRange(await Db.Follows.Where(f => f.UserId == id).ToListAsync(ct));
        Db.UserNotifications.RemoveRange(await Db.UserNotifications.Where(n => n.UserId == id).ToListAsync(ct));
        Db.DeviceRegistrations.RemoveRange(await Db.DeviceRegistrations.Where(r => r.UserId == id).ToListAsync(ct));

        // Their phones stop renewing and go on the revocation list; the rows stay, without the personal data.
        await credentials.RevokeForUserAsync(id, null, id, "Account deleted", ct);
        foreach (var phone in await Db.PhoneCredentials.Where(c => c.UserId == id).ToListAsync(ct))
        {
            phone.DeviceName = "Removed";
            phone.Attestation = null;
        }

        user.ExternalId = $"deleted:{id}";
        user.Email = $"{id}@deleted.invalid";
        user.DisplayName = null;
        user.IsPlatformAdmin = false;
        user.IsPlatformTechnician = false;
        user.LastLoginAt = null;

        await Db.SaveChangesAsync(ct);
        return new AccountDeletedDto(PersonalDataRemoved: true, SignInAccountRemoved: false);
    }
}
