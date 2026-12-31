using System.ComponentModel.DataAnnotations;

namespace RiverSentry.Contracts.DTOs.V1;

// Shapes of /api/v1/admin, the data maintenance screens of River Sentry administrators.
// Every record carries a Version; a change must send the version it was made from, or it is refused.

/// <summary>One page of a list, and how many records match in all.</summary>
public sealed record PageDto<T>(IReadOnlyList<T> Items, int Total);

public sealed record AdminTowerDto(
    Guid Id, string Name, string MacAddress, Guid? FamilyId, string? FamilyName, string TypeCode,
    string? LocationDescription, string? Notes, double Latitude, double Longitude, double? Altitude,
    double? Elevation, double? WaterElevation, double? HeightAboveWater, string? OwnerName, string? OwnerPhone,
    string? OwnerEmail, string? OwnerAddress1, string? OwnerAddress2, string? OwnerCity, string? OwnerState,
    string? OwnerZip, bool IsPublic, bool IsSimulated, DateTime CreatedAt, string Version);

/// <summary>The whole editable tower record. What a tower reports about itself cannot be set here.</summary>
public sealed class AdminTowerRequest
{
    [Required] public string? Version { get; set; }
    [Required, StringLength(200, MinimumLength = 1)] public string? Name { get; set; }
    public Guid? FamilyId { get; set; }
    [Required, MaxLength(20)] public string? TypeCode { get; set; }
    [MaxLength(500)] public string? LocationDescription { get; set; }
    [MaxLength(2000)] public string? Notes { get; set; }
    [Required, Range(-90d, 90d)] public double? Latitude { get; set; }
    [Required, Range(-180d, 180d)] public double? Longitude { get; set; }
    public double? Altitude { get; set; }
    public double? Elevation { get; set; }
    public double? WaterElevation { get; set; }
    public double? HeightAboveWater { get; set; }
    [MaxLength(200)] public string? OwnerName { get; set; }
    [MaxLength(50)] public string? OwnerPhone { get; set; }
    [MaxLength(256)] public string? OwnerEmail { get; set; }
    [MaxLength(200)] public string? OwnerAddress1 { get; set; }
    [MaxLength(200)] public string? OwnerAddress2 { get; set; }
    [MaxLength(100)] public string? OwnerCity { get; set; }
    [MaxLength(50)] public string? OwnerState { get; set; }
    [MaxLength(20)] public string? OwnerZip { get; set; }
    [Required] public bool? IsPublic { get; set; }
}

public sealed record AdminFamilyDto(
    Guid Id, string Name, string? Description, string? ContactEmail, string? ContactPhone, string? Address,
    string? WebsiteUrl, string? LogoUrl, bool IsActive, int TowerCount, DateTime CreatedAt, string Version);

/// <summary>The whole editable family record. A new one needs no version.</summary>
public sealed class AdminFamilyRequest
{
    public string? Version { get; set; }
    [Required, StringLength(200, MinimumLength = 1)] public string? Name { get; set; }
    [MaxLength(1000)] public string? Description { get; set; }
    [MaxLength(256)] public string? ContactEmail { get; set; }
    [MaxLength(50)] public string? ContactPhone { get; set; }
    [MaxLength(500)] public string? Address { get; set; }
    [MaxLength(500)] public string? WebsiteUrl { get; set; }
    [MaxLength(500)] public string? LogoUrl { get; set; }
    [Required] public bool? IsActive { get; set; }
}

public sealed record AdminAreaDto(
    Guid Id, string Name, string? Description, bool IsActive, int FamilyCount, DateTime CreatedAt, string Version);

public sealed class AdminAreaRequest
{
    public string? Version { get; set; }
    [Required, StringLength(200, MinimumLength = 1)] public string? Name { get; set; }
    [MaxLength(1000)] public string? Description { get; set; }
    [Required] public bool? IsActive { get; set; }
}

public sealed record AdminDeviceTypeDto(
    int Id, string Code, string Name, string? Description, bool IsActive, int DisplayOrder, string? ImageRef,
    bool IsPublicByDefault, CapabilitiesDto Capabilities, int TowerCount, string Version);

public sealed class AdminDeviceTypeRequest
{
    public string? Version { get; set; }

    /// <summary>Set when the type is made; it cannot be changed after.</summary>
    [RegularExpression(@"^[A-Za-z0-9\-]{2,20}$")] public string? Code { get; set; }

    [Required, StringLength(100, MinimumLength = 1)] public string? Name { get; set; }
    [MaxLength(500)] public string? Description { get; set; }
    [Required] public bool? IsActive { get; set; }
    [Required] public int? DisplayOrder { get; set; }
    [MaxLength(500)] public string? ImageRef { get; set; }
    [Required] public bool? IsPublicByDefault { get; set; }
    [Required] public CapabilitiesDto? Capabilities { get; set; }
}

public sealed record AdminUserDto(
    Guid Id, string? Email, string? DisplayName, bool IsPlatformAdmin, bool IsPlatformTechnician,
    DateTime CreatedAt, DateTime? LastLoginAt, string Version);

/// <summary>Only the River Sentry roles: name and email come from the person's sign-in.</summary>
public sealed class AdminUserRequest
{
    [Required] public string? Version { get; set; }
    [Required] public bool? IsPlatformAdmin { get; set; }
    [Required] public bool? IsPlatformTechnician { get; set; }
}

/// <param name="Who">The person's name or email now, looked up when read; the log itself holds only an id.</param>
public sealed record AdminAuditDto(
    Guid Id, DateTime OccurredAtUtc, string ActorType, string? ActorId, string Who, string Action, string Outcome,
    string EntityType, string? EntityKey, string? OldValues, string? NewValues, string Source, string? Reason);

public sealed record AdminApiClientDto(
    Guid Id, string Name, IReadOnlyList<string> Scopes, IReadOnlyList<Licensed.ApiScopeDto> Areas,
    IReadOnlyList<Licensed.ApiScopeDto> Families, int RequestsPerMinute, DateTime CreatedAt, DateTime ExpiresAt,
    DateTime? RevokedAt, string State, DateTime? LastUsedAt, string Version);

/// <summary>Everything about a licensed client that may be changed. Its keys stay as they are.</summary>
public sealed class AdminApiClientRequest
{
    [Required] public string? Version { get; set; }
    [Required, StringLength(200, MinimumLength = 1)] public string? Name { get; set; }

    /// <summary>"status", "health", "alarms".</summary>
    [Required] public List<string>? Scopes { get; set; }

    public List<Guid>? AreaIds { get; set; }
    public List<Guid>? FamilyIds { get; set; }
    [Required] public DateTime? ExpiresAt { get; set; }
    [Required, Range(1, 600)] public int? RequestsPerMinute { get; set; }
}

public static class AdminMessages
{
    /// <summary>The refusal of a change made from an old copy of a record.</summary>
    public const string Stale =
        "Someone else changed this record after you opened it. Nothing was saved. Reload it and make your change again.";
}
