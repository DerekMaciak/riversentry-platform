using System.Net;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;

namespace RiverSentry.Api.IntegrationTests;

/// <summary>The reads added for the website.</summary>
public sealed class WebRouteTests : IAsyncLifetime
{
    private readonly SignedInHost _host = new();
    private readonly AppUser _admin = Database.NewUser(admin: true);
    private readonly AppUser _viewer = Database.NewUser();
    private readonly Family _family = new() { Id = Guid.NewGuid(), Name = "Web route family" };
    private readonly Device _private = Database.NewDevice("WEBROUTE0001");

    public async Task InitializeAsync()
    {
        _private.FamilyId = _family.Id;
        _private.PublicVisibility = false;
        var now = DateTime.UtcNow;
        await _host.SaveAsync(_admin, _viewer, _family, _private,
            new AccessGrant { Id = Guid.NewGuid(), UserId = _viewer.Id, FamilyId = _family.Id, Role = AccessRole.Viewer },
            new DeviceStatus { Id = Guid.NewGuid(), DeviceId = _private.Id, MainVolts = 11, ReceivedAt = now.AddHours(-2) },
            new DeviceStatus { Id = Guid.NewGuid(), DeviceId = _private.Id, MainVolts = 12.5, ReceivedAt = now });
    }

    public async Task DisposeAsync() => await _host.DisposeAsync();

    [Fact]
    public async Task The_newest_report_of_a_private_tower_is_given_only_to_people_with_access()
    {
        var url = $"/api/v1/towers/{_private.Id}/status";

        var status = await SignedInHost.JsonAsync(await _host.As(_viewer).GetAsync(url));

        Assert.Equal(12.5, status.GetProperty("mainVolts").GetDouble());
        Assert.EndsWith("Z", status.GetProperty("receivedAt").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await _host.Anonymous().GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _host.As("stranger").GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await _host.Anonymous().GetAsync($"/api/devices/{_private.Id}/status")).StatusCode);
    }

    [Fact]
    public async Task River_Sentry_reads_one_persons_access()
    {
        var client = _host.As(_admin);

        var user = await SignedInHost.JsonAsync(await client.GetAsync($"/api/v1/users/{_viewer.Id}"));
        var grants = await SignedInHost.JsonAsync(await client.GetAsync($"/api/v1/users/{_viewer.Id}/grants"));

        Assert.Equal(_viewer.Email, user.GetProperty("email").GetString());
        Assert.Equal("Web route family", Assert.Single(grants.EnumerateArray()).GetProperty("scopeName").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/users/{Guid.NewGuid()}")).StatusCode);
    }

    [Fact]
    public async Task The_audit_log_can_be_filtered_by_action()
    {
        var client = _host.As(_admin);

        var created = await SignedInHost.JsonAsync(await client.GetAsync("/api/v1/audit?action=Created&take=200"));
        var deleted = await SignedInHost.JsonAsync(await client.GetAsync("/api/v1/audit?action=Deleted&take=200"));

        Assert.NotEqual(0, created.GetArrayLength());
        Assert.All(created.EnumerateArray(), e => Assert.Equal("Created", e.GetProperty("action").GetString()));
        Assert.Equal(0, deleted.GetArrayLength());
    }
}
