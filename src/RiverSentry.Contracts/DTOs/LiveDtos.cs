using System.ComponentModel.DataAnnotations;

namespace RiverSentry.Contracts.DTOs.V1;

// What towers have uploaded, as /api/v1 reports it. Anything not measured is null.

/// <summary>The phone behind a session. For the family's administrators; the details are the phone's own claims.</summary>
public sealed record PhoneDto(
    string Role, string? Person, string? Manufacturer, string? Model, string? Os, string? AppVersion,
    string? InstallId, long BondId, DateTime? PhoneTime, double? Latitude, double? Longitude, bool Verified = false);

/// <param name="ReceivedAt">When the cloud got it, which may be long after it happened.</param>
/// <param name="EndedByReport">No "off" event arrived; a later report says the tower is not alarming.</param>
public sealed record IncidentTowerDto(
    Guid TowerId, string Name, bool Active, string Cause, int Hops, DateTime? StartedAt, DateTime ReceivedAt,
    DateTime? EndedAt, bool EndedByReport, PhoneDto? Phone, bool Verified = false);

/// <param name="Number">Starting tower and its number for the incident, as the towers name it.</param>
/// <param name="NotHeardFrom">Family towers from which no record of this incident has arrived.</param>
public sealed record IncidentDto(
    Guid Id, string Number, string Title, bool Drill, bool Active, DateTime StartedAt, DateTime? EndedAt,
    string? FamilyName, string Cause, Guid? OriginTowerId, IReadOnlyList<IncidentTowerDto> Towers,
    IReadOnlyList<string> NotHeardFrom, bool Verified = false);

/// <param name="Health">fault, warning, incomplete, ok or unknown; null for the public.</param>
/// <param name="LastReportAt">When the newest report was measured; null if none.</param>
public sealed record TowerFlagsDto(
    Guid TowerId, bool Simulated, bool Disarmed, bool WaterSensorFault, string? Health, DateTime? LastReportAt,
    bool Verified = false);

public sealed record LiveDto(
    DateTime ServerTime, IReadOnlyList<IncidentDto> Incidents, IReadOnlyList<TowerFlagsDto> Towers);

/// <param name="Status">ok, fault, unchecked or notMeasurable.</param>
public sealed record HealthCheckDto(string Name, string Label, string Status, string? Cause);

public sealed record TowerHealthDto(
    DateTime MeasuredAt, bool Fresh, string State, string Overall, IReadOnlyList<HealthCheckDto> Checks,
    double? BatteryVolts, double? DcVolts, bool? Water1, bool? Water2, int? FullTestAgeMinutes,
    string? FirmwareVersion, string? CarriedBy, bool Verified = false, UnverifiedReportDto? Unverified = null);

/// <summary>Something newer that arrived unverified, so it does not replace what the tower signed.</summary>
public sealed record UnverifiedReportDto(DateTime MeasuredAt, string State, string? CarriedBy);

/// <summary>The receipt: how much of the tower's own log the cloud holds.</summary>
public sealed record TowerCloudDto(
    long SavedUpTo, long Newest, long Lost, int Reused, DateTime ReceivedAt, string? CarriedBy);

public sealed record TowerLogEntryDto(
    long Sequence, string What, string? Detail, DateTime? OccurredAt, DateTime ReceivedAt, string? CarriedBy,
    bool Verified = false, bool NeedsReview = false);

public sealed record TowerLiveDto(
    TowerFlagsDto Flags, TowerHealthDto? Health, TowerCloudDto? Cloud, IReadOnlyList<TowerLogEntryDto> Events,
    IReadOnlyList<IncidentDto> Incidents);

public sealed record TowerKeyDto(Guid Id, DateTime CreatedAt, DateTime? RevokedAt, DateTime? LastUsedAt);

/// <param name="Key">The whole key. It is not stored and cannot be shown again.</param>
/// <param name="NodeId">The tower's LoRa number, as eight hex digits.</param>
public sealed record IssuedTowerKeyDto(Guid Id, string Key, string NodeId);

public sealed class RegisterTowerRequest
{
    [Required, StringLength(200, MinimumLength = 1)] public string Name { get; set; } = "";
    [Required, RegularExpression("^[0-9A-Fa-f]{12}$")] public string MacAddress { get; set; } = "";
    [Required, MaxLength(20)] public string TypeCode { get; set; } = "";
    public Guid? FamilyId { get; set; }
    [Range(-90, 90)] public double Latitude { get; set; }
    [Range(-180, 180)] public double Longitude { get; set; }
    public bool IsPublic { get; set; }

    /// <summary>A made-up tower for testing: always private.</summary>
    public bool IsSimulated { get; set; }
}
