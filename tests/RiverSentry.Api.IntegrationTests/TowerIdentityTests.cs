using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Contracts.Identity;
using RiverSentry.Contracts.Ingest;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;
using RiverSentry.TowerSimulator;

namespace RiverSentry.Api.IntegrationTests;

/// <summary>
/// Tower identity keys: who may register and revoke them, what signatures are worth, and above all that nothing
/// unverified can take a verified alarm away.
/// </summary>
public sealed class TowerIdentityTests : IAsyncLifetime
{
    private readonly SignedInHost _host = new();
    private readonly Family _family = new() { Id = Guid.NewGuid(), Name = "Signed family" };
    private readonly AppUser _admin = Database.NewUser(admin: true);
    private readonly AppUser _technician = Database.NewUser();
    private readonly AppUser _owner = Database.NewUser();
    private readonly AppUser _nobody = Database.NewUser();
    private Device _device = null!;
    private Device _second = null!;
    private SimTower _tower = null!;
    private SimulatedChain _chain = null!;
    private readonly SimulatorKey _key = SimulatorKey.Create();

    public async Task InitializeAsync()
    {
        _technician.IsPlatformTechnician = true;
        _device = Database.NewDevice("02CC00000001", _family.Id);
        _second = Database.NewDevice("02CC00000002", _family.Id);
        var keyId = Guid.NewGuid();
        var (text, hash) = TowerKeyText.Create(keyId);
        await _host.SaveAsync(_family, _admin, _technician, _owner, _nobody, _device, _second,
            new TowerKey { Id = keyId, DeviceId = _device.Id, SecretHash = hash, CreatedAt = DateTime.UtcNow },
            new AccessGrant { Id = Guid.NewGuid(), UserId = _owner.Id, FamilyId = _family.Id, Role = AccessRole.Owner });
        _tower = new SimTower(_device.MacAddress, text, true, 500);
        _chain = new SimulatedChain([_tower], _host.Anonymous());
    }

    public async Task DisposeAsync() => await _host.DisposeAsync();

    // Helpers

    private static string B64(byte[] bytes) => System.Buffers.Text.Base64Url.EncodeToString(bytes);

    private static TowerRegistrationRequest Request(
        string mac, SimulatorKey key, string? confirm = null, Guid? clientId = null)
    {
        var sealing = SimulatorKey.Create().PublicKey;
        var nonce = RandomNumberGenerator.GetBytes(16);
        var node = TowerNodeId.FromMac(mac)!.Value;
        var proof = key.SignRecord(SignedMessage.Registration, node, 0, TowerSigning.RegistrationBody(
            Convert.FromHexString(mac), key.PublicKey, sealing, 1, nonce));
        return new TowerRegistrationRequest
        {
            ClientRequestId = clientId ?? Guid.NewGuid(), Mac = mac, Node = node, Algorithm = 1, Protection = 1,
            PublicKey = B64(key.PublicKey), SealingKey = B64(sealing), PhoneNonce = B64(nonce),
            Proof = B64(proof.Signature), Confirm = confirm
        };
    }

    private Task<HttpResponseMessage> RegisterAsync(AppUser? user, TowerRegistrationRequest request) =>
        (user is null ? _host.Anonymous() : _host.As(user)).PostAsJsonAsync("api/v1/tower-registrations", request);

    private async Task<JsonElement> RegisteredAsync(SimulatorKey? key = null, string? confirm = null)
    {
        var answer = await SignedInHost.JsonAsync(
            await RegisterAsync(_technician, Request(_device.MacAddress, key ?? _key, confirm)));
        Assert.Equal("active", answer.GetProperty("status").GetString());
        return answer;
    }

    private Task<HttpResponseMessage> RevokeAsync(AppUser user, SimulatorKey key, string confirm,
        DateTime? since = null) => _host.As(user).PostAsJsonAsync(
        $"api/v1/towers/{_device.Id}/identity-keys/{Convert.ToHexString(key.KeyId)}/revoke",
        new RevokeIdentityKeyRequest { Reason = "Board stolen", Confirm = confirm, CompromisedSince = since });

    private const string Permanent = "RS_CC00000001";

