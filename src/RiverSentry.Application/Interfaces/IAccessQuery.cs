using RiverSentry.Domain.Enums;

namespace RiverSentry.Application.Interfaces;

/// <summary>
/// The one place that works out what a user can see. Read from the database on every call,
/// so a revoked grant stops working at once.
/// </summary>
public interface IAccessQuery
{
    Task<EffectiveAccess> GetAsync(Guid userId, CancellationToken ct = default);
}

/// <param name="Role">What the user may do here.</param>
/// <param name="DirectRole">Highest role granted on the family itself.</param>
/// <param name="AreaRole">Highest role granted on any area containing the family.</param>
public sealed record FamilyAccess(Guid FamilyId, AccessRole Role, AccessRole? DirectRole, AccessRole? AreaRole);

public sealed record DeviceAccess(
    Guid DeviceId, Guid? FamilyId, bool IsPublic, AccessRole Role, AccessRole? DirectRole, AccessRole? AreaRole);

public sealed record EffectiveAccess(
    Guid UserId,
    bool IsPlatformAdmin,
    IReadOnlyDictionary<Guid, FamilyAccess> Families,
    IReadOnlyDictionary<Guid, DeviceAccess> Devices,
    IReadOnlyDictionary<Guid, AccessRole> Areas)
{
    public bool IsPlatformTechnician { get; init; }

    public static EffectiveAccess None(Guid userId) =>
        new(userId, false, new Dictionary<Guid, FamilyAccess>(), new Dictionary<Guid, DeviceAccess>(),
            new Dictionary<Guid, AccessRole>());
}

public static class AccessRules
{
    /// <summary>
    /// The higher of the two roles, except that an area grant only lets its holder view a private
    /// family or device (the design's open question, decided the cautious way).
    /// Null means no access.
    /// </summary>
    public static AccessRole? Combine(AccessRole? direct, AccessRole? area, bool isPrivate)
    {
        if (area is not null && isPrivate) area = AccessRole.Viewer;
        if (direct is null) return area;
        if (area is null) return direct;
        return direct > area ? direct : area;
    }
}
