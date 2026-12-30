using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using RiverSentry.Contracts.DTOs;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Contracts.Identity;
using RiverSentry.Contracts.Ingest;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;
using RiverSentry.TowerSimulator;

namespace RiverSentry.Api.IntegrationTests;

/// <summary>
/// Which towers the public sees, what is said about models without software, who is told about "unverified",
/// the administrators' notices and the second sign-in step.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class TowerListingTests : IAsyncLifetime
{
    private const int Silent = 1; // RS-1A
    private const int Reporting = 2; // RS-1B

    private readonly SignedInHost _host = new(b => b.UseSetting("Authentication:RequireMfaForTowerKeys", "true"));
    private readonly Family _family = new() { Id = Guid.NewGuid(), Name = "Listing family" };
    private readonly AppUser _admin = Database.NewUser(admin: true);
    private readonly AppUser _secondAdmin = Database.NewUser(admin: true);
    private readonly AppUser _technician = Database.NewUser();
    private readonly AppUser _owner = Database.NewUser();
    private readonly AppUser _viewer = Database.NewUser();
    private Device _site = null!;
    private Device _new = null!;

    public async Task InitializeAsync()
    {
        _technician.IsPlatformTechnician = true;
        _site = Database.NewDevice("02AB00000001", _family.Id, Silent);
        _new = Database.NewDevice("02AB00000002", _family.Id, Reporting);
        _new.GrandfatheredAt = null;
        await _host.SaveAsync(_family, _admin, _secondAdmin, _technician, _owner, _viewer, _site, _new,
            new MaintenanceRecord { Id = Guid.NewGuid(), DeviceId = _site.Id, PerformedAt = DateTime.UtcNow },
            new AccessGrant { Id = Guid.NewGuid(), UserId = _owner.Id, FamilyId = _family.Id, Role = AccessRole.Owner },
            new AccessGrant { Id = Guid.NewGuid(), UserId = _viewer.Id, FamilyId = _family.Id, Role = AccessRole.Viewer });
    }

    public async Task DisposeAsync() => await _host.DisposeAsync();

    private static string B64(byte[] bytes) => System.Buffers.Text.Base64Url.EncodeToString(bytes);

    private static TowerRegistrationRequest Request(string mac, SimulatorKey? key = null, string? confirm = null)
    {
        key ??= SimulatorKey.Create();
        var sealing = SimulatorKey.Create().PublicKey;
        var nonce = RandomNumberGenerator.GetBytes(16);
        var node = TowerNodeId.FromMac(mac)!.Value;
        var proof = key.SignRecord(SignedMessage.Registration, node, 0, TowerSigning.RegistrationBody(
            Convert.FromHexString(mac), key.PublicKey, sealing, 1, nonce));
        return new TowerRegistrationRequest
        {
            ClientRequestId = Guid.NewGuid(), Mac = mac, Node = node, Algorithm = 1, Protection = 1,
            PublicKey = B64(key.PublicKey), SealingKey = B64(sealing), PhoneNonce = B64(nonce),
            Proof = B64(proof.Signature), Confirm = confirm
        };
    }

    private HttpClient As(AppUser user, string? amr = "pwd,mfa")
    {
        var client = _host.As(user);
        if (amr is not null) client.DefaultRequestHeaders.Add("X-Test-Amr", amr);
        return client;
    }

    private Task<HttpResponseMessage> RegisterAsync(TowerRegistrationRequest request, string? amr = "pwd,mfa") =>
        As(_technician, amr).PostAsJsonAsync("api/v1/tower-registrations", request);

    private async Task<DeviceDto?> PublicAsync(Guid id) =>
        (await _host.Anonymous().GetFromJsonAsync<List<DeviceDto>>("api/devices"))!.SingleOrDefault(d => d.Id == id);

    private async Task<JsonElement> TowerAsync(Guid id) =>
        await SignedInHost.JsonAsync(await _host.As(_admin).GetAsync($"api/v1/towers/{id}"));

    [Fact]
    public async Task An_unregistered_tower_is_shown_to_those_with_access_and_not_to_the_public()
    {
        foreach (var user in new[] { _admin, _owner, _viewer })
        {
            var mine = await _host.As(user).GetFromJsonAsync<List<JsonElement>>("api/v1/towers");
            var tower = Assert.Single(mine!, t => t.GetProperty("id").GetGuid() == _new.Id);
            Assert.True(tower.GetProperty("awaitingRegistration").GetBoolean());
            (await _host.As(user).GetAsync($"api/v1/towers/{_new.Id}/live")).EnsureSuccessStatusCode();
        }

        Assert.Null(await PublicAsync(_new.Id));
    }

    [Fact]
    public async Task Alarm_history_of_an_unregistered_tower_is_given_to_those_with_access_only()
    {
        AlertEvent Alert(Device d) => new()
        {
            Id = Guid.NewGuid(), DeviceId = d.Id, AlarmType = AlarmType.HighWaterAlarm, TriggeredAt = DateTime.UtcNow
        };
        var (unbuilt, listed) = (Alert(_new), Alert(_site));
        await _host.SaveAsync(unbuilt, listed);
        const string route = "api/v1/towers/unregistered-alerts";
        async Task<List<Guid>> IdsAsync(HttpClient client, string path) =>
            (await client.GetFromJsonAsync<List<AlertEventDto>>(path))!.Select(a => a.Id)
            .Where(id => id == unbuilt.Id || id == listed.Id).ToList();

        // A private one too: it is marked and listed the same way.
        foreach (var isPublic in new[] { true, false })
        {
            await _host.DbAsync(db => db.Devices.Where(d => d.Id == _new.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.PublicVisibility, isPublic)));
            foreach (var user in new[] { _admin, _owner, _viewer })
                Assert.Equal([unbuilt.Id], await IdsAsync(_host.As(user), route));
            Assert.True((await TowerAsync(_new.Id)).GetProperty("awaitingRegistration").GetBoolean());
        }

        foreach (var path in new[] { "api/alerts", "api/alerts/active" })
        foreach (var client in new[] { _host.Anonymous(), _host.As(_owner) })
            Assert.Equal([listed.Id], await IdsAsync(client, path));
        Assert.Empty(await IdsAsync(_host.As(_technician), route));
        Assert.Equal(HttpStatusCode.Unauthorized, (await _host.Anonymous().GetAsync(route)).StatusCode);
    }

    [Fact]
    public async Task A_new_reporting_tower_is_public_only_once_registered()
    {
        Assert.Null(await PublicAsync(_new.Id));
        Assert.Equal(HttpStatusCode.NotFound, (await _host.Anonymous().GetAsync($"api/devices/{_new.Id}")).StatusCode);
        Assert.True((await TowerAsync(_new.Id)).GetProperty("awaitingRegistration").GetBoolean());

        await SignedInHost.JsonAsync(await RegisterAsync(Request(_new.MacAddress)));

        var listed = await PublicAsync(_new.Id);
        Assert.Equal(DeviceState.Unknown, listed!.State);
        Assert.False((await TowerAsync(_new.Id)).GetProperty("awaitingRegistration").GetBoolean());
    }

    [Fact]
    public async Task Replacing_an_RS1A_keeps_the_site_and_its_history_and_it_never_leaves_the_map()
    {
        // Until the new tower is registered the record is the RS-1A it was.
        Assert.Equal(DeviceState.Armed, (await PublicAsync(_site.Id))!.State);

        var request = Request("02AB000000AA");
        (request.ReplacesTowerId, request.TypeCode) = (_site.Id, "RS-1B");
        var unconfirmed = await RegisterAsync(request);
        Assert.Equal(HttpStatusCode.Conflict, unconfirmed.StatusCode);
        Assert.True((await unconfirmed.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("needsConfirmation").GetBoolean());

        request.Confirm = "RS_AB000000AA";
        var answer = await SignedInHost.JsonAsync(await RegisterAsync(request));
        Assert.Equal(_site.Id, answer.GetProperty("towerId").GetGuid());
        // Sending it again changes nothing.
        await SignedInHost.JsonAsync(await RegisterAsync(request));

        var listed = await PublicAsync(_site.Id);
        Assert.Equal(("RS-1B", DeviceState.Unknown, false), (listed!.ProductTypeCode, listed.State, listed.IsOnline));
        var stored = await _host.DbAsync(db => db.Devices.AsNoTracking().SingleAsync(d => d.Id == _site.Id));
        Assert.Equal("02AB000000AA", stored.MacAddress);
        Assert.NotNull(stored.GrandfatheredAt);
        Assert.Equal(1, await _host.DbAsync(db => db.MaintenanceRecords.CountAsync(m => m.DeviceId == _site.Id)));
    }

    [Fact]
    public async Task A_replaced_RS1A_entry_takes_the_new_name_only_once_the_replacement_is_confirmed()
    {
        var request = Request("02AB000000AC");
        (request.ReplacesTowerId, request.TypeCode, request.Name) = (_site.Id, "RS-1B", "  Low water crossing ");

        Assert.Equal(HttpStatusCode.Conflict, (await RegisterAsync(request)).StatusCode);
        Assert.Equal(_site.Name, (await PublicAsync(_site.Id))!.Name);

        request.Confirm = "RS_AB000000AC";
        var answer = await SignedInHost.JsonAsync(await RegisterAsync(request));

        Assert.Equal("Low water crossing", answer.GetProperty("towerName").GetString());
        var listed = await PublicAsync(_site.Id);
        Assert.Equal(("Low water crossing", "RS-1B"), (listed!.Name, listed.ProductTypeCode));
        Assert.True(await _host.DbAsync(db => db.AuditEntries
            .AnyAsync(a => a.EntityType == "Device" && a.ActorId == _technician.Id.ToString())));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public async Task A_blank_name_keeps_the_entrys_name(string? name)
    {
        var request = Request(_new.MacAddress);
        request.Name = name;

        await SignedInHost.JsonAsync(await RegisterAsync(request));

        Assert.Equal(_new.Name, (await PublicAsync(_new.Id))!.Name);
    }

    [Fact]
    public async Task Registering_a_tower_that_has_an_entry_updates_its_name_and_type()
    {
        var key = SimulatorKey.Create();
        var first = Request(_new.MacAddress, key);
        first.Name = "First name";
        await SignedInHost.JsonAsync(await RegisterAsync(first));
        Assert.Equal("First name", (await PublicAsync(_new.Id))!.Name);

        // The same key again.
        var again = Request(_new.MacAddress, key);
        (again.Name, again.TypeCode) = ("Second name", "RS-1A");
        Assert.Equal(HttpStatusCode.Conflict, (await RegisterAsync(again)).StatusCode);
        Assert.Equal("First name", (await PublicAsync(_new.Id))!.Name);
        again.TypeCode = null;
        await SignedInHost.JsonAsync(await RegisterAsync(again));
        Assert.Equal("Second name", (await PublicAsync(_new.Id))!.Name);

        // A new key: nothing changes until the replacement is confirmed.
        var replacement = Request(_new.MacAddress);
        replacement.Name = "Third name";
        Assert.Equal(HttpStatusCode.Conflict, (await RegisterAsync(replacement)).StatusCode);
        Assert.Equal("Second name", (await PublicAsync(_new.Id))!.Name);
        replacement.Confirm = "RS_AB00000002";
        await SignedInHost.JsonAsync(await RegisterAsync(replacement));

        Assert.Equal("Third name", (await PublicAsync(_new.Id))!.Name);
        Assert.Equal(1, await _host.DbAsync(db => db.Devices.CountAsync(d => d.MacAddress == _new.MacAddress)));
    }

    [Fact]
    public async Task Retyping_a_listed_tower_before_registration_does_not_take_it_off_the_map()
    {
        var response = await _host.As(_admin).PatchAsJsonAsync($"api/v1/towers/{_site.Id}", new { typeCode = "RS-1B" });
        response.EnsureSuccessStatusCode();

        Assert.Equal(DeviceState.Unknown, (await PublicAsync(_site.Id))!.State);
    }

    [Fact]
    public async Task A_model_without_software_has_no_key()
    {
        var request = Request("02AB000000BB");
        (request.Name, request.TypeCode, request.Latitude, request.Longitude) = ("x", "RS-1A", 30, -99);

        Assert.Equal(HttpStatusCode.Conflict, (await RegisterAsync(request)).StatusCode);
    }

    [Fact]
    public async Task Changing_a_key_needs_the_second_sign_in_step()
    {
        var key = SimulatorKey.Create();
        foreach (var amr in new[] { null, "pwd" })
            Assert.Equal(HttpStatusCode.Forbidden, (await RegisterAsync(Request(_new.MacAddress, key), amr)).StatusCode);
        Assert.Equal(0, await _host.DbAsync(db => db.TowerIdentityKeys.CountAsync()));
        await SignedInHost.JsonAsync(await RegisterAsync(Request(_new.MacAddress, key)));

        var path = $"api/v1/towers/{_new.Id}/identity-keys/{Convert.ToHexString(key.KeyId)}/revoke";
        var body = new RevokeIdentityKeyRequest { Reason = "Stolen", Confirm = "RS_AB00000002" };
        Assert.Equal(HttpStatusCode.Forbidden, (await As(_technician, "pwd").PostAsJsonAsync(path, body)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await As(_technician).PostAsJsonAsync(path, body)).StatusCode);
    }

    [Fact]
    public async Task Each_administrator_is_told_of_a_replaced_or_revoked_key_until_they_acknowledge_it()
    {
        var first = SimulatorKey.Create();
        await SignedInHost.JsonAsync(await RegisterAsync(Request(_new.MacAddress, first)));
        async Task<List<AdminNoticeDto>> NoticesAsync(AppUser user) =>
            (await _host.As(user).GetFromJsonAsync<List<AdminNoticeDto>>("api/v1/admin-notices"))!;
        Assert.Empty(await NoticesAsync(_admin));

        var second = SimulatorKey.Create();
        await SignedInHost.JsonAsync(await RegisterAsync(Request(_new.MacAddress, second, "RS_AB00000002")));
        await As(_technician).PostAsJsonAsync(
            $"api/v1/towers/{_new.Id}/identity-keys/{Convert.ToHexString(second.KeyId)}/revoke",
            new RevokeIdentityKeyRequest { Reason = "Stolen", Confirm = "RS_AB00000002" });

        var notices = await NoticesAsync(_admin);
        Assert.Equal(["keyRevoked", "keyReplaced"], notices.Select(n => n.Kind));
        foreach (var notice in notices)
            Assert.Equal(HttpStatusCode.NoContent, (await _host.As(_admin)
                .PostAsync($"api/v1/admin-notices/{notice.Id}/acknowledge", null)).StatusCode);

        Assert.Empty(await NoticesAsync(_admin));
        Assert.Equal(2, (await NoticesAsync(_secondAdmin)).Count);
        Assert.NotEqual(HttpStatusCode.OK, (await _host.As(_technician).GetAsync("api/v1/admin-notices")).StatusCode);
        Assert.True(await _host.DbAsync(db => db.AuditEntries.AnyAsync(a => a.EntityType == "AdminNotice")));
        Assert.True(await _host.DbAsync(db => db.AuditEntries
            .AnyAsync(a => a.EntityType == "AdminNoticeAcknowledgement")));
    }

    [Fact]
    public async Task Unverified_is_said_to_staff_and_owners_and_to_nobody_else()
    {
        // An unsigned water alarm from a listed tower with no key: the public still sees the alarm.
        var keyId = Guid.NewGuid();
        var (text, hash) = TowerKeyText.Create(keyId);
        await _host.SaveAsync(new TowerKey
        {
            Id = keyId, DeviceId = _new.Id, SecretHash = hash, CreatedAt = DateTime.UtcNow
        });
        await _host.DbAsync(db => db.Devices.Where(d => d.Id == _new.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.GrandfatheredAt, DateTime.UtcNow)));
        var tower = new SimTower(_new.MacAddress, text, true, 500) { State = TowerState.AlarmWater, WaterInputs = 1 };
        var on = tower.Record(TowerEventType.AlarmOn, TowerAlarmKind.Water, TowerCause.WaterSensor, TowerReality.Real);
        using var upload = new HttpRequestMessage(HttpMethod.Post, "api/v1/ingest")
        {
            Content = new ByteArrayContent(new IngestRequest(tower.Node, [new TowerSection
            {
                NodeId = tower.Node, LogId = tower.LogId, Newest = tower.Newest, FirstAvailable = 1,
                Events = [on.Encode()], Status = tower.Status()
            }]).Encode())
        };
        upload.Headers.Authorization = new("Tower", text);
        (await _host.Anonymous().SendAsync(upload)).EnsureSuccessStatusCode();

        async Task<JsonElement> LiveAsync(HttpClient client, string path) =>
            await SignedInHost.JsonAsync(await client.GetAsync(path));

        foreach (var (client, path) in new[]
                 {
                     (_host.Anonymous(), "api/v1/public/live"), (_host.As(_viewer), "api/v1/live")
                 })
        {
            var live = await LiveAsync(client, path);
            var incident = Assert.Single(live.GetProperty("incidents").EnumerateArray());
            Assert.DoesNotContain("\"verified\"", live.GetRawText());
            Assert.True(incident.GetProperty("active").GetBoolean());
        }

        Assert.DoesNotContain("\"verified\"",
            (await LiveAsync(_host.As(_viewer), $"api/v1/towers/{_new.Id}/live")).GetRawText());
        foreach (var user in new[] { _owner, _admin })
        {
            var live = await LiveAsync(_host.As(user), "api/v1/live");
            Assert.False(Assert.Single(live.GetProperty("incidents").EnumerateArray()).GetProperty("verified").GetBoolean());
        }
    }
}
