using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using RiverSentry.Domain.Enums;

namespace RiverSentry.Contracts.DTOs.V1;

// Shapes of /api/v1. Roles are sent as their names.

public sealed record MeDto(
    Guid Id, string? Email, string? DisplayName, bool IsPlatformAdmin, IReadOnlyList<GrantDto> Grants,
    bool IsPlatformTechnician = false);

/// <param name="SignInAccountRemoved">The Entra sign-in account itself is not removed by the platform yet.</param>
public sealed record AccountDeletedDto(bool PersonalDataRemoved, bool SignInAccountRemoved);

public sealed record GrantDto(
    Guid Id, Guid UserId, string? Email, string? DisplayName,
    [property: JsonConverter(typeof(JsonStringEnumConverter<AccessRole>))] AccessRole Role,
    Guid? FamilyId, Guid? AreaId, string ScopeName, DateTime GrantedAt, DateTime? RevokedAt);

public sealed class CreateGrantRequest
{
    public Guid? UserId { get; set; }

    /// <summary>Instead of <see cref="UserId"/>: the verified email of an account that has signed in.</summary>
    [MaxLength(256)] public string? Email { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter<AccessRole>)), EnumDataType(typeof(AccessRole))]
    public AccessRole Role { get; set; }

    public Guid? FamilyId { get; set; }
    public Guid? AreaId { get; set; }
}

public sealed record UserDto(Guid Id, string? Email, string? DisplayName, bool IsPlatformAdmin, DateTime CreatedAt,
    bool IsPlatformTechnician = false);

public sealed class SetPlatformAdminRequest
{
    [Required] public bool? IsPlatformAdmin { get; set; }
}

public sealed record CapabilitiesDto(
    bool? WaterSensor, bool? Lights, bool? Speaker, bool? Battery, bool? Charger, bool? Wifi, bool? Cellular);

public sealed record DeviceTypeDto(
    int Id, string Code, string Name, string? Description, bool IsActive, int DisplayOrder, string? ImageRef,
    bool IsPublicByDefault, CapabilitiesDto Capabilities);

/// <summary>Create needs a code and a name. On change, what is left out stays as it is.</summary>
public sealed class DeviceTypeRequest
{
    [RegularExpression(@"^[A-Za-z0-9\-]{2,20}$")] public string? Code { get; set; }
    [StringLength(100, MinimumLength = 1)] public string? Name { get; set; }
    [MaxLength(500)] public string? Description { get; set; }
    public bool? IsActive { get; set; }
    public int? DisplayOrder { get; set; }
    [MaxLength(500)] public string? ImageRef { get; set; }
    public bool? IsPublicByDefault { get; set; }
    public CapabilitiesDto? Capabilities { get; set; }
}

/// <param name="Role">What the caller may do with this tower.</param>
/// <param name="State">Unknown when the last report is absent or old, unless it was an alarm.</param>
public sealed record TowerDto(
    Guid Id, string Name, Guid? FamilyId, string? FamilyName, string TypeCode, string TypeName,
    CapabilitiesDto Capabilities, double Latitude, double Longitude, string? LocationDescription, string? Notes,
    [property: JsonConverter(typeof(JsonStringEnumConverter<DeviceState>))] DeviceState State,
    DateTime? LastReportAt, bool IsPublic,
    [property: JsonConverter(typeof(JsonStringEnumConverter<AccessRole>))] AccessRole Role,
    TowerOwnerDto? Owner, bool IsSimulated = false, bool ReportsState = true, bool AwaitingRegistration = false,
    bool Disabled = false, DateTime? DisabledUntil = null);

/// <summary>Contact details of the person responsible; administrators of the tower only.</summary>
public sealed record TowerOwnerDto(string? Name, string? Phone, string? Email);

public sealed class UpdateTowerRequest
{
    [StringLength(200, MinimumLength = 1)] public string? Name { get; set; }
    [MaxLength(500)] public string? LocationDescription { get; set; }
    [MaxLength(2000)] public string? Notes { get; set; }
    public bool? IsPublic { get; set; }

    /// <summary>River Sentry administrators only.</summary>
    public Guid? FamilyId { get; set; }

    /// <summary>River Sentry administrators only.</summary>
    [MaxLength(20)] public string? TypeCode { get; set; }
}

public sealed record AreaFamilyDto(Guid Id, string Name);

public sealed record AreaDto(
    Guid Id, string Name, string? Description, bool IsActive,
    [property: JsonConverter(typeof(JsonStringEnumConverter<AccessRole>))] AccessRole Role,
    IReadOnlyList<AreaFamilyDto> Families);

public sealed class AreaRequest
{
    [StringLength(200, MinimumLength = 1)] public string? Name { get; set; }
    [MaxLength(1000)] public string? Description { get; set; }
    public bool? IsActive { get; set; }
}

public sealed record FamilyDetailDto(
    Guid Id, string Name, string? Description, string? ContactEmail, string? ContactPhone, string? Address,
    string? WebsiteUrl, string? LogoUrl, bool IsActive,
    [property: JsonConverter(typeof(JsonStringEnumConverter<AccessRole>))] AccessRole Role,
    int TowerCount);

public sealed class FamilyRequest
{
    [StringLength(200, MinimumLength = 1)] public string? Name { get; set; }
    [MaxLength(1000)] public string? Description { get; set; }
    [MaxLength(256)] public string? ContactEmail { get; set; }
    [MaxLength(50)] public string? ContactPhone { get; set; }
    [MaxLength(500)] public string? Address { get; set; }
    [MaxLength(500)] public string? WebsiteUrl { get; set; }
    [MaxLength(500)] public string? LogoUrl { get; set; }
    public bool? IsActive { get; set; }
}

/// <summary>What anyone may read: no technician, no notes, no coordinates.</summary>
public sealed record PublicMaintenanceDto(
    Guid Id, Guid DeviceId, string DeviceName,
    [property: JsonConverter(typeof(JsonStringEnumConverter<ServiceType>))] ServiceType ServiceType,
    DateTime PerformedAt);

public sealed record AuditEntryDto(
    Guid Id, DateTime OccurredAtUtc, string ActorType, string? ActorId, string Action, string Outcome,
    string EntityType, string? EntityKey, string? OldValues, string? NewValues, string Source, string? Reason);

/// <param name="Text">Plain text.</param>
public sealed record HelpTopicDto(string Id, string Title, IReadOnlyList<string> Routes, string Text);
