using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RiverSentry.Api.Licensing;
using RiverSentry.Contracts.Ingest;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;
using RiverSentry.TowerSimulator;

namespace RiverSentry.Api.IntegrationTests;

/// <summary>
/// Outside customers: what their key shows them, polling without gaps or repeats, and signed webhooks.
/// </summary>
public sealed partial class LicensedApiTests : IAsyncLifetime
{
    private const string Hook = "https://hooks.customer.test/river";

    private readonly FakeReceiver _receiver = new();
    private readonly FakeResolver _resolver = new();
    private readonly SignedInHost _host;
    private readonly Family _camp = new() { Id = Guid.NewGuid(), Name = "Camp family" };
    private readonly Family _county = new() { Id = Guid.NewGuid(), Name = "County family" };
    private readonly Family _other = new() { Id = Guid.NewGuid(), Name = "Someone else" };
    private readonly Area _area = new() { Id = Guid.NewGuid(), Name = "Kerr County" };
    private readonly AppUser _admin = Database.NewUser(admin: true);
    private readonly AppUser _owner = Database.NewUser();
    private readonly List<Device> _camps = [];
    private readonly List<SimTower> _towers = [];
    private Device _private = null!, _countyTower = null!, _otherTower = null!, _simulated = null!;
    private SimulatedChain _chain = null!;

