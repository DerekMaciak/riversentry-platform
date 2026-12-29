using RiverSentry.Application.Interfaces;
using RiverSentry.Contracts.DTOs;
using RiverSentry.Domain;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;

namespace RiverSentry.Application.Services;

/// <summary>
/// Serves the anonymous routes, so it only ever returns publicly visible devices. Signed-in and
/// maintenance callers that may see private devices must not go through here.
/// </summary>
public class DeviceService
{
    private readonly IDeviceRepository _deviceRepo;
    private readonly IDeviceStatusRepository _statusRepo;

    public DeviceService(IDeviceRepository deviceRepo, IDeviceStatusRepository statusRepo)
    {
        _deviceRepo = deviceRepo;
        _statusRepo = statusRepo;
    }

    public async Task<IReadOnlyList<DeviceDto>> GetAllDevicesAsync(CancellationToken ct = default)
    {
        var devices = await _deviceRepo.GetAllAsync(ct);
        return devices.Where(d => d.IsPubliclyVisible).Select(MapToDto).ToList();
    }

    public async Task<DeviceDto?> GetDeviceByIdAsync(Guid id, CancellationToken ct = default)
    {
        var device = await GetPublicAsync(id, ct);
        return device is null ? null : MapToDto(device);
    }

    public async Task<DeviceDetailDto?> GetDeviceDetailAsync(Guid id, CancellationToken ct = default)
    {
        var device = await GetPublicAsync(id, ct);
        if (device is null) return null;

        var status = await ReadLatestStatusAsync(id, ct);
        return new DeviceDetailDto
        {
            Device = MapToDto(device),
            LatestStatus = status
        };
    }

    public async Task<IReadOnlyList<MapMarkerDto>> GetMapMarkersAsync(CancellationToken ct = default)
    {
        var devices = await _deviceRepo.GetAllAsync(ct);
        return devices.Where(d => d.IsPubliclyVisible).Select(d => new MapMarkerDto
        {
            DeviceId = d.Id,
            Name = d.Name,
            Latitude = d.Latitude,
            Longitude = d.Longitude,
            State = StateOf(d),
            IsOnline = d.IsOnline && (d.LastIngestAt is null || ReportedState.IsFresh(d.LastStatusAt)),
            LastStatusAt = d.LastStatusAt,
            FamilyName = d.Family?.Name,
            ProductTypeCode = d.ProductType?.Code
        }).ToList();
    }

    public async Task<DeviceStatusDto?> GetLatestStatusAsync(Guid deviceId, CancellationToken ct = default)
        => await GetPublicAsync(deviceId, ct) is null ? null : await ReadLatestStatusAsync(deviceId, ct);

    private async Task<Device?> GetPublicAsync(Guid id, CancellationToken ct)
    {
        var device = await _deviceRepo.GetByIdAsync(id, ct);
        return device is { IsPubliclyVisible: true } ? device : null;
    }

    private async Task<DeviceStatusDto?> ReadLatestStatusAsync(Guid deviceId, CancellationToken ct)
    {
        var status = await _statusRepo.GetLatestAsync(deviceId, ct);
        if (status is null) return null;

        return new DeviceStatusDto
        {
            DeviceId = status.DeviceId,
            State = status.State,
            MainVolts = status.MainVolts,
            BatteryVolts = status.BatteryVolts,
            WaterWitch1 = status.WaterWitch1,
            WaterWitch2 = status.WaterWitch2,
            WifiConnected = status.WifiConnected,
            ReceivedAt = status.ReceivedAt
        };
    }

    // A tower that uploads goes Unknown when it falls silent. One that never has is sent as stored, as the store
    // app has always had it (docs/implementation-plan.md, phase 2 notes).
    private static DeviceState StateOf(Device d) =>
        d.LastIngestAt is null ? d.State : ReportedState.Shown(d.State, d.LastStatusAt);

    private static DeviceDto MapToDto(Device d) => new()
    {
        Id = d.Id,
        Name = d.Name,
        ProductTypeCode = d.ProductType?.Code,
        ProductTypeName = d.ProductType?.Name,
        FamilyName = d.Family?.Name,
        Latitude = d.Latitude,
        Longitude = d.Longitude,
        Altitude = d.Altitude,
        Elevation = d.Elevation,
        WaterElevation = d.WaterElevation,
        HeightAboveWater = d.HeightAboveWater,
        LocationDescription = d.LocationDescription,
        // Notes are for signed-in users with access; this service only serves anonymous routes.
        Notes = null,
        State = StateOf(d),
        IsOnline = d.IsOnline && (d.LastIngestAt is null || ReportedState.IsFresh(d.LastStatusAt)),
        LastStatusAt = d.LastStatusAt,
        LastCommunicationCheckAt = d.LastCommunicationCheckAt,
        InstalledDate = d.InstalledAt,
        FirmwareVersion = d.FirmwareVersion,
        HardwareVersion = d.HardwareVersion
    };
}
