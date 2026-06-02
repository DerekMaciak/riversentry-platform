using RiverSentry.Contracts.DTOs;
using RiverSentry.UI.Shared.Services;

namespace RiverSentry.Application.Tests;

public class DeviceCacheStateTests
{
    [Fact]
    public void ReplaceDevices_AllowsLookupByDeviceId()
    {
        var cache = new DeviceCacheState();
        var expected = new DeviceDto { Id = Guid.NewGuid(), Name = "Device 1" };

        cache.ReplaceDevices([expected]);

        var actual = cache.GetDevice(expected.Id);

        Assert.Same(expected, actual);
    }

    [Fact]
    public void UpsertDevice_ReplacesExistingDevice()
    {
        var cache = new DeviceCacheState();
        var deviceId = Guid.NewGuid();

        cache.ReplaceDevices([new DeviceDto { Id = deviceId, Name = "Old Name" }]);
        cache.UpsertDevice(new DeviceDto { Id = deviceId, Name = "New Name" });

        var actual = cache.GetDevice(deviceId);

        Assert.Equal("New Name", actual?.Name);
    }
}
