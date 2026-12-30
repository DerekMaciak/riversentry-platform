using RiverSentry.Domain.Enums;

namespace RiverSentry.Domain;

/// <summary>
/// What may be said about a tower: old or absent reports are Unknown, except that an alarm never
/// disappears by going stale (docs/ux/design.md, section 1). GET /api/devices does not use this yet.
/// </summary>
public static class ReportedState
{
    /// <summary>Assumed by the mockups. The real limit is the owner's decision (docs/ux/design.md).</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(30);

    /// <summary>
    /// Ends the name of a disabled tower in GET /api/devices, so that apps which only know the old shape say so.
    /// </summary>
    public const string DisabledSuffix = " (DISABLED)";

    public static bool IsAlarm(DeviceState state) => state is DeviceState.AlarmWater
        or DeviceState.AlarmUpstream or DeviceState.AlarmSilent or DeviceState.AlarmDrill;

    public static bool IsFresh(DateTime? reportedAt, DateTime? nowUtc = null) =>
        reportedAt is { } at && (nowUtc ?? DateTime.UtcNow) - AsUtc(at) <= StaleAfter;

    public static DeviceState Shown(DeviceState state, DateTime? reportedAt, DateTime? nowUtc = null) =>
        IsAlarm(state) || IsFresh(reportedAt, nowUtc) ? state : DeviceState.Unknown;

    /// <summary>A model with no software is Armed and nothing else, apart from an alarm recorded for it.</summary>
    public static DeviceState ForDevice(bool reports, DeviceState state, DateTime? reportedAt, DateTime? nowUtc = null) =>
        reports ? Shown(state, reportedAt, nowUtc) : IsAlarm(state) ? state : DeviceState.Armed;

    /// <summary>The database returns times without a kind; all of them are stored as UTC.</summary>
    public static DateTime AsUtc(DateTime at) =>
        at.Kind == DateTimeKind.Local ? at.ToUniversalTime() : DateTime.SpecifyKind(at, DateTimeKind.Utc);
}
