using RiverSentry.Domain.Enums;

namespace RiverSentry.Web.Components.Shared;

/// <summary>How things are called on screen.</summary>
public static class Words
{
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
