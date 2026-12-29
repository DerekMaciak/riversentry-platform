using RiverSentry.Domain;
using RiverSentry.Domain.Enums;

namespace RiverSentry.UI.Shared.Services;

/// <summary>
/// How the screens word what is known about a tower; the rule itself is <see cref="ReportedState"/>.
/// </summary>
public static class TowerStatus
{
    public static bool IsAlarm(DeviceState state) => ReportedState.IsAlarm(state);

    public static bool IsFresh(DateTime? reportedAt, DateTime? nowUtc = null) => ReportedState.IsFresh(reportedAt, nowUtc);

    /// <summary>The state that may be shown.</summary>
    public static DeviceState Shown(DeviceState state, DateTime? reportedAt, DateTime? nowUtc = null) =>
        ReportedState.Shown(state, reportedAt, nowUtc);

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

        var age = (nowUtc ?? DateTime.UtcNow) - ReportedState.AsUtc(at);
        if (age.TotalMinutes < 1) return "Just now";
        if (age.TotalHours < 1) return $"{(int)age.TotalMinutes} min ago";
        if (age.TotalDays < 1) return $"{(int)age.TotalHours} h ago";
        if (age.TotalDays < 7) return $"{(int)age.TotalDays} d ago";
        return ReportedState.AsUtc(at).ToString("MMM d, yyyy HH:mm 'UTC'", System.Globalization.CultureInfo.InvariantCulture);
    }
}
