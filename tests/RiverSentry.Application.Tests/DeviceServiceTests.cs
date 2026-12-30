using RiverSentry.Application.Interfaces;
using RiverSentry.Application.Services;
using RiverSentry.Domain;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;

namespace RiverSentry.Application.Tests;

public class DeviceServiceTests
{
    [Fact]
    public async Task GetDeviceDetailAsync_ReturnsDeviceAndLatestStatus()
    {
        var deviceId = Guid.NewGuid();
        var receivedAt = DateTime.UtcNow;
        var service = new DeviceService(
            new FakeDeviceRepository(new Device
            {
                Id = deviceId,
                Name = "Tower 1",
                ProductType = new ProductType { Id = 1, Code = "RS-1A", ReportsState = false },
                Latitude = 30.1,
                Longitude = -99.2,
                State = DeviceState.Armed,
                IsOnline = true
            }),
            new FakeDeviceStatusRepository(new DeviceStatus
            {
                DeviceId = deviceId,
                State = DeviceState.Armed,
                MainVolts = 12.4,
                BatteryVolts = 4.1,
                WaterWitch1 = true,
                WaterWitch2 = false,
                WifiConnected = true,
                ReceivedAt = receivedAt
            }), new PublicListing());

        var detail = await service.GetDeviceDetailAsync(deviceId);

        Assert.NotNull(detail);
        Assert.Equal(deviceId, detail.Device.Id);
        Assert.Equal("Tower 1", detail.Device.Name);
        Assert.NotNull(detail.LatestStatus);
        Assert.Equal(12.4, detail.LatestStatus.MainVolts);
        Assert.True(detail.LatestStatus.WaterWitch1);
        Assert.Equal(receivedAt, detail.LatestStatus.ReceivedAt);
    }

    [Fact]
    public async Task GetDeviceDetailAsync_ReturnsNull_WhenDeviceIsMissing()
    {
        var service = new DeviceService(
            new FakeDeviceRepository(null),
            new FakeDeviceStatusRepository(null), new PublicListing());

        var detail = await service.GetDeviceDetailAsync(Guid.NewGuid());

        Assert.Null(detail);
    }

    private sealed class FakeDeviceRepository(Device? device) : IDeviceRepository
    {
        public Task<IReadOnlyList<Device>> GetAllAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<Device>>(device is null ? [] : [device]);

        public Task<Device?> GetByIdAsync(Guid id, CancellationToken ct = default)
            => Task.FromResult(device?.Id == id ? device : null);

        public Task<Device?> GetByMacAddressAsync(string macAddress, CancellationToken ct = default)
            => Task.FromResult(device?.MacAddress == macAddress ? device : null);

        public Task AddAsync(Device device, CancellationToken ct = default) => Task.CompletedTask;

        public Task UpdateAsync(Device device, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class FakeDeviceStatusRepository(DeviceStatus? status) : IDeviceStatusRepository
    {
        public Task<DeviceStatus?> GetLatestAsync(Guid deviceId, CancellationToken ct = default)
            => Task.FromResult(status?.DeviceId == deviceId ? status : null);

        public Task<IReadOnlyList<DeviceStatus>> GetHistoryAsync(Guid deviceId, int count = 50, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<DeviceStatus>>(status?.DeviceId == deviceId ? [status] : []);

        public Task AddAsync(DeviceStatus status, CancellationToken ct = default) => Task.CompletedTask;
    }
}
