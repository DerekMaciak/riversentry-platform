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

    private readonly PublicListing _listing;

    public DeviceService(IDeviceRepository deviceRepo, IDeviceStatusRepository statusRepo, PublicListing listing)
    {
        _listing = listing;
        _deviceRepo = deviceRepo;
        _statusRepo = statusRepo;
    }

    public async Task<IReadOnlyList<DeviceDto>> GetAllDevicesAsync(CancellationToken ct = default)
    {
        var devices = await _deviceRepo.GetListedAsync(_listing.Listed, ct);
        return devices.Where(_listing.Lists).Select(MapToDto).ToList();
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
        // A stored status row must not say Armed for a tower that is disabled.
        if (status is not null && device.RemoteDisable != 0) status.State = device.ShownState;
        return new DeviceDetailDto
        {
            Device = MapToDto(device),
            LatestStatus = status
        };
    }

    public async Task<IReadOnlyList<MapMarkerDto>> GetMapMarkersAsync(CancellationToken ct = default)
    {
        var devices = await _deviceRepo.GetListedAsync(_listing.Listed, ct);
        return devices.Where(_listing.Lists).Select(d => new MapMarkerDto
        {
            DeviceId = d.Id,
            Name = NameOf(d),
            Latitude = d.Latitude,
            Longitude = d.Longitude,
            State = d.ShownState,
            IsOnline = OnlineOf(d),
            ReportsState = d.ReportsState,
            LastStatusAt = d.LastStatusAt,
            FamilyName = d.Family?.Name,
            ProductTypeCode = d.ProductType?.Code
        }).ToList();
    }

    public async Task<DeviceStatusDto?> GetLatestStatusAsync(Guid deviceId, CancellationToken ct = default)
    {
        if (await GetPublicAsync(deviceId, ct) is not { } device) return null;

        var status = await ReadLatestStatusAsync(deviceId, ct);
        if (status is not null && device.RemoteDisable != 0) status.State = device.ShownState;
        return status;
    }

    private async Task<Device?> GetPublicAsync(Guid id, CancellationToken ct)
    {
        var device = await _deviceRepo.GetByIdAsync(id, ct);
        return device is not null && _listing.Lists(device) ? device : null;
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

    // A model without software keeps what is recorded. One that reports is online only while it is heard.
    private static bool OnlineOf(Device d) =>
        !d.IsDisabled && d.IsOnline && (!d.ReportsState || ReportedState.IsFresh(d.LastStatusAt));

    private static string NameOf(Device d) => d.IsDisabled ? d.Name + ReportedState.DisabledSuffix : d.Name;

    private static DeviceDto MapToDto(Device d) => new()
    {
        Id = d.Id,
        Name = NameOf(d),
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
        State = d.ShownState,
        IsOnline = OnlineOf(d),
        ReportsState = d.ReportsState,
        LastStatusAt = d.LastStatusAt,
        LastCommunicationCheckAt = d.LastCommunicationCheckAt,
        InstalledDate = d.InstalledAt,
        FirmwareVersion = d.FirmwareVersion,
        HardwareVersion = d.HardwareVersion
    };
}
