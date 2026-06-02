using RiverSentry.Contracts.DTOs;

namespace RiverSentry.UI.Shared.Services;

/// <summary>
/// Lightweight UI-state cache so the device detail page can render immediately
/// from the already-loaded device list before refreshing from the API.
/// </summary>
public class DeviceCacheState
{
    private Dictionary<Guid, DeviceDto> _devicesById = [];

    public void ReplaceDevices(IEnumerable<DeviceDto> devices)
    {
        _devicesById = devices.ToDictionary(device => device.Id);
    }

    public DeviceDto? GetDevice(Guid deviceId)
    {
        return _devicesById.TryGetValue(deviceId, out var device)
            ? device
            : null;
    }

    public void UpsertDevice(DeviceDto device)
    {
        _devicesById[device.Id] = device;
    }
}