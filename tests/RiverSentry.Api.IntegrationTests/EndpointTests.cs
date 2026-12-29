using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using RiverSentry.Contracts.DTOs;
using RiverSentry.Domain.Enums;

namespace RiverSentry.Api.IntegrationTests;

/// <summary>The other routes the website relies on, against a real database.</summary>
[Collection(ApiCollection.Name)]
public class EndpointTests(ApiFixture api)
{
    [Fact]
    public async Task The_tests_run_against_their_own_database()
    {
        var name = await api.WithDbAsync(db => Task.FromResult(db.Database.GetDbConnection().Database));

        Assert.Equal(api.DatabaseName, name);
    }

    [Fact]
    public async Task Startup_applied_every_migration()
    {
        var pending = await api.WithDbAsync(db => db.Database.GetPendingMigrationsAsync());

        Assert.Empty(pending);
    }

    [Theory]
    [InlineData("/health")]
    [InlineData("/api/devices/markers")]
    [InlineData("/api/families")]
    [InlineData("/api/alerts")]
    [InlineData("/api/alerts/active")]
    [InlineData("/api/dashboard/stats")]
    public async Task Public_route_answers_without_credentials(string route)
    {
        using var response = await api.CreateClient().GetAsync(route);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Device_detail_includes_the_latest_status()
    {
        var detail = await api.CreateClient()
            .GetFromJsonAsync<DeviceDetailDto>($"/api/devices/{api.FullDeviceId}/detail");

        Assert.Equal("Contract full", detail!.Device.Name);
        Assert.Equal(DeviceState.Armed, detail.LatestStatus!.State);
        Assert.True(detail.LatestStatus.WaterWitch1);
        Assert.Equal(12.3, detail.LatestStatus.BatteryVolts);
    }

    [Theory]
    [InlineData("")]
    [InlineData("/detail")]
    [InlineData("/status")]
    public async Task Unknown_device_is_not_found(string suffix)
    {
        using var response = await api.CreateClient().GetAsync($"/api/devices/{Guid.NewGuid()}{suffix}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Maintenance_is_refused_without_a_key()
    {
        using var response = await api.CreateClient().GetAsync("/api/maintenance");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
