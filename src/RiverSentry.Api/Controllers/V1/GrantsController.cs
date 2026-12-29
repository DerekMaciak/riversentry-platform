using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RiverSentry.Api.Security;
using RiverSentry.Application.Services;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Api.Controllers.V1;

[Route("api/v1/grants")]
public sealed class GrantsController(RiverSentryDbContext db, PermissionService permissions)
    : V1Controller(db, permissions)
{
    /// <summary>Who has access to one family or one area; for those who may manage its users.</summary>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<GrantDto>>> List(
        Guid? familyId, Guid? areaId, bool includeRevoked, CancellationToken ct)
    {
        if (familyId is null == areaId is null) return Invalid("Give exactly one of familyId and areaId.");

        var access = await AccessAsync();
        var permit = PermissionService.Grant(access, AccessRole.Viewer, familyId, areaId);
        if (await RefuseAsync(permit, familyId is null ? "Area" : "Family", familyId ?? areaId) is { } refused)
            return refused;

        var grants = Db.AccessGrants.Where(g => familyId != null ? g.FamilyId == familyId : g.AreaId == areaId);
        if (!includeRevoked) grants = grants.Where(g => g.RevokedAt == null);
        return Ok(await ToDtosAsync(grants, ct));
    }

    [HttpPost]
    public async Task<ActionResult<GrantDto>> Create(CreateGrantRequest request, CancellationToken ct)
    {
        if (request.FamilyId is null == request.AreaId is null) return Invalid("Give exactly one of familyId and areaId.");
        if (request.UserId is null == Blank(request.Email) is null) return Invalid("Give exactly one of userId and email.");
        if (!Enum.IsDefined(request.Role)) return Invalid("Unknown role.");

        var access = await AccessAsync();
        var permit = PermissionService.Grant(access, request.Role, request.FamilyId, request.AreaId);
        var scopeType = request.FamilyId is null ? "Area" : "Family";
        if (await RefuseAsync(permit, scopeType, request.FamilyId ?? request.AreaId) is { } refused) return refused;

        var exists = request.FamilyId is { } family
            ? await Db.Families.AnyAsync(f => f.Id == family, ct)
            : await Db.Areas.AnyAsync(a => a.Id == request.AreaId, ct);
        if (!exists) return NotFound();

        var email = Blank(request.Email);
        if (email is not null && SignedInUserMiddleware.RealEmail(email) is null) return Invalid("Not an email address.");
        var user = await Db.Users.AsNoTracking()
            .Where(u => request.UserId != null ? u.Id == request.UserId : u.Email == email)
            .Where(u => !u.ExternalId.StartsWith("deleted:"))
            .SingleOrDefaultAsync(ct);
        if (user is null) return NotFound(new { error = "No such account. The person signs in once before access can be given." });

        if (await Db.AccessGrants.AnyAsync(g => g.UserId == user.Id && g.Role == request.Role && g.RevokedAt == null
                && g.FamilyId == request.FamilyId && g.AreaId == request.AreaId, ct))
            return Clash("That access has already been given.");

        var grant = new AccessGrant
        {
            Id = Guid.CreateVersion7(), UserId = user.Id, Role = request.Role, FamilyId = request.FamilyId,
            AreaId = request.AreaId, GrantedAt = DateTime.UtcNow, GrantedByUserId = UserId
        };
        Db.AccessGrants.Add(grant);
        await Db.SaveChangesAsync(ct);

        var dto = (await ToDtosAsync(Db.AccessGrants.Where(g => g.Id == grant.Id), ct)).Single();
        return StatusCode(StatusCodes.Status201Created, dto);
    }

    /// <summary>Revoking keeps the row, so the history stays.</summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Revoke(Guid id, CancellationToken ct)
    {
        var grant = await Db.AccessGrants.SingleOrDefaultAsync(g => g.Id == id, ct);
        var access = await AccessAsync();

        // A grant on a scope the caller cannot manage looks the same as one that does not exist.
        var permit = grant is null
            ? Permit.Hidden
            : PermissionService.Grant(access, grant.Role, grant.FamilyId, grant.AreaId);
        if (await RefuseAsync(permit, "AccessGrant", id) is { } refused) return refused;

        if (grant!.RevokedAt is null)
        {
            grant.RevokedAt = DateTime.UtcNow;
            grant.RevokedByUserId = UserId;
            await Db.SaveChangesAsync(ct);
        }

        return NoContent();
    }

    internal static async Task<IReadOnlyList<GrantDto>> ToDtosAsync(IQueryable<AccessGrant> grants, CancellationToken ct)
    {
        var rows = await grants.AsNoTracking()
            .OrderBy(g => g.GrantedAt)
            .Select(g => new
            {
                Grant = g,
                g.User.Email,
                g.User.DisplayName,
                ScopeName = g.FamilyId != null ? g.Family!.Name : g.Area!.Name
            })
            .ToListAsync(ct);

        return rows.Select(r => new GrantDto(r.Grant.Id, r.Grant.UserId, SignedInUserMiddleware.RealEmail(r.Email),
            r.DisplayName, r.Grant.Role, r.Grant.FamilyId, r.Grant.AreaId, r.ScopeName, r.Grant.GrantedAt,
            r.Grant.RevokedAt)).ToList();
    }
}
