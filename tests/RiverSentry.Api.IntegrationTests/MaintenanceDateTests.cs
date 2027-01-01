using System.Net;
using System.Net.Http.Json;

namespace RiverSentry.Api.IntegrationTests;

/// <summary>The history is public: a date that cannot be true is refused, not recorded.</summary>
public sealed class MaintenanceDateTests : IAsyncLifetime
{
    private readonly SignedInHost _host = new();

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _host.DisposeAsync();

    [Fact]
    public async Task Future_and_emptied_dates_are_refused()
    {
        var admin = Database.NewUser(admin: true);
        var tower = Database.NewDevice("MAINT0000001", null);
        await _host.SaveAsync(admin, tower);
        var client = _host.As(admin);

        async Task<HttpStatusCode> Add(DateTime at) => (await client.PostAsJsonAsync("/api/v1/maintenance",
            new { deviceId = tower.Id, serviceType = 2, performedAt = at })).StatusCode;

        Assert.Equal(HttpStatusCode.BadRequest, await Add(DateTime.UtcNow.AddDays(10)));
        // What an emptied date box sends.
        Assert.Equal(HttpStatusCode.BadRequest, await Add(new DateTime(1, 1, 1, 18, 0, 0, DateTimeKind.Utc)));
        // Today as chosen east of here, sent as 18:00 UTC.
        Assert.Equal(HttpStatusCode.Created, await Add(DateTime.UtcNow.AddDays(1)));
    }
}
