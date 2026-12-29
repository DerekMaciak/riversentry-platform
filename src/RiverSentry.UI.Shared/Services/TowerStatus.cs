using RiverSentry.Domain.Enums;

namespace RiverSentry.UI.Shared.Services;

/// <summary>
/// The one place the screens decide what is known about a tower. Old or absent reports are Unknown,
/// except that an alarm never disappears by going stale (docs/ux/design.md, section 1).
/// </summary>
public static class TowerStatus
{
    /// <summary>Assumed by the mockups. The real limit is the owner's decision (docs/ux/design.md).</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(30);

    public static bool IsAlarm(DeviceState state) => state is DeviceState.AlarmWater
        or DeviceState.AlarmUpstream or DeviceState.AlarmSilent or DeviceState.AlarmDrill;

    public static bool IsFresh(DateTime? reportedAt, DateTime? nowUtc = null) =>
        reportedAt is { } at && (nowUtc ?? DateTime.UtcNow) - AsUtc(at) <= StaleAfter;

    /// <summary>The state that may be shown.</summary>
    public static DeviceState Shown(DeviceState state, DateTime? reportedAt, DateTime? nowUtc = null) =>
        IsAlarm(state) || IsFresh(reportedAt, nowUtc) ? state : DeviceState.Unknown;

    public static string Word(DeviceState state) => state switch
    {
        DeviceState.Armed => "Armed",
        DeviceState.AlarmWater => "Water Alarm",
        DeviceState.AlarmUpstream => "Upstream Alarm",
        DeviceState.AlarmSilent => "Silent Alarm",
        DeviceState.AlarmDrill => "Drill / Test",
        DeviceState.Offline => "Offline",
        _ => "Unknown"
    };

    public static string CssClass(DeviceState state) => state switch
    {
        DeviceState.Armed => "armed",
        DeviceState.AlarmWater or DeviceState.AlarmUpstream => "alarm",
        DeviceState.AlarmSilent => "silent",
        DeviceState.AlarmDrill => "drill",
        DeviceState.Offline => "offline",
        _ => "unknown"
    };

    /// <summary>"Never reported", or how long ago the last report was received.</summary>
    public static string Age(DateTime? reportedAt, DateTime? nowUtc = null)
    {
        if (reportedAt is not { } at) return "Never reported";

        var age = (nowUtc ?? DateTime.UtcNow) - AsUtc(at);
        if (age.TotalMinutes < 1) return "Just now";
        if (age.TotalHours < 1) return $"{(int)age.TotalMinutes} min ago";
        if (age.TotalDays < 1) return $"{(int)age.TotalHours} h ago";
        if (age.TotalDays < 7) return $"{(int)age.TotalDays} d ago";
        return AsUtc(at).ToString("MMM d, yyyy HH:mm 'UTC'", System.Globalization.CultureInfo.InvariantCulture);
    }

    // The database returns times without a kind; all of them are stored as UTC.
    private static DateTime AsUtc(DateTime at) =>
        at.Kind == DateTimeKind.Local ? at.ToUniversalTime() : DateTime.SpecifyKind(at, DateTimeKind.Utc);
}
