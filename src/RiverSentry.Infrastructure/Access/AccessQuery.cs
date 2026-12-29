using Microsoft.EntityFrameworkCore;
using RiverSentry.Application.Interfaces;
using RiverSentry.Domain.Enums;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Infrastructure.Access;

internal sealed class AccessQuery(RiverSentryDbContext db) : IAccessQuery
{
    public async Task<EffectiveAccess> GetAsync(Guid userId, CancellationToken ct = default)
    {
        var user = await db.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new { u.IsPlatformAdmin, u.IsPlatformTechnician })
            .SingleOrDefaultAsync(ct);
        if (user is null) return EffectiveAccess.None(userId);

        var grants = db.AccessGrants.AsNoTracking().Where(g => g.UserId == userId && g.RevokedAt == null);

        var direct = (await grants
                .Where(g => g.FamilyId != null && g.Family!.IsActive)
                .Select(g => new { FamilyId = g.FamilyId!.Value, g.Role })
                .ToListAsync(ct))
            .GroupBy(g => g.FamilyId)
            .ToDictionary(g => g.Key, g => g.Max(x => x.Role));

        var viaArea = (await (
                    from grant in grants
                    where grant.AreaId != null && grant.Area!.IsActive
                    join link in db.AreaFamilies on grant.AreaId equals link.AreaId
                    where link.Family.IsActive
                    select new { link.FamilyId, grant.Role })
                .ToListAsync(ct))
            .GroupBy(g => g.FamilyId)
            .ToDictionary(g => g.Key, g => g.Max(x => x.Role));

        var admin = user.IsPlatformAdmin;
        var areas = admin
            ? await db.Areas.AsNoTracking().ToDictionaryAsync(a => a.Id, _ => AccessRole.Owner, ct)
            : (await grants
                    .Where(g => g.AreaId != null && g.Area!.IsActive)
                    .Select(g => new { AreaId = g.AreaId!.Value, g.Role })
                    .ToListAsync(ct))
                .GroupBy(g => g.AreaId)
                .ToDictionary(g => g.Key, g => g.Max(x => x.Role));
        var familyIds = admin
            ? await db.Families.AsNoTracking().Select(f => f.Id).ToListAsync(ct)
            : direct.Keys.Union(viaArea.Keys).ToList();

        var deviceRows = await db.Devices.AsNoTracking()
            .Where(d => admin || (d.FamilyId != null && familyIds.Contains(d.FamilyId.Value)))
            .Select(d => new { d.Id, d.FamilyId, IsPublic = d.PublicVisibility ?? d.ProductType.IsPublicByDefault })
            .ToListAsync(ct);

        var privateFamilies = deviceRows.Where(d => !d.IsPublic && d.FamilyId != null)
            .Select(d => d.FamilyId!.Value)
            .ToHashSet();

        // A hand-made family with nothing in it yet may turn out to be a residence.
        privateFamilies.UnionWith(await db.Families.AsNoTracking()
            .Where(f => familyIds.Contains(f.Id) && f.HiddenWhileEmpty && !f.Devices.Any())
            .Select(f => f.Id)
            .ToListAsync(ct));

        AccessRole? Direct(Guid? family) => family is { } f && direct.TryGetValue(f, out var r) ? r : null;
        AccessRole? Area(Guid? family) => family is { } f && viaArea.TryGetValue(f, out var r) ? r : null;

        // A platform admin is not limited by grants.
        AccessRole Role(Guid? family, bool isPrivate) =>
            admin ? AccessRole.Owner : AccessRules.Combine(Direct(family), Area(family), isPrivate)!.Value;

        return new EffectiveAccess(
            userId,
            admin,
            familyIds.ToDictionary(id => id,
                id => new FamilyAccess(id, Role(id, privateFamilies.Contains(id)), Direct(id), Area(id))),
            deviceRows.ToDictionary(d => d.Id,
                d => new DeviceAccess(d.Id, d.FamilyId, d.IsPublic, Role(d.FamilyId, !d.IsPublic),
                    Direct(d.FamilyId), Area(d.FamilyId))),
            areas)
        {
            IsPlatformTechnician = user.IsPlatformTechnician
        };
    }
}