    public LicensedApiTests() => _host = new SignedInHost(builder =>
    {
        builder.UseSetting(LicensingSetup.BackgroundSetting, "false");
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IHostResolver>(_resolver);
            services.AddHttpClient(WebhookDispatcher.ClientName).ConfigurePrimaryHttpMessageHandler(() => _receiver);
        });
    });

    public async Task InitializeAsync()
    {
        var rows = new List<object> { _camp, _county, _other, _area, _admin, _owner };
        rows.Add(new AreaFamily { Id = Guid.NewGuid(), AreaId = _area.Id, FamilyId = _county.Id });
        rows.Add(new AccessGrant { Id = Guid.NewGuid(), UserId = _owner.Id, FamilyId = _camp.Id, Role = AccessRole.Owner });
        for (var i = 0; i < 3; i++)
        {
            var device = Database.NewDevice($"02CC0000000{i}", _camp.Id);
            var keyId = Guid.NewGuid();
            var (text, hash) = TowerKeyText.Create(keyId);
            _camps.Add(device);
            _towers.Add(new SimTower(device.MacAddress, text, i == 0, 200u + (uint)i));
            rows.Add(device);
            rows.Add(new TowerKey { Id = keyId, DeviceId = device.Id, SecretHash = hash, CreatedAt = DateTime.UtcNow });
        }
        _private = Database.NewDevice("02CC00000009", _camp.Id);
        _private.PublicVisibility = false;
        _simulated = Database.NewDevice("02CC0000000A", _camp.Id);
        _simulated.IsSimulated = true;
        _countyTower = Database.NewDevice("02DD00000000", _county.Id);
        _otherTower = Database.NewDevice("02EE00000000", _other.Id);
        rows.AddRange([_private, _simulated, _countyTower, _otherTower]);
        await _host.SaveAsync([.. rows]);
        _chain = new SimulatedChain(_towers, _host.Anonymous());
    }

    public async Task DisposeAsync() => await _host.DisposeAsync();

    // Helpers

    private HttpClient Admin => _host.As(_admin);

    private async Task<(Guid Client, string Key)> ClientAsync(
        string[]? scopes = null, Guid[]? families = null, Guid[]? areas = null, int perMinute = 600)
    {
        var made = await SignedInHost.JsonAsync(await Admin.PostAsJsonAsync("api/v1/api-clients", new
        {
            name = "Customer " + Guid.NewGuid().ToString("N")[..6],
            scopes = scopes ?? ["status", "health", "alarms"],
            familyIds = families ?? (areas is null ? [_camp.Id] : []),
            areaIds = areas ?? [],
            requestsPerMinute = perMinute
        }));
        return (made.GetProperty("clientId").GetGuid(), made.GetProperty("key").GetString()!);
    }

    private HttpClient WithKey(string key)
    {
        var client = _host.Anonymous();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("ApiKey", key);
        return client;
    }

    private async Task<JsonElement> GetAsync(string key, string path) =>
        await SignedInHost.JsonAsync(await WithKey(key).GetAsync("api/licensed/v1/" + path));

    private static List<Guid> Ids(JsonElement list) =>
        list.EnumerateArray().Select(t => t.GetProperty("id").GetGuid()).Order().ToList();

    private async Task<List<JsonElement>> EventsAsync(string key, int limit = 100)
    {
        var all = new List<JsonElement>();
        var cursor = "";
        while (true)
        {
            var page = await GetAsync(key, $"events?limit={limit}&after={cursor}");
            all.AddRange(page.GetProperty("events").EnumerateArray());
            cursor = page.GetProperty("nextCursor").GetString()!;
            if (!page.GetProperty("hasMore").GetBoolean()) return all;
        }
    }

    private async Task<Guid> WebhookAsync(Guid client, string url = Hook)
    {
        var made = await SignedInHost.JsonAsync(
            await Admin.PostAsJsonAsync($"api/v1/api-clients/{client}/webhooks", new { url }));
        _receiver.Secret = made.GetProperty("signingSecret").GetString()!;
        return made.GetProperty("id").GetGuid();
    }

    private Task<int> RunWebhooksAsync() =>
        _host.Factory.Services.GetRequiredService<WebhookDispatcher>().RunOnceAsync(CancellationToken.None);

    /// <summary>As if the waiting time had passed.</summary>
    private Task DueNowAsync() => _host.DbAsync(db => db.WebhookDeliveries
        .ExecuteUpdateAsync(s => s.SetProperty(d => d.NextAttemptAt, DateTime.UtcNow.AddSeconds(-1))));

    private async Task AlarmAsync(int tower = 1)
    {
        _chain.Water(tower);
        Assert.True(await _chain.UploadAsync());
    }

    // What a key shows

    [Fact]
    public async Task A_disabled_tower_is_marked_and_never_called_armed()
    {
        var (_, key) = await ClientAsync(families: [_camp.Id]);
        await _host.DbAsync(async db =>
        {
            var device = await db.Devices.SingleAsync(d => d.Id == _camps[0].Id);
            device.RemoteDisable = 2;
            return await db.SaveChangesAsync();
        });

        var seen = (await GetAsync(key, "towers")).EnumerateArray()
            .ToDictionary(t => t.GetProperty("id").GetGuid());

        Assert.True(seen[_camps[0].Id].GetProperty("disabled").GetBoolean());
        Assert.Equal("disarmed", seen[_camps[0].Id].GetProperty("status").GetProperty("state").GetString());
        Assert.False(seen[_camps[1].Id].GetProperty("disabled").GetBoolean());
    }

    [Fact]
    public async Task A_client_sees_only_public_real_towers_of_what_it_was_granted()
    {
        var (_, key) = await ClientAsync(families: [_camp.Id]);

        var seen = Ids(await GetAsync(key, "towers"));

        Assert.Equal(_camps.Select(d => d.Id).Order().ToList(), seen);
        foreach (var hidden in new[] { _private, _simulated, _countyTower, _otherTower })
            Assert.Equal(HttpStatusCode.NotFound,
                (await WithKey(key).GetAsync($"api/licensed/v1/towers/{hidden.Id}")).StatusCode);
        var text = await (await WithKey(key).GetAsync("api/licensed/v1/towers")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("note", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("owner", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task An_area_grant_follows_the_area_and_never_reaches_past_it()
    {
        var (_, key) = await ClientAsync(areas: [_area.Id]);
        Assert.Equal([_countyTower.Id], Ids(await GetAsync(key, "towers")));

        await _host.DbAsync(db => db.Areas.Where(a => a.Id == _area.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.IsActive, false)));
        Assert.Empty(Ids(await GetAsync(key, "towers")));
    }

    [Fact]
    public async Task Only_a_hash_of_the_key_is_kept_and_a_bad_key_is_refused_and_recorded()
    {
        var (client, key) = await ClientAsync();
        var secret = key.Split('_')[2];

        var stored = await _host.DbAsync(db => db.ApiClientKeys.AsNoTracking().SingleAsync(k => k.ClientId == client));
        Assert.DoesNotContain(secret, stored.SecretHash);
        var audit = await _host.DbAsync(db => db.AuditEntries.AsNoTracking().ToListAsync());
        Assert.DoesNotContain(audit, a => (a.NewValues + a.OldValues + a.Source + a.Reason).Contains(secret)
            || (a.NewValues ?? "").Contains(stored.SecretHash));
        Assert.Contains(audit, a => a.EntityType == nameof(ApiClient) && a.Action == "Created"
            && a.ActorId == _admin.Id.ToString());

        foreach (var bad in new[] { "", "nonsense", key[..^2] + "zz", $"rsk_{Guid.NewGuid():N}_{secret}" })
            Assert.Equal(HttpStatusCode.Unauthorized,
                (await WithKey(bad).GetAsync("api/licensed/v1/towers")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await _host.Anonymous().GetAsync("api/licensed/v1/events")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Admin.GetAsync("api/licensed/v1/me")).StatusCode);
        Assert.True(await _host.DbAsync(db => db.AuditEntries.AnyAsync(a =>
            a.EntityType == nameof(ApiClientKey) && a.Outcome == AuditOutcome.Refused && a.Reason == "Wrong API key")));
    }

    [Theory]
    [InlineData("key")]
    [InlineData("client")]
    [InlineData("expiry")]
    public async Task A_revoked_or_expired_key_stops_at_once(string how)
    {
        var (client, key) = await ClientAsync();
        var me = await GetAsync(key, "me");
        Assert.Equal(client, me.GetProperty("clientId").GetGuid());

        if (how == "key")
        {
            var keyId = Guid.ParseExact(key.Split('_')[1], "N");
            Assert.True((await Admin.DeleteAsync($"api/v1/api-clients/{client}/keys/{keyId}")).IsSuccessStatusCode);
        }
        else if (how == "client")
        {
            Assert.True((await Admin.PostAsync($"api/v1/api-clients/{client}/revoke", null)).IsSuccessStatusCode);
        }
        else
        {
            await _host.DbAsync(db => db.ApiClients.Where(c => c.Id == client)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.ExpiresAt, DateTime.UtcNow.AddMinutes(-1))));
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await WithKey(key).GetAsync("api/licensed/v1/me")).StatusCode);
    }

    [Fact]
    public async Task Permissions_limit_what_is_read()
    {
        await AlarmAsync();
        var (_, status) = await ClientAsync(scopes: ["status"]);
        var (_, health) = await ClientAsync(scopes: ["health"]);

        var seen = (await GetAsync(status, "towers")).EnumerateArray().First();
        Assert.Equal("alarm", seen.GetProperty("status").GetProperty("state").GetString());
        Assert.Equal(JsonValueKind.Null, seen.GetProperty("health").ValueKind);
        Assert.Equal(JsonValueKind.Null, seen.GetProperty("activeAlarms").ValueKind);

        seen = (await GetAsync(health, "towers")).EnumerateArray().First();
        Assert.Equal(JsonValueKind.Null, seen.GetProperty("status").ValueKind);
        Assert.Equal(JsonValueKind.Null, seen.GetProperty("location").ValueKind);
        Assert.Equal(JsonValueKind.Object, seen.GetProperty("health").ValueKind);

        Assert.Equal(HttpStatusCode.Forbidden, (await WithKey(status).GetAsync("api/licensed/v1/events")).StatusCode);
    }

    [Fact]
    public async Task Missing_or_old_health_is_unknown_and_never_ok()
    {
        var (_, key) = await ClientAsync();
        var never = await GetAsync(key, $"towers/{_camps[0].Id}");
        Assert.Equal("unknown", never.GetProperty("status").GetProperty("state").GetString());
        Assert.Equal("unknown", never.GetProperty("health").GetProperty("overall").GetString());

        Assert.True(await _chain.UploadAsync());
        var fresh = await GetAsync(key, $"towers/{_camps[0].Id}");
        Assert.Equal("armed", fresh.GetProperty("status").GetProperty("state").GetString());
        Assert.Equal(12.8, fresh.GetProperty("health").GetProperty("batteryVolts").GetDouble());

        await _host.DbAsync(db => db.TowerReports
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.MeasuredAt, DateTime.UtcNow.AddHours(-2))));
        var old = await GetAsync(key, $"towers/{_camps[0].Id}");
        Assert.Equal("unknown", old.GetProperty("status").GetProperty("state").GetString());
        var health = old.GetProperty("health");
        Assert.Equal("unknown", health.GetProperty("overall").GetString());
        Assert.False(health.GetProperty("fresh").GetBoolean());
        Assert.Equal(JsonValueKind.Null, health.GetProperty("batteryVolts").ValueKind);
        Assert.Equal(JsonValueKind.Null, health.GetProperty("waterSensor1Wet").ValueKind);
        Assert.DoesNotContain(health.GetProperty("checks").EnumerateArray(),
            c => c.GetProperty("status").GetString() == "ok");
    }

    // Polling

    [Fact]
    public async Task Events_are_paged_without_gaps_or_repeats()
    {
        var (_, key) = await ClientAsync();
        for (var round = 0; round < 3; round++)
        {
            await AlarmAsync();
            _chain.Clear();
            Assert.True(await _chain.UploadAsync());
        }

        var all = await EventsAsync(key, 500);
        Assert.Equal(18, all.Count);
        Assert.Equal(9, all.Count(e => e.GetProperty("type").GetString() == "alarm.started"));
        foreach (var size in new[] { 1, 4, 18 })
            Assert.Equal(all.Select(e => e.GetProperty("id").GetGuid()),
                (await EventsAsync(key, size)).Select(e => e.GetProperty("id").GetGuid()));

        // Nothing new: the same cursor comes back, and the same uploads again add nothing.
        var end = (await GetAsync(key, "events")).GetProperty("nextCursor").GetString();
        foreach (var tower in _towers) tower.SavedUpTo = 0;
        Assert.True(await _chain.UploadAsync());
        var after = await GetAsync(key, $"events?after={end}");
        Assert.Empty(after.GetProperty("events").EnumerateArray());
        Assert.Equal(end, after.GetProperty("nextCursor").GetString());
        Assert.Equal(HttpStatusCode.BadRequest,
            (await WithKey(key).GetAsync("api/licensed/v1/events?after=x")).StatusCode);
    }

    [Fact]
    public async Task An_alarm_that_started_and_ended_before_it_arrived_is_one_ended_event()
    {
        var (_, key) = await ClientAsync();
        _chain.Water(1);
        _chain.Clear();
        Assert.True(await _chain.UploadAsync());

        var events = await EventsAsync(key);
        Assert.Equal(3, events.Count);
        Assert.All(events, e =>
        {
            Assert.Equal("alarm.ended", e.GetProperty("type").GetString());
            var alarm = e.GetProperty("alarm");
            Assert.Equal("real", alarm.GetProperty("reality").GetString());
            Assert.Equal(JsonValueKind.String, alarm.GetProperty("startedAt").ValueKind);
            Assert.Equal(JsonValueKind.String, alarm.GetProperty("endedAt").ValueKind);
        });
    }

    [Fact]
    public async Task A_save_still_in_progress_holds_the_cursor_back_instead_of_being_skipped()
    {
        var (_, key) = await ClientAsync();
        var connectionString = await _host.DbAsync(db => Task.FromResult(db.Database.GetConnectionString()!));
        var slow = Guid.NewGuid();

        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync();
        await using (var insert = new SqlCommand(
            """
            INSERT INTO LicensedEvents (Id, Type, IncidentId, DeviceId, FamilyId, WasPublic, AlarmKind, Reality, Cause,
                StartedAt, StartedByTowerClock, EndedByReport, RecordedAt)
            VALUES (@id, 1, NEWID(), @device, @family, 1, 1, 1, 1, SYSUTCDATETIME(), 0, 0, SYSUTCDATETIME())
            """, connection, transaction))
        {
            insert.Parameters.AddWithValue("@id", slow);
            insert.Parameters.AddWithValue("@device", _camps[0].Id);
            insert.Parameters.AddWithValue("@family", _camp.Id);
            await insert.ExecuteNonQueryAsync();
        }

        // A later one is committed first.
        var quick = new LicensedEvent
        {
            Id = Guid.NewGuid(), Type = LicensedEvent.Started, IncidentId = Guid.NewGuid(), DeviceId = _camps[1].Id,
            FamilyId = _camp.Id, WasPublic = true, StartedAt = DateTime.UtcNow, RecordedAt = DateTime.UtcNow
        };
        await _host.SaveAsync(quick);

        var during = await GetAsync(key, "events");
        Assert.Empty(during.GetProperty("events").EnumerateArray());

        await transaction.CommitAsync();
        var after = await GetAsync(key, $"events?after={during.GetProperty("nextCursor").GetString()}");
        Assert.Equal([slow, quick.Id],
            after.GetProperty("events").EnumerateArray().Select(e => e.GetProperty("id").GetGuid()));
    }

    [Fact]
    public async Task What_happened_while_a_tower_was_private_stays_private()
    {
        var (_, key) = await ClientAsync();
        await _host.DbAsync(db => db.Devices.Where(d => d.Id == _camps[1].Id)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.PublicVisibility, false)));
        await AlarmAsync();
        await _host.DbAsync(db => db.Devices.Where(d => d.Id == _camps[1].Id)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.PublicVisibility, true)));

        var events = await EventsAsync(key);
        Assert.Equal(2, events.Count);
        Assert.DoesNotContain(events, e => e.GetProperty("towerId").GetGuid() == _camps[1].Id);
    }

    [Fact]
    public async Task Each_client_has_its_own_rate_limit()
    {
        var (_, small) = await ClientAsync(perMinute: 3);
        var (_, other) = await ClientAsync();

        var codes = new List<HttpStatusCode>();
        for (var i = 0; i < 5; i++) codes.Add((await WithKey(small).GetAsync("api/licensed/v1/me")).StatusCode);

        Assert.Equal(3, codes.Count(c => c == HttpStatusCode.OK));
        Assert.Equal(2, codes.Count(c => c == HttpStatusCode.TooManyRequests));
        Assert.True((await WithKey(other).GetAsync("api/licensed/v1/me")).IsSuccessStatusCode);
    }

    // Administration

    [Fact]
    public async Task Only_River_Sentry_administrators_manage_clients()
    {
        var (client, _) = await ClientAsync();
        var owner = _host.As(_owner);

        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync("api/v1/api-clients")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsJsonAsync("api/v1/api-clients",
            new { name = "Mine", scopes = new[] { "alarms" }, familyIds = new[] { _camp.Id } })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await owner.PostAsync($"api/v1/api-clients/{client}/revoke", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await owner.PostAsJsonAsync($"api/v1/api-clients/{client}/webhooks", new { url = Hook })).StatusCode);
        Assert.True(await _host.DbAsync(db => db.AuditEntries.AnyAsync(a =>
            a.Outcome == AuditOutcome.Refused && a.ActorId == _owner.Id.ToString())));

        // A grant must name something that exists, and there must be one.
        foreach (var body in new object[]
                 {
                     new { name = "x", scopes = new[] { "alarms" } },
                     new { name = "x", scopes = Array.Empty<string>(), familyIds = new[] { _camp.Id } },
                     new { name = "x", scopes = new[] { "admin" }, familyIds = new[] { _camp.Id } },
                     new { name = "x", scopes = new[] { "alarms" }, familyIds = new[] { Guid.NewGuid() } },
                     new { name = "x", scopes = new[] { "alarms" }, familyIds = new[] { _camp.Id }, expiresInDays = 5000 }
                 })
            Assert.Equal(HttpStatusCode.BadRequest, (await Admin.PostAsJsonAsync("api/v1/api-clients", body)).StatusCode);
    }

    [Theory]
    [InlineData("http://hooks.customer.test/x")]
    [InlineData("https://user:pass@hooks.customer.test/x")]
    [InlineData("https://hooks.customer.test/x?token=abc")]
    [InlineData("https://hooks.customer.test:8080/x")]
    [InlineData("https://127.0.0.1/x")]
    [InlineData("https://169.254.169.254/metadata/instance")]
    [InlineData("https://[::1]/x")]
    [InlineData("https://[::ffff:10.0.0.1]/x")]
    [InlineData("https://inside.customer.test/x")]
    [InlineData("https://mixed.customer.test/x")]
    public async Task A_webhook_address_that_is_not_safe_is_refused(string url)
    {
        _resolver.Names["inside.customer.test"] = ["10.1.2.3"];
        _resolver.Names["mixed.customer.test"] = ["93.184.215.14", "192.168.0.5"];
        var (client, _) = await ClientAsync();

        var response = await Admin.PostAsJsonAsync($"api/v1/api-clients/{client}/webhooks", new { url });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, await _host.DbAsync(db => db.Webhooks.CountAsync()));
    }

    [Theory]
    [InlineData("93.184.215.14", true)]
    [InlineData("2606:4700::1111", true)]
    [InlineData("0.0.0.0", false)]
    [InlineData("10.0.0.1", false)]
    [InlineData("100.64.0.1", false)]
    [InlineData("127.0.0.1", false)]
    [InlineData("168.63.129.16", false)]
    [InlineData("169.254.169.254", false)]
    [InlineData("172.31.255.255", false)]
    [InlineData("192.168.1.1", false)]
    [InlineData("224.0.0.1", false)]
    [InlineData("255.255.255.255", false)]
    [InlineData("::", false)]
    [InlineData("::1", false)]
    [InlineData("::ffff:127.0.0.1", false)]
    [InlineData("64:ff9b::a00:1", false)]
    [InlineData("2002:a00:1::", false)]
    [InlineData("fc00::1", false)]
    [InlineData("fd00:ec2::254", false)]
    [InlineData("fe80::1", false)]
    [InlineData("ff02::1", false)]
    public void Only_public_addresses_may_receive(string address, bool allowed) =>
        Assert.Equal(allowed, WebhookAddress.IsPublic(IPAddress.Parse(address)));

    [Fact]
    public async Task A_name_that_is_pointed_inwards_later_gets_nothing_and_redirects_are_not_followed()
    {
        using var handler = WebhookTransport.CreateHandler(_resolver);
        Assert.False(handler.AllowAutoRedirect);
        Assert.False(handler.UseProxy);
        using var http = new HttpClient(handler, disposeHandler: false);
        foreach (var address in new[] { "127.0.0.1", "169.254.169.254", "10.0.0.1" })
        {
            _resolver.Names["rebound.customer.test"] = [address];
            var refused = await Assert.ThrowsAsync<HttpRequestException>(
                () => http.PostAsync("https://rebound.customer.test/x", new StringContent("{}")));
            Assert.Contains(WebhookAddress.NotAllowed, refused.Message + refused.InnerException?.Message);
        }
    }

    // Deliveries

    [Fact]
    public async Task A_webhook_is_sent_what_the_client_may_see_signed()
    {
        var (client, _) = await ClientAsync();
        var dispatcher = _host.Factory.Services.GetRequiredService<WebhookDispatcher>();
        await RunWebhooksAsync();
        Assert.Equal(WebhookDispatcher.Idle, dispatcher.NextWait); // nothing to poll the database for
        await AlarmAsync(); // before the webhook: not sent
        _chain.Clear();
        var hook = await WebhookAsync(client);
        Assert.True(await _chain.UploadAsync());

        Assert.Equal(3, await RunWebhooksAsync());
        Assert.Equal(WebhookDispatcher.Busy, dispatcher.NextWait);
        Assert.Equal(0, await RunWebhooksAsync());

        Assert.Equal(3, _receiver.Received.Count);
        foreach (var received in _receiver.Received)
        {
            var parts = received.Signature.Split(',').Select(p => p.Split('=')[1]).ToArray();
            var expected = HMACSHA256.HashData(Encoding.UTF8.GetBytes(_receiver.Secret),
                Encoding.UTF8.GetBytes($"{parts[0]}.{received.Body}"));
            Assert.Equal(Convert.ToHexString(expected).ToLowerInvariant(), parts[1]);
            var body = JsonDocument.Parse(received.Body).RootElement;
            Assert.Equal("alarm.ended", body.GetProperty("type").GetString());
            Assert.Equal(received.EventId, body.GetProperty("id").GetString());
        }
        var log = await SignedInHost.JsonAsync(
            await Admin.GetAsync($"api/v1/api-clients/{client}/webhooks/{hook}/deliveries"));
        Assert.All(log.EnumerateArray(), d => Assert.Equal("Delivered", d.GetProperty("status").GetString()));

        var stored = await _host.DbAsync(db => db.Webhooks.AsNoTracking().SingleAsync());
        Assert.DoesNotContain(_receiver.Secret, stored.SecretProtected);
    }

    [Fact]
    public async Task A_failed_delivery_is_retried_with_longer_waits_and_the_webhook_is_turned_off_after_many()
    {
        var (client, _) = await ClientAsync();
        var hook = await WebhookAsync(client);
        _receiver.Answer = HttpStatusCode.Found; // a redirect is a failure, and is not followed
        await AlarmAsync();

        Assert.Equal(3, await RunWebhooksAsync());
        Assert.Equal(3, _receiver.Received.Count);
        Assert.Equal(0, await RunWebhooksAsync()); // not due yet
        var delivery = await _host.DbAsync(db => db.WebhookDeliveries.AsNoTracking().FirstAsync());
        Assert.Equal((DeliveryStatus.Pending, 1, 302, "Redirects are not followed"),
            (delivery.Status, delivery.Attempts, delivery.LastStatusCode, delivery.LastError));
        Assert.Equal(WebhookDispatcher.Backoff[0], delivery.NextAttemptAt - delivery.LastAttemptAt!.Value);

        _receiver.Answer = HttpStatusCode.InternalServerError;
        for (var i = 0; i < 4; i++)
        {
            await DueNowAsync();
            await RunWebhooksAsync();
        }
        var off = await _host.DbAsync(db => db.Webhooks.AsNoTracking().SingleAsync());
        Assert.False(off.Enabled);
        Assert.Equal(WebhookDispatcher.DisableAfter, off.ConsecutiveFailures);
        Assert.True(await _host.DbAsync(db => db.AuditEntries.AnyAsync(a =>
            a.EntityType == nameof(Webhook) && a.NewValues!.Contains("DisabledReason") && a.ActorType == ActorType.System)));
        await DueNowAsync();
        Assert.Equal(0, await RunWebhooksAsync());

        _receiver.Answer = HttpStatusCode.OK;
        Assert.True((await Admin.PostAsync($"api/v1/api-clients/{client}/webhooks/{hook}/enable", null))
            .IsSuccessStatusCode);
        Assert.Equal(3, await RunWebhooksAsync());
        Assert.All(await _host.DbAsync(db => db.WebhookDeliveries.AsNoTracking().ToListAsync()),
            d => Assert.Equal((DeliveryStatus.Delivered, 6), (d.Status, d.Attempts)));
    }

    [Fact]
    public async Task A_delivery_is_given_up_after_the_last_wait_and_old_alarms_are_not_sent_late()
    {
        var (client, _) = await ClientAsync();
        await WebhookAsync(client);
        _receiver.Answer = HttpStatusCode.ServiceUnavailable;
        await AlarmAsync();
        await RunWebhooksAsync();
        await _host.DbAsync(db => db.WebhookDeliveries.ExecuteUpdateAsync(s => s
            .SetProperty(d => d.Attempts, WebhookDispatcher.Backoff.Length)));
        await DueNowAsync();
        await RunWebhooksAsync();
        Assert.All(await _host.DbAsync(db => db.WebhookDeliveries.AsNoTracking().ToListAsync()),
            d => Assert.Equal(DeliveryStatus.Failed, d.Status));

        _receiver.Received.Clear();
        _chain.Clear();
        Assert.True(await _chain.UploadAsync());
        await _host.DbAsync(db => db.LicensedEvents.Where(e => e.Type == LicensedEvent.Ended)
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.RecordedAt, DateTime.UtcNow.AddDays(-2))));
        await RunWebhooksAsync();
        Assert.Empty(_receiver.Received);
        Assert.Equal(3, await _host.DbAsync(db =>
            db.WebhookDeliveries.CountAsync(d => d.Status == DeliveryStatus.Expired)));
    }

    [Fact]
    public async Task Nothing_waiting_is_sent_once_the_grant_or_client_is_gone()
    {
        var (client, _) = await ClientAsync();
        await WebhookAsync(client);
        _receiver.Answer = HttpStatusCode.ServiceUnavailable;
        await AlarmAsync();
        await RunWebhooksAsync();
        _receiver.Received.Clear();

        await _host.DbAsync(db => db.Families.Where(f => f.Id == _camp.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(f => f.IsActive, false)));
        _receiver.Answer = HttpStatusCode.OK;
        await DueNowAsync();
        Assert.Equal(0, await RunWebhooksAsync());

        Assert.Empty(_receiver.Received);
        Assert.All(await _host.DbAsync(db => db.WebhookDeliveries.AsNoTracking().ToListAsync()),
            d => Assert.Equal(DeliveryStatus.Cancelled, d.Status));
    }

    private sealed class FakeResolver : IHostResolver
    {
        public Dictionary<string, string[]> Names { get; } = new() { ["hooks.customer.test"] = ["93.184.215.14"] };

        public Task<IPAddress[]> ResolveAsync(string host, CancellationToken ct) => Task.FromResult(
            (Names.GetValueOrDefault(host) ?? ["93.184.215.14"]).Select(IPAddress.Parse).ToArray());
    }

    private sealed record Received(string Body, string Signature, string EventId);

    private sealed class FakeReceiver : HttpMessageHandler
    {
        private readonly object _lock = new();
        public List<Received> Received { get; } = [];
        public string Secret { get; set; } = "";
        public HttpStatusCode Answer { get; set; } = HttpStatusCode.OK;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = await request.Content!.ReadAsStringAsync(ct);
            lock (_lock)
                Received.Add(new Received(body, request.Headers.GetValues(WebhookTransport.SignatureHeader).Single(),
                    request.Headers.GetValues("RiverSentry-Event-Id").Single()));
            var response = new HttpResponseMessage(Answer);
            if (Answer == HttpStatusCode.Found) response.Headers.Location = new Uri("https://169.254.169.254/");
            return response;
        }

        // The factory disposes its handlers; this one outlives them.
        protected override void Dispose(bool disposing)
        {
        }
    }
}
