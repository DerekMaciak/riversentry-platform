using RiverSentry.Application.Interfaces;
using RiverSentry.Domain.Enums;

namespace RiverSentry.Application.Services;

/// <summary>Allowed; Hidden: the caller may not even learn it exists; Denied: may see it, may not do this.</summary>
public enum Permit
{
    Allowed,
    Hidden,
    Denied
}

/// <summary>
/// The one place that decides what a signed-in user may do, on top of <see cref="IAccessQuery"/>.
/// Scoped to a request, so access is read once per request and a revoked grant stops at the next one.
/// </summary>
public sealed class PermissionService(IAccessQuery query)
{
    private EffectiveAccess? _access;

    public async Task<EffectiveAccess> AccessAsync(Guid userId, CancellationToken ct = default) =>
        _access?.UserId == userId ? _access : _access = await query.GetAsync(userId, ct);

    public static Permit Platform(EffectiveAccess access) => access.IsPlatformAdmin ? Permit.Allowed : Permit.Denied;

    /// <summary>
    /// Registering, replacing and revoking tower identity keys: River Sentry's own people, one person alone.
    /// </summary>
    public static Permit Identity(EffectiveAccess access) =>
        access.IsPlatformAdmin || access.IsPlatformTechnician ? Permit.Allowed : Permit.Denied;

    public static Permit Tower(EffectiveAccess access, Guid deviceId, AccessRole needed) =>
        access.IsPlatformAdmin ? Permit.Allowed
        : Decide(access.Devices.TryGetValue(deviceId, out var tower) ? tower.Role : null, needed);

    public static Permit Family(EffectiveAccess access, Guid familyId, AccessRole needed) =>
        access.IsPlatformAdmin ? Permit.Allowed
        : Decide(access.Families.TryGetValue(familyId, out var family) ? family.Role : null, needed);

    public static Permit Area(EffectiveAccess access, Guid areaId, AccessRole needed) =>
        access.IsPlatformAdmin ? Permit.Allowed
        : Decide(access.Areas.TryGetValue(areaId, out var role) ? role : null, needed);

    /// <summary>
    /// Publishing or hiding a tower's location is for its own owner: an area grant is not enough.
    /// </summary>
    public static Permit Visibility(EffectiveAccess access, Guid deviceId)
    {
        if (access.IsPlatformAdmin) return Permit.Allowed;
        if (!access.Devices.TryGetValue(deviceId, out var tower)) return Permit.Hidden;
        return tower.DirectRole == AccessRole.Owner ? Permit.Allowed : Permit.Denied;
    }

    /// <summary>
    /// The role needed to give or revoke <paramref name="role"/> on a scope: administrators manage viewers,
    /// owners manage viewers and administrators, and only River Sentry appoints owners.
    /// </summary>
    public static Permit Grant(EffectiveAccess access, AccessRole role, Guid? familyId, Guid? areaId)
    {
        if (access.IsPlatformAdmin) return Permit.Allowed;

        var needed = role == AccessRole.Viewer ? AccessRole.Administrator : AccessRole.Owner;
        var scope = familyId is { } family ? Family(access, family, needed)
            : areaId is { } area ? Area(access, area, needed)
            : Permit.Hidden;

        return scope == Permit.Allowed && role == AccessRole.Owner ? Permit.Denied : scope;
    }

    private static Permit Decide(AccessRole? held, AccessRole needed) =>
        held is null ? Permit.Hidden : held >= needed ? Permit.Allowed : Permit.Denied;
}
