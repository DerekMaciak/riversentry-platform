using System.Text.Json.Serialization;
using RiverSentry.Domain.Enums;

namespace RiverSentry.Contracts.DTOs.V1;

// The central monitor, event history, follows and notifications. Anything not measured, not current or not
// for this caller is null: null never means "fine".

/// <param name="State">The state that may be shown: Unknown when the report is absent or old, unless an alarm.</param>
/// <param name="Current">Heard within <see cref="MonitorDto.StaleAfterMinutes"/>. Always false for a model that does not report.</param>
/// <param name="Health">fault, warning, incomplete, ok or unknown; null for the public.</param>
/// <param name="Role">What the caller may do with it; null for a tower seen only as the public sees it.</param>
public sealed record MonitorTowerDto(
    Guid Id, string Name, Guid? FamilyId, string? FamilyName, IReadOnlyList<Guid> AreaIds,
    string TypeCode, string TypeName, double Latitude, double Longitude, string? Location,
    DeviceState State, bool Reports, bool Current, DateTime? LastHeardAt, bool Disarmed, bool WaterSensorFault,
    string? Health, double? BatteryVolts, double? DcVolts, bool? Water1, bool? Water2, string? Firmware,
    string? Cause, AccessRole? Role, bool IsPublic, bool AwaitingRegistration, bool Simulated, bool Following,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Verified = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Disabled = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTime? DisabledUntil = null);

public sealed record MonitorGroupDto(Guid Id, string Name);

public sealed record MonitorAreaDto(Guid Id, string Name, IReadOnlyList<Guid> FamilyIds);

public sealed record MonitorTypeDto(string Code, string Name);

/// <param name="Id">An old-style alarm, from a tower that does not upload incidents.</param>
public sealed record MonitorAlertDto(Guid Id, Guid TowerId, string TowerName, AlarmType AlarmType, DateTime StartedAt);

public sealed record MonitorDto(
    DateTime At, int StaleAfterMinutes, IReadOnlyList<MonitorTowerDto> Towers, IReadOnlyList<IncidentDto> Incidents,
    IReadOnlyList<MonitorAlertDto> Alerts, IReadOnlyList<MonitorGroupDto> Families,
    IReadOnlyList<MonitorAreaDto> Areas, IReadOnlyList<MonitorTypeDto> Types);

/// <summary>One report as it was stored: what the tower measured then, not what is true now.</summary>
public sealed record TowerReportRowDto(
    DateTime MeasuredAt, DateTime ReceivedAt, string State, string Health, double? BatteryVolts, double? DcVolts,
    bool? Water1, bool? Water2, IReadOnlyList<string> Faults, string? Firmware, long UptimeSeconds, long BootCounter,
    string? CarriedBy,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Verified = null);

/// <summary>The tower's record, for those who manage it and River Sentry.</summary>
public sealed record TowerRecordDto(
    string PermanentId, string? HardwareVersion, string? FirmwareVersion, string? WifiNetwork, string? WifiAddress,
    int? WifiSignalDbm, double? Elevation, double? Altitude, double? WaterElevation, double? HeightAboveWater,
    DateTime? InstalledAt, DateTime? LastServiceAt, DateTime? RegisteredAt, DateTime? LastUploadAt,
    DateTime CreatedAt, DateTime? UpdatedAt, string? OwnerAddress);

/// <param name="Kind">alarm, drill, armDisarm, remote, command, restart, fault, connection, maintenance, key or other.</param>
/// <param name="TimeIsReceipt">The tower had no time it could be believed by: this is when the cloud got it.</param>
public sealed record TowerHistoryEventDto(
    string Id, DateTime At, bool TimeIsReceipt, DateTime? ReceivedAt, string Kind, string What, string? Detail,
    Guid TowerId, string TowerName, string? FamilyName, Guid? IncidentId, string? IncidentNumber,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Verified = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool NeedsReview = false);

public sealed record EventPageDto(
    DateTime At, int Page, int PageSize, bool More, IReadOnlyList<TowerHistoryEventDto> Events);

/// <param name="Name">Null when the caller can no longer see what was followed.</param>
/// <param name="Scope">tower, family or area.</param>
public sealed record FollowDto(
    Guid Id, string Scope, Guid TargetId, string? Name, IReadOnlyList<string> Events, DateTime CreatedAt);

/// <summary>Give exactly one of the three ids. <see cref="Events"/> left out means the usual choice.</summary>
public sealed record FollowRequest(Guid? TowerId, Guid? FamilyId, Guid? AreaId, IReadOnlyList<string>? Events);

public sealed record NotificationDto(
    Guid Id, string Kind, Guid TowerId, string Title, string Body, DateTime OccurredAt, DateTime CreatedAt,
    DateTime? ReadAt, Guid? IncidentId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Verified = null);

/// <summary>Where notifications can reach this person today.</summary>
public sealed record NotificationChannelsDto(bool InApp, bool Push, bool Email);

public sealed record NotificationPageDto(
    int Unread, IReadOnlyList<NotificationDto> Items, bool More, NotificationChannelsDto Channels);

/// <param name="Unread">Unread lines.</param>
/// <param name="Entries">Entries with something unread.</param>
/// <param name="Alarms">Real alarms (not drills) on now among the caller's notifications, read or not.</param>
/// <param name="AlarmId">The newest of those, so that a new one can be announced.</param>
public sealed record UnreadDto(int Unread, int Entries = 0, int Alarms = 0, Guid? AlarmId = null, string? AlarmTitle = null);
