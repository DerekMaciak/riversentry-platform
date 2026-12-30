using System.ComponentModel.DataAnnotations;
using RiverSentry.Contracts.DTOs.V1;

namespace RiverSentry.Contracts.DTOs.Licensed;

// Shapes of /api/licensed/v1 (docs/licensed-api.md). Customers depend on these: only add.

public sealed record LicensedMeDto(
    Guid ClientId, string Name, IReadOnlyList<string> Scopes, DateTime ExpiresAt, int RequestsPerMinute);

public sealed record LicensedFamilyDto(Guid Id, string Name);

public sealed record LicensedLocationDto(double Latitude, double Longitude, string? Description);

/// <param name="State">"armed", "disarmed", "alarm" or "unknown". Old or missing data is "unknown".</param>
public sealed record LicensedStatusDto(string State, bool Drill, DateTime? LastMeasuredAt,
    bool Verified = false);

/// <param name="Overall">"ok", "warning", "fault", "incomplete" or "unknown"; "unknown" whenever not fresh.</param>
/// <param name="BatteryVolts">Null when not measured, or when the measurement is old.</param>
public sealed record LicensedHealthDto(
    string Overall, bool Fresh, DateTime? MeasuredAt, IReadOnlyList<HealthCheckDto> Checks, double? BatteryVolts,
    double? DcVolts, bool? WaterSensor1Wet, bool? WaterSensor2Wet, string? FirmwareVersion,
    bool Verified = false);

/// <param name="Status">Null without the "status" permission.</param>
/// <param name="Health">Null without the "health" permission.</param>
/// <param name="ActiveAlarms">Null without the "alarms" permission.</param>
/// <param name="Disabled">Disabled by River Sentry: it is not protecting, and its state is never "armed".</param>
public sealed record LicensedTowerDto(
    Guid Id, string Name, LicensedFamilyDto? Family, string TypeCode, LicensedLocationDto? Location,
    LicensedStatusDto? Status, LicensedHealthDto? Health, IReadOnlyList<LicensedAlarmDto>? ActiveAlarms,
    bool Disabled = false);

/// <param name="Reality">"real", "drill" or "unknown". Treat "unknown" as real.</param>
public sealed record LicensedAlarmDto(
    Guid IncidentId, string Kind, string Reality, string Cause, DateTime StartedAt, bool StartedByTowerClock,
    DateTime? EndedAt, string? EndedBy,
    bool Verified = false);

/// <param name="Type">"alarm.started" or "alarm.ended".</param>
public sealed record LicensedEventDto(
    Guid Id, string Type, DateTime RecordedAt, Guid TowerId, string TowerName, LicensedFamilyDto? Family,
    LicensedAlarmDto Alarm);

public sealed record LicensedEventPageDto(IReadOnlyList<LicensedEventDto> Events, string NextCursor, bool HasMore);

// Administration (/api/v1/api-clients, River Sentry administrators).

public sealed record ApiScopeDto(Guid Id, string Name);

public sealed record ApiClientDto(
    Guid Id, string Name, IReadOnlyList<string> Scopes, IReadOnlyList<ApiScopeDto> Areas,
    IReadOnlyList<ApiScopeDto> Families, int RequestsPerMinute, DateTime CreatedAt, DateTime ExpiresAt,
    DateTime? RevokedAt, string State, DateTime? LastUsedAt);

public sealed record ApiClientKeyDto(Guid Id, DateTime CreatedAt, DateTime? RevokedAt, DateTime? LastUsedAt);

public sealed record ApiClientDetailDto(
    ApiClientDto Client, IReadOnlyList<ApiClientKeyDto> Keys, IReadOnlyList<WebhookDto> Webhooks);

/// <summary>The only time the key is shown.</summary>
public sealed record IssuedApiKeyDto(Guid ClientId, Guid KeyId, string Key);

public sealed record WebhookDto(
    Guid Id, string Url, DateTime CreatedAt, bool Enabled, DateTime? DisabledAt, string? DisabledReason,
    int ConsecutiveFailures);

/// <summary>The only time the signing secret is shown.</summary>
public sealed record IssuedWebhookDto(Guid Id, string Url, string SigningSecret);

public sealed record WebhookDeliveryDto(
    Guid Id, Guid EventId, string EventType, string TowerName, string Status, int Attempts, DateTime CreatedAt,
    DateTime? LastAttemptAt, DateTime? NextAttemptAt, int? LastStatusCode, string? LastError);

public sealed class CreateApiClientRequest
{
    [Required, StringLength(200, MinimumLength = 1)] public string? Name { get; set; }

    /// <summary>"status", "health", "alarms".</summary>
    [Required] public List<string>? Scopes { get; set; }

    public List<Guid>? AreaIds { get; set; }
    public List<Guid>? FamilyIds { get; set; }
    [Range(1, 730)] public int ExpiresInDays { get; set; } = 365;
    [Range(1, 600)] public int RequestsPerMinute { get; set; } = 60;
}

public sealed class CreateWebhookRequest
{
    [Required, StringLength(500)] public string? Url { get; set; }
}
