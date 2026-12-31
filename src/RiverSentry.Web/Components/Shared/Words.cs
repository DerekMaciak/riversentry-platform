using RiverSentry.Domain.Enums;

namespace RiverSentry.Web.Components.Shared;

/// <summary>How things are called on screen.</summary>
public static class Words
{
    /// <summary>"1 tower", "3 towers", "2 families".</summary>
    public static string Count(int n, string one, string? many = null) => $"{n} {(n == 1 ? one : many ?? one + "s")}";

    // What an alarm is called, the same on every screen.
    public const string DrillAlarm = "DRILL: not a real alarm";
    public const string FloodAlarm = "FLOOD ALARM";
    public const string SilentAlarm = "SILENT ALARM";
    public const string HighWaterAlarm = "HIGH WATER ALARM";
    public const string FloodWarning = "FLOOD WARNING";

    public static string AlarmHead(AlarmType type) => type == AlarmType.HighWaterAlarm ? HighWaterAlarm : FloodWarning;

    public static string AlarmKind(AlarmType type) => type == AlarmType.HighWaterAlarm ? "High water alarm" : "Flood warning";

    public static string Service(ServiceType type) => type switch
    {
        ServiceType.FirmwareUpdate => "Firmware update",
        ServiceType.BatteryReplacement => "Battery replacement",
        ServiceType.SensorCalibration => "Sensor calibration",
        _ => type.ToString()
    };

    public static string Allows(AccessRole role) => role switch
    {
        AccessRole.Viewer => "see its towers, their health and maintenance history",
        AccessRole.Administrator => "do all a viewer can, edit towers, record maintenance and manage viewers",
        _ => "do all an administrator can, manage administrators and choose whether towers are shown to the public"
    };
}