    /// <summary>One upload of the tower's own records, signed with <paramref name="key"/> or not at all.</summary>
    private async Task<TowerReceipt> SendAsync(
        SimulatorKey? key, IEnumerable<TowerEventRecord> events, TowerStatusBlock? status = null, DateTime? signedAt = null)
    {
        _tower.Identity = key;
        var records = events.Select(e => e.Encode()).ToList();
        var section = new TowerSection
        {
            NodeId = _tower.Node, LogId = _tower.LogId, Newest = _tower.Newest, FirstAvailable = 1, Events = records,
            EventSignatures = records.Select(_tower.SignEvent).ToList(), Status = status,
            StatusSignature = status is null ? null : _tower.SignStatus(status, at: signedAt)
        };
        using var request = new HttpRequestMessage(HttpMethod.Post, "api/v1/ingest")
        {
            Content = new ByteArrayContent(new IngestRequest(_tower.Node, [section]).Encode())
        };
        request.Headers.Authorization = new("Tower", _tower.Key);
        using var response = await _host.Anonymous().SendAsync(request);
        response.EnsureSuccessStatusCode();
        return IngestResponse.Decode(await response.Content.ReadAsByteArrayAsync()).Receipts.Single();
    }

    private TowerEventRecord WaterOn()
    {
        _tower.State = TowerState.AlarmWater;
        _tower.WaterInputs = 1;
        return _tower.Record(TowerEventType.AlarmOn, TowerAlarmKind.Water, TowerCause.WaterSensor, TowerReality.Real);
    }

    private TowerEventRecord WaterOff(TowerEventRecord on)
    {
        _tower.State = TowerState.Armed;
        _tower.WaterInputs = 0;
        return _tower.Record(TowerEventType.AlarmOff, TowerAlarmKind.Water, TowerCause.Phone, TowerReality.Real,
            (on.IncidentTower, on.IncidentSequence));
    }

    private Task<IncidentTower> PartAsync() =>
        _host.DbAsync(db => db.IncidentTowers.AsNoTracking().SingleAsync(p => p.DeviceId == _device.Id));

    private Task<DeviceState> StateAsync() =>
        _host.DbAsync(db => db.Devices.Where(d => d.Id == _device.Id).Select(d => d.State).SingleAsync());

    private Task<List<TowerEvent>> EventsAsync() =>
        _host.DbAsync(db => db.TowerEvents.AsNoTracking().OrderBy(e => e.Sequence).ToListAsync());

    private async Task<JsonElement> IncidentAsync() => (await SignedInHost.JsonAsync(
        await _host.As(_owner).GetAsync("api/v1/live"))).GetProperty("incidents").EnumerateArray().Single();

    // Who may

    [Fact]
    public async Task Only_River_Sentry_staff_register_read_and_revoke_keys()
    {
        foreach (var (user, expected) in new (AppUser?, HttpStatusCode)[]
                 {
                     (null, HttpStatusCode.Unauthorized), (_nobody, HttpStatusCode.Forbidden),
                     (_owner, HttpStatusCode.Forbidden)
                 })
        {
            var client = user is null ? _host.Anonymous() : _host.As(user);
            Assert.Equal(expected, (await RegisterAsync(user, Request(_device.MacAddress, _key))).StatusCode);
            Assert.Equal(expected, (await client.GetAsync("api/v1/tower-identities")).StatusCode);
            Assert.Equal(expected, (await client.GetAsync("api/v1/tower-registrations?mine=true")).StatusCode);
            Assert.Equal(expected, (await client.GetAsync($"api/v1/towers/{_device.Id}/identity-keys")).StatusCode);
            Assert.Equal(expected, (await client.PostAsJsonAsync(
                $"api/v1/towers/{_device.Id}/identity-keys/{Convert.ToHexString(_key.KeyId)}/revoke",
                new RevokeIdentityKeyRequest { Reason = "Because", Confirm = Permanent })).StatusCode);
        }
        Assert.Equal(0, await _host.DbAsync(db => db.TowerIdentityKeys.CountAsync()));

        // Each of the two staff roles does both alone.
        await SignedInHost.JsonAsync(await RegisterAsync(_admin, Request(_device.MacAddress, _key)));
        Assert.Equal(HttpStatusCode.NoContent, (await RevokeAsync(_technician, _key, Permanent)).StatusCode);
        var next = SimulatorKey.Create();
        await RegisteredAsync(next);
        Assert.Equal(HttpStatusCode.NoContent, (await RevokeAsync(_admin, next, Permanent)).StatusCode);
    }

