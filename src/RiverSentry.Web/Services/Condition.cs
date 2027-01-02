using RiverSentry.Domain.Enums;
using RiverSentry.UI.Shared.Services;

namespace RiverSentry.Web.Services;

/// <summary>
/// The one way towers are counted by state, so that the words, the order and the numbers agree on every page.
/// Each tower is in exactly one. Offline and unknown are never counted as armed.
/// </summary>
public static class Condition
{
    public sealed record Kind(string Key, string Word, string Icon, string Css);

    /// <summary>Most urgent first.</summary>
    public static readonly IReadOnlyList<Kind> All =
    [
        new("alarm", "Alarm", "alarm", "alarm"),
        new("drill", "Drill", "drill", "drill"),
        // A demo tower in alarm: made up, so it is never in the count of real alarms.
        new("sim", "Simulated", "drill", "sim"),
        new("fault", "Fault", "fault", "disarmed"),
        new("disarmed", "Disarmed", "offline", "disarmed"),
        new("disabled-tower", "Disabled", "offline", "disabled-tower"),
        new("offline", "Offline", "offline", "offline"),
        new("unknown", "Unknown", "unknown", "unknown"),
        new("armed", "Armed", "ok", "armed"),
        new(TowerStatus.UnmonitoredCss, TowerStatus.UnmonitoredWord, TowerStatus.UnmonitoredIcon, TowerStatus.UnmonitoredCss)
    ];

    /// <summary>
    /// "Armed" is confirmed: heard lately and saying so. A model without software is "Armed, not monitored".
    /// </summary>
    public static string Of(DeviceState state, bool disabled, bool reports, bool current, bool disarmed, bool fault) =>
        state == DeviceState.AlarmDrill ? "drill"
        : TowerStatus.IsAlarm(state) ? "alarm"
        : disabled ? "disabled-tower"
        : TowerStatus.Unmonitored(state, disabled, disarmed, reports) ? TowerStatus.UnmonitoredCss
        : !reports && disarmed ? "disarmed"
        : state == DeviceState.Offline ? "offline"
        : !current ? "unknown"
        : disarmed ? "disarmed"
        : fault ? "fault"
        : state == DeviceState.Armed ? "armed"
        : "unknown";

    public static string Of(TowerView t) =>
        Of(t.State, t.Disabled, t.Reports, t.Current, t.Disarmed, t.Fault) is var key && key == "alarm" && t.Demo ? "sim" : key;

    /// <summary>For lists: what needs attention first; a model that does not report goes last.</summary>
    public static int Urgency(string key, bool reports) => key switch
    {
        "alarm" => 0, "drill" => 1, "sim" => 1, "disabled-tower" => 2, "fault" => 2, "disarmed" => 3, "offline" => 4, "unknown" => 4,
        _ => reports ? 5 : 6
    };
}
