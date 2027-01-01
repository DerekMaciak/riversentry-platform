using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using RiverSentry.Domain.Enums;

namespace RiverSentry.Contracts.DTOs.V1;

// What towers have uploaded, as /api/v1 reports it. Anything not measured is null.
// "Verified" is left out for people who are not told (the public, and viewers) and for models with no software:
// left out says nothing either way.

/// <summary>The phone behind a session. For the family's administrators; the details are the phone's own claims.</summary>
public sealed record PhoneDto(
    string Role, string? Person, string? Manufacturer, string? Model, string? Os, string? AppVersion,
    string? InstallId, long BondId, DateTime? PhoneTime, double? Latitude, double? Longitude, bool Verified = false);

/// <param name="ReceivedAt">When the cloud got it, which may be long after it happened.</param>
/// <param name="EndedByReport">No "off" event arrived; a later report says the tower is not alarming.</param>
public sealed record IncidentTowerDto(
    Guid TowerId, string Name, bool Active, string Cause, int Hops, DateTime? StartedAt, DateTime ReceivedAt,
    DateTime? EndedAt, bool EndedByReport, PhoneDto? Phone,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Verified = null);

/// <param name="Number">Starting tower and its number for the incident, as the towers name it.</param>
/// <param name="NotHeardFrom">Family towers from which no record of this incident has arrived.</param>
public sealed record IncidentDto(
    Guid Id, string Number, string Title, bool Drill, bool Active, DateTime StartedAt, DateTime? EndedAt,
    string? FamilyName, string Cause, Guid? OriginTowerId, IReadOnlyList<IncidentTowerDto> Towers,
    IReadOnlyList<string> NotHeardFrom,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Verified = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FollowedSourceDto? Followed = null);

/// <summary>Why a family is sounding for another family's tower, and which of its own towers say they are.</summary>
public sealed record FollowedSourceDto(
    string Source, V1.DeviceModelDto? SourceModel,
    IReadOnlyList<SoundingTowerDto> Sounding, IReadOnlyList<SoundingTowerDto> NotConfirmed);

public sealed record SoundingTowerDto(string Name, V1.DeviceModelDto? Model);

/// <param name="Health">fault, warning, incomplete, ok or unknown; null for the public.</param>
/// <param name="LastReportAt">When the newest report was measured; null if none.</param>
/// <param name="Disabled">Disabled by River Sentry, as the tower's signed answer said: it is not protecting.</param>
/// <param name="DisabledUntil">Null for a permanent disable.</param>
public sealed record TowerFlagsDto(
    Guid TowerId, bool Simulated, bool Disarmed, bool WaterSensorFault, string? Health, DateTime? LastReportAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Verified = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Disabled = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTime? DisabledUntil = null);

public sealed record LiveDto(
    DateTime ServerTime, IReadOnlyList<IncidentDto> Incidents, IReadOnlyList<TowerFlagsDto> Towers);

/// <param name="Status">ok, fault, unchecked or notMeasurable.</param>
public sealed record HealthCheckDto(string Name, string Label, string Status, string? Cause);

public sealed record TowerHealthDto(
    DateTime MeasuredAt, bool Fresh, string State, string Overall, IReadOnlyList<HealthCheckDto> Checks,
    double? BatteryVolts, double? DcVolts, bool? Water1, bool? Water2, int? FullTestAgeMinutes,
    string? FirmwareVersion, string? CarriedBy,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Verified = null, UnverifiedReportDto? Unverified = null);

/// <summary>Something newer that arrived unverified, so it does not replace what the tower signed.</summary>
public sealed record UnverifiedReportDto(DateTime MeasuredAt, string State, string? CarriedBy);

/// <summary>The receipt: how much of the tower's own log the cloud holds.</summary>
public sealed record TowerCloudDto(
    long SavedUpTo, long Newest, long Lost, int Reused, DateTime ReceivedAt, string? CarriedBy);

public sealed record TowerLogEntryDto(
    long Sequence, string What, string? Detail, DateTime? OccurredAt, DateTime ReceivedAt, string? CarriedBy,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Verified = null, bool NeedsReview = false);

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

/// <summary>Only what is sounding now among the caller's towers, for the line under the header.</summary>
public sealed record ActiveAlarmsDto(IReadOnlyList<AlarmTowerDto> Towers, IReadOnlyList<ActiveIncidentDto> Incidents);

/// <param name="State">A tower whose own state is an alarm, however old its last report.</param>
public sealed record AlarmTowerDto(
    Guid Id, string Name,
    [property: JsonConverter(typeof(JsonStringEnumConverter<DeviceState>))] DeviceState State,
    bool Guard = false);

/// <param name="Towers">Those of the incident that are sounding now and that the caller may see.</param>
public sealed record ActiveIncidentDto(string Title, bool Drill, IReadOnlyList<ActiveIncidentTowerDto> Towers);

/// <param name="Guard">A River Guard, which is counted apart from towers.</param>
public sealed record ActiveIncidentTowerDto(Guid Id, string Name, bool Guard = false);
