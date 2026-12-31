using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RiverSentry.Api.Credentials;
using RiverSentry.Api.Security;
using RiverSentry.Application.Services;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Domain;
using RiverSentry.Domain.Entities;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Api.Controllers.V1.Admin;

/// <summary>
/// Accounts are made by signing in and removed by their owner, and name and email come from the sign-in,
/// so only the River Sentry roles can be changed.
/// </summary>
[Route("api/v1/admin/users")]
public sealed class AdminUsersController(
    RiverSentryDbContext db, PermissionService permissions, PhoneCredentialService credentials)
    : AdminController(db, permissions)
{
    [HttpGet]
    public async Task<ActionResult<PageDto<AdminUserDto>>> List(
        int page, int pageSize, string? sort, bool desc, string? search, string? role, CancellationToken ct)
    {
        if (await RequireAdminAsync("AppUser", null) is { } refused) return refused;

        var users = Present().AsNoTracking();
        if (Blank(search) is { } text)
            users = users.Where(u => u.Email.Contains(text) || u.DisplayName!.Contains(text));
        if (role == "admin") users = users.Where(u => u.IsPlatformAdmin);
        else if (role == "technician") users = users.Where(u => u.IsPlatformTechnician);

        var ordered = sort switch
        {
            "name" => users.By(u => u.DisplayName, desc),
            "email" => users.By(u => u.Email, desc),
            "admin" => users.By(u => u.IsPlatformAdmin, desc),
            "technician" => users.By(u => u.IsPlatformTechnician, desc),
            "signedin" => users.By(u => u.LastLoginAt, desc),
            _ => users.By(u => u.CreatedAt, desc)
        };
        var total = await users.CountAsync(ct);
        var rows = await ordered.ThenBy(u => u.Id).Skip(Skip(page, pageSize)).Take(Size(pageSize)).ToListAsync(ct);
        return new PageDto<AdminUserDto>(rows.Select(ToDto).ToList(), total);
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<AdminUserDto>> Get(Guid id, CancellationToken ct)
    {
        if (await RequireAdminAsync("AppUser", id) is { } refused) return refused;
        var user = await Present().AsNoTracking().SingleOrDefaultAsync(u => u.Id == id, ct);
        return user is null ? NotFound() : ToDto(user);
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<AdminUserDto>> Update(Guid id, AdminUserRequest request, CancellationToken ct)
    {
        if (await RequireAdminAsync("AppUser", id) is { } refused) return refused;

        return await InTransactionAsync<ActionResult<AdminUserDto>>(async () =>
        {
            // The administrators are locked first, so two of them cannot remove each other at the same time.
            var admins = await Db.Database
                .SqlQuery<Guid>($"SELECT Id AS Value FROM Users WITH (UPDLOCK, HOLDLOCK) WHERE IsPlatformAdmin = 1")
                .ToListAsync(ct);
            await Db.Database.SqlQuery<Guid>($"SELECT Id AS Value FROM Users WITH (UPDLOCK, HOLDLOCK) WHERE Id = {id}")
                .ToListAsync(ct);

            var user = await Present().SingleOrDefaultAsync(u => u.Id == id, ct);
            if (user is null) return NotFound();
            if (ToDto(user).Version != request.Version) return Stale();

            var admin = request.IsPlatformAdmin!.Value;
            if (!admin && user.IsPlatformAdmin && !admins.Any(a => a != id))
                return Clash("There must be at least one River Sentry administrator.");

            user.IsPlatformAdmin = admin;
            user.IsPlatformTechnician = request.IsPlatformTechnician!.Value;

            // As on the user's page: no longer River Sentry staff means no technician certificates.
            IReadOnlyList<PhoneCredential> revoked = [];
            if (!user.IsPlatformAdmin && !user.IsPlatformTechnician)
                revoked = await credentials.RevokeForUserAsync(
                    user.Id, PhoneCredentialKind.Technician, UserId, "No longer River Sentry staff", ct);
            await Db.SaveChangesAsync(ct);

            var now = DateTime.UtcNow;
            // 202: saved, but a revoked certificate is not on the towers' list, and the person must be told.
            return revoked.Any(c => credentials.Unlisted(c, now)) ? Accepted(ToDto(user)) : ToDto(user);
        }, ct);
    }

    private IQueryable<AppUser> Present() => Db.Users.Where(u => !u.ExternalId.StartsWith("deleted:"));

    private static AdminUserDto ToDto(AppUser u) => new(u.Id, SignedInUserMiddleware.RealEmail(u.Email),
        u.DisplayName, u.IsPlatformAdmin, u.IsPlatformTechnician, ReportedState.AsUtc(u.CreatedAt),
        u.LastLoginAt is { } at ? ReportedState.AsUtc(at) : null,
        VersionOf(u.IsPlatformAdmin, u.IsPlatformTechnician));
}
