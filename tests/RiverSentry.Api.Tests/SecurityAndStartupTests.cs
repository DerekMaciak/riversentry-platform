using System.Reflection;
using Microsoft.Extensions.Logging.Abstractions;
using RiverSentry.Api.Controllers;
using RiverSentry.Api.Security;
using RiverSentry.Api.Services;

namespace RiverSentry.Api.Tests;

public class SecurityAndStartupTests
{
    [Theory]
    [InlineData(null, null)]
    [InlineData(null, "anything")]
    [InlineData("", "")]
    [InlineData("secret", null)]
    [InlineData("secret", "")]
    [InlineData("secret", "wrong")]
    [InlineData("secret", "Secret")]
    public void Maintenance_key_is_refused(string? configured, string? supplied) =>
        Assert.False(RequireMaintenanceKeyAttribute.IsValid(configured, supplied));

    [Fact]
    public void Maintenance_key_is_accepted_when_it_matches() =>
        Assert.True(RequireMaintenanceKeyAttribute.IsValid("secret", "secret"));

    [Fact]
    public void Maintenance_controller_requires_the_key() =>
        Assert.NotNull(typeof(MaintenanceController).GetCustomAttribute<RequireMaintenanceKeyAttribute>());

    [Fact]
    public void Device_list_stays_open_for_the_store_app() =>
        Assert.Null(typeof(DevicesController).GetCustomAttribute<RequireMaintenanceKeyAttribute>());

    [Fact]
    public async Task Startup_work_is_retried_until_it_succeeds()
    {
        var calls = 0;
        await StartupRetry.RunAsync(
            () => ++calls < 3 ? throw new InvalidOperationException() : Task.CompletedTask,
            [TimeSpan.Zero, TimeSpan.Zero], NullLogger.Instance);

        Assert.Equal(3, calls);
    }

    [Fact]
    public async Task Startup_failure_is_thrown_after_the_last_retry()
    {
        var calls = 0;
        await Assert.ThrowsAsync<InvalidOperationException>(() => StartupRetry.RunAsync(
            () => { calls++; throw new InvalidOperationException(); },
            [TimeSpan.Zero], NullLogger.Instance));

        Assert.Equal(2, calls);
    }
}