    [Fact]
    public async Task Only_an_administrator_makes_a_technician_and_the_role_can_be_taken_away()
    {
        var route = $"api/v1/users/{_nobody.Id}/platform-technician";
        var make = new SetPlatformTechnicianRequest { IsPlatformTechnician = true };
        Assert.Equal(HttpStatusCode.Forbidden, (await _host.As(_technician).PutAsJsonAsync(route, make)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await _host.As(_admin).PutAsJsonAsync(route, make)).StatusCode);
        Assert.True((await SignedInHost.JsonAsync(await _host.As(_nobody).GetAsync("api/v1/me")))
            .GetProperty("isPlatformTechnician").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, (await _host.As(_nobody).GetAsync("api/v1/tower-identities")).StatusCode);
        // The role gives nothing else.
        Assert.Equal(HttpStatusCode.Forbidden, (await _host.As(_nobody).GetAsync("api/v1/users")).StatusCode);

        make.IsPlatformTechnician = false;
        await _host.As(_admin).PutAsJsonAsync(route, make);
        Assert.Equal(HttpStatusCode.Forbidden, (await _host.As(_nobody).GetAsync("api/v1/tower-identities")).StatusCode);
    }

    // Registration

    [Fact]
    public async Task Sending_a_registration_again_changes_nothing()
    {
        var request = Request(_device.MacAddress, _key);
        var first = await SignedInHost.JsonAsync(await RegisterAsync(_technician, request));
        var again = await SignedInHost.JsonAsync(await RegisterAsync(_technician, request));
        var recaptured = await SignedInHost.JsonAsync(
            await RegisterAsync(_technician, Request(_device.MacAddress, _key)));

        Assert.All([first, again, recaptured], a => Assert.Equal("active", a.GetProperty("status").GetString()));
        Assert.Equal(1, await _host.DbAsync(db => db.TowerIdentityKeys.CountAsync()));
    }

    [Fact]
    public async Task A_bad_proof_wrong_number_or_used_or_revoked_key_is_refused_with_a_reason()
    {
        async Task Refused(TowerRegistrationRequest request)
        {
            var response = await RegisterAsync(_technician, request);
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.False(string.IsNullOrEmpty(body.GetProperty("error").GetString()));
        }

        var forged = Request(_device.MacAddress, _key);
        forged.Proof = Request(_device.MacAddress, SimulatorKey.Create()).Proof;
        await Refused(forged);
        var moved = Request(_device.MacAddress, _key);
        moved.Node++;
        await Refused(moved);
        Assert.Equal(0, await _host.DbAsync(db => db.TowerIdentityKeys.CountAsync()));

        await RegisteredAsync();
        await Refused(Request(_second.MacAddress, _key));
        await RevokeAsync(_technician, _key, Permanent);
        await Refused(Request(_device.MacAddress, _key));
        Assert.True(await _host.DbAsync(db => db.AuditEntries.AnyAsync(a => a.EntityType == "TowerIdentityKey")));
    }

