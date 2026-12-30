using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;

namespace RiverSentry.Api.IntegrationTests;

/// <summary>Accounts, the first administrator, account deletion, anonymous callers and limits.</summary>
public sealed class SignInTests : IAsyncLifetime
{
    private readonly SignedInHost _host = new();

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _host.DisposeAsync();

    private Task<AppUser> UserAsync(string externalId) =>
        _host.DbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.ExternalId == externalId));

    [Fact]
    public async Task First_sign_in_makes_one_account_with_no_access()
    {
        var client = _host.As("new-person", "New.Person@example.test");

        var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => client.GetAsync("/api/v1/me")));

        var me = await SignedInHost.JsonAsync(responses[0]);
        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.False(me.GetProperty("isPlatformAdmin").GetBoolean());
        Assert.Equal(0, me.GetProperty("grants").GetArrayLength());
        Assert.Equal("New.Person@example.test", me.GetProperty("email").GetString());
        var user = await UserAsync("new-person");
        var audit = await _host.DbAsync(db => db.AuditEntries.SingleAsync(a => a.EntityKey == user.Id.ToString()));
        Assert.Equal((ActorType.User, user.Id.ToString()), (audit.ActorType, audit.ActorId));
        Assert.DoesNotContain("example.test", audit.NewValues);
        Assert.DoesNotContain("new-person", audit.NewValues);
    }

    [Fact]
    public async Task An_unverified_email_is_neither_stored_nor_made_administrator()
    {
        await _host.As("impostor", SignedInHost.FirstAdminEmail, verified: false).GetAsync("/api/v1/me");

        var user = await UserAsync("impostor");
        Assert.False(user.IsPlatformAdmin);
        Assert.EndsWith(".invalid", user.Email);
    }

    [Fact]
    public async Task The_first_administrator_comes_from_configuration_only_while_there_is_none()
    {
        await _host.As("other", "someone@example.test").GetAsync("/api/v1/me");
        await _host.As("owner", SignedInHost.FirstAdminEmail.ToUpperInvariant()).GetAsync("/api/v1/me");

        Assert.False((await UserAsync("other")).IsPlatformAdmin);
        Assert.True((await UserAsync("owner")).IsPlatformAdmin);

        // A second account with the same address, for example another sign-in method.
        await _host.As("second", SignedInHost.FirstAdminEmail).GetAsync("/api/v1/me");
        Assert.False((await UserAsync("second")).IsPlatformAdmin);
    }

    [Fact]
    public async Task Access_can_be_given_by_verified_email()
    {
        var admin = _host.As("owner", SignedInHost.FirstAdminEmail);
        await _host.As("friend", "friend@example.test").GetAsync("/api/v1/me");
        var family = await _host.DbAsync(db => db.Families.Select(f => f.Id).FirstAsync());

        var given = await admin.PostAsJsonAsync("/api/v1/grants",
            new { email = "friend@example.test", role = "Viewer", familyId = family });
        var again = await admin.PostAsJsonAsync("/api/v1/grants",
            new { email = "friend@example.test", role = "Viewer", familyId = family });
        var unknown = await admin.PostAsJsonAsync("/api/v1/grants",
            new { email = "nobody@example.test", role = "Viewer", familyId = family });

        Assert.Equal(HttpStatusCode.Created, given.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [Fact]
    public async Task Deleting_an_account_removes_the_person_and_their_access()
    {
        var client = _host.As("leaver", "leaver@example.test");
        await client.GetAsync("/api/v1/me");
        var user = await UserAsync("leaver");
        var family = await _host.DbAsync(db => db.Families.Select(f => f.Id).FirstAsync());
        var device = await _host.DbAsync(db => db.Devices.Select(d => d.Id).FirstAsync());
        await _host.SaveAsync(
            new AccessGrant { Id = Guid.NewGuid(), UserId = user.Id, Role = AccessRole.Owner, FamilyId = family },
            new Subscription { Id = Guid.NewGuid(), UserId = user.Id, DeviceId = device },
            new DeviceRegistration { Id = Guid.NewGuid(), UserId = user.Id, PushHandle = "secret-handle" });

        var response = await client.DeleteAsync("/api/v1/me");

        var result = await SignedInHost.JsonAsync(response);
        Assert.True(result.GetProperty("personalDataRemoved").GetBoolean());
        Assert.False(result.GetProperty("signInAccountRemoved").GetBoolean());
        await _host.DbAsync(async db =>
        {
            var row = await db.Users.SingleAsync(u => u.Id == user.Id);
            Assert.DoesNotContain("leaver", row.Email + row.ExternalId + row.DisplayName);
            Assert.False(await db.AccessGrants.AnyAsync(g => g.UserId == user.Id && g.RevokedAt == null));
            Assert.False(await db.Subscriptions.AnyAsync(s => s.UserId == user.Id));
            Assert.False(await db.DeviceRegistrations.AnyAsync(r => r.UserId == user.Id));
            var logged = await db.AuditEntries.Select(a => (a.OldValues ?? "") + a.NewValues + a.Reason).ToListAsync();
            Assert.DoesNotContain(logged, v => v.Contains("leaver") || v.Contains("secret-handle"));
            return true;
        });
    }

    [Fact]
    public async Task The_only_administrator_cannot_leave_or_be_demoted()
    {
        var client = _host.As("owner", SignedInHost.FirstAdminEmail);
        await client.GetAsync("/api/v1/me");
        var id = (await UserAsync("owner")).Id;

        Assert.Equal(HttpStatusCode.Conflict, (await client.DeleteAsync("/api/v1/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PutAsJsonAsync(
            $"/api/v1/users/{id}/platform-admin", new { isPlatformAdmin = false })).StatusCode);
        Assert.True((await UserAsync("owner")).IsPlatformAdmin);
    }

    /// <summary>Every route the application has, so that a new one cannot be forgotten.</summary>
    [Fact]
    public async Task No_route_accepts_an_anonymous_write_and_no_v1_read_is_open_by_accident()
    {
        var client = _host.Anonymous();
        var endpoints = _host.Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(e => !e.RoutePattern.RawText!.TrimStart('/').StartsWith("hubs/")) // no hub method changes anything
            .SelectMany(e => (e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [])
                .Select(method => (method, path: "/" + e.RoutePattern.RawText!.TrimStart('/'))))
            .ToList();
        var open = new[]
        {
            "/api/v1/device-types", "/api/v1/public/maintenance", "/api/v1/public/live", "/api/v1/public/monitor",
            // A public key and a signed list, which towers check; no names or serials of anyone still allowed.
            "/api/v1/phone-credentials/issuer", "/api/v1/phone-credentials/revocations"
        };

        var writes = endpoints.Where(e => e.method is not ("GET" or "HEAD" or "OPTIONS")).ToList();
        var guardedReads = endpoints.Where(e => e.method == "GET" && e.path.StartsWith("/api/v1") && !open.Contains(e.path))
            .ToList();
        Assert.True(writes.Count >= 15, $"Only {writes.Count} write routes were found.");

        foreach (var (method, path) in writes.Concat(guardedReads))
        {
            var url = System.Text.RegularExpressions.Regex.Replace(path, @"\{[^}]*:int\}", "1");
            url = System.Text.RegularExpressions.Regex.Replace(url, @"\{[^}]*\}", Guid.NewGuid().ToString());
            using var request = new HttpRequestMessage(new HttpMethod(method), url);
            if (method is "POST" or "PUT" or "PATCH") request.Content = JsonContent.Create(new { });

            using var response = await client.SendAsync(request);

            Assert.True(response.StatusCode == HttpStatusCode.Unauthorized,
                $"{method} {path} answered {(int)response.StatusCode} to an anonymous caller.");
        }

        var refused = await _host.DbAsync(db => db.AuditEntries.CountAsync(a => a.Outcome == AuditOutcome.Refused));
        Assert.Equal(writes.Count + guardedReads.Count, refused);
    }

    [Fact]
    public async Task Public_maintenance_history_has_no_private_details()
    {
        var tower = Database.NewDevice("MAINT0000001");
        var hidden = Database.NewDevice("MAINT0000002");
        hidden.PublicVisibility = false;
        await _host.SaveAsync(tower, hidden,
            Record(tower.Id, "gate code 1234", "Terry Technician"), Record(hidden.Id, "house key", "Terry Technician"));
        var client = _host.Anonymous();

        var body = await client.GetStringAsync("/api/v1/public/maintenance?count=200");

        Assert.Contains(tower.Id.ToString(), body);
        Assert.DoesNotContain(hidden.Id.ToString(), body);
        Assert.DoesNotContain("gate code", body);
        Assert.DoesNotContain("Terry", body);
        Assert.DoesNotContain("atitude", body);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/device-types")).StatusCode);

        static MaintenanceRecord Record(Guid device, string notes, string by) => new()
        {
            Id = Guid.NewGuid(), DeviceId = device, ServiceType = ServiceType.Repair, PerformedAt = DateTime.UtcNow,
            Notes = notes, PerformedBy = by, NewLatitude = 30, NewLongitude = -99
        };
    }

    [Theory]
    [InlineData("""{"capabilities":{"waterSensor":false,"lights":true,"speaker":true,"battery":true,"charger":true}}""")]
    [InlineData("""{"capabilities":{"waterSensor":true,"speaker":true,"battery":true,"charger":true}}""")]
    [InlineData("""{"capabilities":{"waterSensor":true,"lights":true,"speaker":false,"battery":true,"charger":true}}""")]
    [InlineData("""{"capabilities":{}}""")]
    public async Task A_safety_function_of_a_type_cannot_be_turned_off(string change)
    {
        var admin = _host.As("owner", SignedInHost.FirstAdminEmail);
        var id = await _host.DbAsync(db => db.ProductTypes.Where(t => t.Code == "RS-1B").Select(t => t.Id).SingleAsync());

        var response = await admin.PatchAsync($"/api/v1/device-types/{id}",
            new StringContent(change, System.Text.Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var type = await _host.DbAsync(db => db.ProductTypes.AsNoTracking().SingleAsync(t => t.Id == id));
        Assert.True(type is { HasWaterSensor: true, HasLights: true, HasSpeaker: true, ManuallyEditedAt: null });
    }

    [Fact]
    public async Task An_administrator_can_edit_the_rest_and_define_new_capabilities()
    {
        var admin = _host.As("owner", SignedInHost.FirstAdminEmail);
        var id = await _host.DbAsync(db => db.ProductTypes.Where(t => t.Code == "RS-1B").Select(t => t.Id).SingleAsync());

        var response = await admin.PatchAsJsonAsync($"/api/v1/device-types/{id}", new
        {
            name = "River Sentry 1B (edited)",
            capabilities = new { waterSensor = true, lights = true, speaker = true, battery = true, charger = true, wifi = true, cellular = false }
        });

        var type = await SignedInHost.JsonAsync(response);
        Assert.False(type.GetProperty("capabilities").GetProperty("cellular").GetBoolean());
        Assert.NotNull(await _host.DbAsync(db => db.ProductTypes.Where(t => t.Id == id).Select(t => t.ManuallyEditedAt).SingleAsync()));
    }

    [Fact]
    public async Task A_new_family_with_no_towers_is_not_listed_publicly()
    {
        var admin = _host.As("owner", SignedInHost.FirstAdminEmail);
        var created = await SignedInHost.JsonAsync(await admin.PostAsJsonAsync("/api/v1/families",
            new { name = "A house", address = "2 Quiet Lane" }));
        var id = created.GetProperty("id").GetGuid();
        var client = _host.Anonymous();

        Assert.DoesNotContain("Quiet Lane", await client.GetStringAsync("/api/families"));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/families/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PatchAsJsonAsync($"/api/v1/families/{id}",
            new { websiteUrl = "javascript:alert(1)" })).StatusCode);
    }

    [Fact]
    public async Task A_stale_tower_is_unknown_on_the_new_routes()
    {
        var admin = _host.As("owner", SignedInHost.FirstAdminEmail);
        var tower = Database.NewDevice("STALE0000001");
        tower.State = DeviceState.Armed;
        var alarming = Database.NewDevice("STALE0000002");
        alarming.State = DeviceState.AlarmWater;
        await _host.SaveAsync(tower, alarming);

        var stale = await SignedInHost.JsonAsync(await admin.GetAsync($"/api/v1/towers/{tower.Id}"));
        var alarm = await SignedInHost.JsonAsync(await admin.GetAsync($"/api/v1/towers/{alarming.Id}"));

        Assert.Equal("Unknown", stale.GetProperty("state").GetString());
        Assert.Equal("AlarmWater", alarm.GetProperty("state").GetString());
    }

    [Fact]
    public async Task Writes_and_v1_are_limited_but_the_store_app_list_is_not()
    {
        await using var host = new SignedInHost(b => b.UseSetting("RateLimits:AnonymousPerMinute", "3"));
        var client = host.Anonymous();

        var v1 = new List<HttpStatusCode>();
        for (var i = 0; i < 5; i++) v1.Add((await client.GetAsync("/api/v1/public/maintenance")).StatusCode);
        var store = new List<HttpStatusCode>();
        for (var i = 0; i < 10; i++) store.Add((await client.GetAsync("/api/devices")).StatusCode);

        Assert.Equal(3, v1.Count(s => s == HttpStatusCode.OK));
        Assert.Equal(2, v1.Count(s => s == HttpStatusCode.TooManyRequests));
        Assert.All(store, s => Assert.Equal(HttpStatusCode.OK, s));
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.PostAsync("/api/maintenance", null)).StatusCode);
    }
}
