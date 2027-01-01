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
        DeviceState.AlarmWater or DeviceState.AlarmUpstream => "Flood alarm",
        DeviceState.AlarmSilent => "Silent alarm",
        DeviceState.AlarmDrill => "Drill",
        DeviceState.Offline => "Offline",
        _ => "Unknown"
    };

    /// <summary>Why the tower is alarming, as far as the state tells. Null when it is not.</summary>
    public static string? Cause(DeviceState state) => state switch
    {
        DeviceState.AlarmWater => "Water detected at this tower",
        DeviceState.AlarmUpstream => "Triggered by another tower (which one is not reported yet)",
        DeviceState.AlarmSilent => "Silent alarm: no siren at the tower",
        DeviceState.AlarmDrill => "Drill or test, not a real alarm",
        _ => null
    };

    public static string CssClass(DeviceState state) => state switch
    {
        DeviceState.Armed => "armed",
        DeviceState.AlarmWater or DeviceState.AlarmUpstream => "alarm",
        DeviceState.AlarmSilent => "alarm silent",
        DeviceState.AlarmDrill => "drill",
        DeviceState.Offline => "offline",
        _ => "unknown"
    };

    public static string IconName(DeviceState state) => state switch
    {
        DeviceState.Armed => "ok",
        DeviceState.AlarmWater or DeviceState.AlarmUpstream or DeviceState.AlarmSilent => "alarm",
        DeviceState.AlarmDrill => "drill",
        DeviceState.Offline => "offline",
        _ => "unknown"
    };

    /// <summary>
    /// A model with no software: armed by how it is built, and never heard from. Drawn grey, and not counted with
    /// the towers that are confirmed armed.
    /// </summary>
    public const string UnmonitoredWord = "Armed, not monitored";

    public const string DisabledWord = "Disabled: not protecting";

    /// <summary>
    /// The word, style and icon for a tower, the same on every screen. An alarm is shown whatever else is true;
    /// otherwise disabled comes before disarmed, and both before the reported state.
    /// </summary>
    public static (string Word, string CssClass, string IconName) Look(DeviceState state, bool disabled, bool disarmed) =>
        IsAlarm(state) ? (Word(state), CssClass(state), IconName(state))
        : disabled ? (DisabledWord, "disabled-tower", "offline")
        : disarmed ? ("Disarmed", "disarmed", "offline")
        : (Word(state), CssClass(state), IconName(state));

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