    [Fact]
    public async Task Replacing_a_key_needs_the_tower_named_and_is_shown_to_administrators()
    {
        await RegisteredAsync();
        var next = SimulatorKey.Create();

        var refused = await RegisterAsync(_technician, Request(_device.MacAddress, next, "RS_WRONG"));
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.True((await refused.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("needsConfirmation").GetBoolean());

        var replaced = await RegisteredAsync(next, Permanent);
        Assert.True(replaced.GetProperty("replaced").GetBoolean());

        var keys = (await SignedInHost.JsonAsync(
                await _host.As(_admin).GetAsync($"api/v1/towers/{_device.Id}/identity-keys")))
            .GetProperty("keys").EnumerateArray().Select(k => k.GetProperty("status").GetString()).ToList();
        Assert.Equal(["active", "superseded"], keys);
        var changes = (await SignedInHost.JsonAsync(await _host.As(_admin).GetAsync("api/v1/tower-identities")))
            .GetProperty("changes").EnumerateArray().ToList();
        Assert.Contains(changes, c => c.GetProperty("what").GetString() == "replaced"
            && c.GetProperty("by").GetString() != null);
    }

    [Fact]
    public async Task A_tower_the_platform_does_not_know_is_created_by_its_registration()
    {
        var bare = Request("02CC000000FF", _key);
        Assert.Equal(HttpStatusCode.Conflict, (await RegisterAsync(_technician, bare)).StatusCode);

        var full = Request("02CC000000FF", _key);
        (full.Name, full.TypeCode, full.Latitude, full.Longitude) = ("New bridge", "RG-1A", 30.1, -99.1);
        var answer = await SignedInHost.JsonAsync(await RegisterAsync(_technician, full));

        Assert.Equal("RS_CC000000FF", answer.GetProperty("permanentId").GetString());
        Assert.True(await _host.DbAsync(db => db.Devices.AnyAsync(d => d.MacAddress == "02CC000000FF")));
    }

    // Signatures

    [Fact]
    public async Task A_signed_alarm_from_a_registered_tower_is_verified()
    {
        await RegisteredAsync();
        var on = WaterOn();

        var receipt = await SendAsync(_key, [on], _tower.Status());

        Assert.Equal((ReceiptCode.Ok, 1u), (receipt.Code, receipt.SavedUpTo));
        var incident = await IncidentAsync();
        Assert.True(incident.GetProperty("verified").GetBoolean());
        Assert.True(incident.GetProperty("towers")[0].GetProperty("verified").GetBoolean());
        Assert.True((await PartAsync()).Verified);
    }

    [Fact]
    public async Task Nothing_unverified_ends_a_verified_alarm_or_moves_the_receipt_past_it()
    {
        await RegisteredAsync();
        var on = WaterOn();
        await SendAsync(_key, [on], _tower.Status());

        // Someone with the upload key but not the tower's: an "off" and a calm status, unsigned and forged.
        var off = WaterOff(on);
        var unsigned = await SendAsync(null, [off], _tower.Status());
        var forged = await SendAsync(SimulatorKey.Create(), [off], _tower.Status());

        Assert.Equal((ReceiptCode.NotVerified, 1u), (unsigned.Code, unsigned.SavedUpTo));
        Assert.Equal((ReceiptCode.NotVerified, 1u), (forged.Code, forged.SavedUpTo));
        var part = await PartAsync();
        Assert.True(part.IsActive);
        Assert.True(part.Verified);
        Assert.Equal(DeviceState.AlarmWater, await StateAsync());
        Assert.Equal(2, (await EventsAsync()).Count);
        var live = await SignedInHost.JsonAsync(await _host.As(_owner).GetAsync($"api/v1/towers/{_device.Id}/live"));
        Assert.Equal("Water alarm", live.GetProperty("health").GetProperty("state").GetString());
        Assert.Equal("Armed", live.GetProperty("health").GetProperty("unverified").GetProperty("state").GetString());

        // The tower's own signature ends it, and the stored unsigned copy is upgraded.
        var signed = await SendAsync(_key, [off], _tower.Status());
        Assert.Equal((ReceiptCode.Ok, 2u), (signed.Code, signed.SavedUpTo));
        Assert.False((await PartAsync()).IsActive);
        Assert.Equal(DeviceState.Armed, await StateAsync());
        Assert.All(await EventsAsync(), e => Assert.Equal((byte)Verification.Verified, e.Verification));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_copy_of_a_status_under_another_signature_does_not_shut_out_the_towers_own(bool unsignedFirst)
    {
        await RegisteredAsync();
        var on = WaterOn();
        await SendAsync(_key, [on], _tower.Status());
        var off = WaterOff(on);

        // The very bytes the tower signs, sent first by someone without its key.
        var (calm, at) = (_tower.Status(), DateTime.UtcNow);
        if (unsignedFirst) await SendAsync(null, [], calm);
        await SendAsync(SimulatorKey.Create(), [], calm, at);
        await SendAsync(_key, [off], calm, at);

        Assert.False((await PartAsync()).IsActive);
        Assert.Equal(DeviceState.Armed, await StateAsync());
        var live = await SignedInHost.JsonAsync(await _host.As(_owner).GetAsync($"api/v1/towers/{_device.Id}/live"));
        Assert.Equal("Armed", live.GetProperty("health").GetProperty("state").GetString());
        Assert.True(live.GetProperty("health").GetProperty("verified").GetBoolean());
    }

    [Fact]
    public async Task An_unverified_alarm_is_raised_and_shown_as_unverified()
    {
        await RegisteredAsync();
        await SendAsync(_key, [], _tower.Status());

        var on = WaterOn();
        var receipt = await SendAsync(null, [on], _tower.Status());

        Assert.Equal(ReceiptCode.NotVerified, receipt.Code);
        Assert.False((await IncidentAsync()).GetProperty("verified").GetBoolean());
        Assert.True((await PartAsync()).IsActive);
        Assert.Equal(DeviceState.AlarmWater, await StateAsync());

        // An unverified end may end what was only ever unverified.
        await SendAsync(null, [WaterOff(on)], _tower.Status());
        Assert.False((await PartAsync()).IsActive);
    }

    [Fact]
    public async Task A_tower_without_a_key_behaves_as_before()
    {
        var on = WaterOn();
        var receipt = await SendAsync(null, [on, WaterOff(on)], _tower.Status());

        Assert.Equal((ReceiptCode.Ok, 2u), (receipt.Code, receipt.SavedUpTo));
        Assert.False((await PartAsync()).IsActive);
        Assert.False((await PartAsync()).Verified);
    }

    [Fact]
    public async Task Records_that_arrived_first_are_verified_when_the_key_is_registered()
    {
        var on = WaterOn();
        await SendAsync(_key, [on], _tower.Status());
        Assert.Equal((byte)Verification.UnknownKey, (await EventsAsync()).Single().Verification);

        await RegisteredAsync();

        Assert.Equal((byte)Verification.Verified, (await EventsAsync()).Single().Verification);
        Assert.True((await PartAsync()).Verified);
        Assert.Equal((byte)Verification.Verified,
            await _host.DbAsync(db => db.TowerReports.Select(r => r.Verification).SingleAsync()));
    }

    [Fact]
    public async Task A_revoked_key_vouches_for_nothing_new_and_old_records_are_flagged()
    {
        await RegisteredAsync();
        var on = WaterOn();
        await SendAsync(_key, [on], _tower.Status());

        Assert.Equal(HttpStatusCode.BadRequest, (await RevokeAsync(_technician, _key, "RS_WRONG")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,
            (await RevokeAsync(_technician, _key, Permanent, DateTime.UtcNow.AddHours(-1))).StatusCode);

        Assert.True((await EventsAsync()).Single().NeedsReview);
        // The alarm it raised stays; its "off" signed with the revoked key does not end it.
        Assert.True((await PartAsync()).IsActive);
        var receipt = await SendAsync(_key, [WaterOff(on)], _tower.Status());
        Assert.Equal(ReceiptCode.NotVerified, receipt.Code);
        Assert.True((await PartAsync()).IsActive);
        Assert.Equal((byte)Verification.RevokedKey, (await EventsAsync())[1].Verification);
    }

    [Fact]
    public async Task A_signed_report_sent_again_later_does_not_replace_a_newer_one()
    {
        await RegisteredAsync();
        _tower.Identity = _key;
        var old = _tower.Status();
        var oldSignature = _tower.SignStatus(old, at: DateTime.UtcNow.AddMinutes(-20));
        WaterOn();
        await SendAsync(_key, [], _tower.Status());

        // Exactly as it was signed, before anything had happened.
        var replay = new TowerSection
        {
            NodeId = _tower.Node, LogId = _tower.LogId, Newest = 0, FirstAvailable = 1, Status = old,
            StatusSignature = oldSignature
        };
        await _chain.SendAsync(_tower, [replay]);

        Assert.Equal(DeviceState.AlarmWater, await StateAsync());
    }
}
