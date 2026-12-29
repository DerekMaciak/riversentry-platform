using RiverSentry.Domain.Enums;

namespace RiverSentry.Domain.Entities;

/// <summary>
/// A role for one user on exactly one area or one family (a database constraint enforces this).
/// Never deleted: revoking fills in <see cref="RevokedAt"/> so the history stays.
/// </summary>
public class AccessGrant
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public AccessRole Role { get; set; }
    public Guid? AreaId { get; set; }
    public Guid? FamilyId { get; set; }
    public DateTime GrantedAt { get; set; } = DateTime.UtcNow;
    public Guid? GrantedByUserId { get; set; }
    public DateTime? RevokedAt { get; set; }
    public Guid? RevokedByUserId { get; set; }

    public AppUser User { get; set; } = null!;
    public Area? Area { get; set; }
    public Family? Family { get; set; }
}
