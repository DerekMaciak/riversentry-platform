using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Contracts.Identity;
using RiverSentry.Contracts.Ingest;
using RiverSentry.Contracts.Remote;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;
using RiverSentry.TowerSimulator;

namespace RiverSentry.Api.IntegrationTests;

/// <summary>
/// Remote tower commands: who may, what stops them, and above all that nothing is said to be done until the
/// tower's own signature says so.
/// </summary>
public sealed partial class RemoteCommandTests : IAsyncLifetime
{
    private readonly RemoteKeys _keys = new();
    private readonly Family _family = new() { Id = Guid.NewGuid(), Name = "Remote family" };
    private readonly AppUser _boss = Database.NewUser(admin: true);
    private readonly AppUser _admin = Database.NewUser(admin: true);
    private readonly AppUser _technician = Database.NewUser();
    private readonly AppUser _owner = Database.NewUser();
    private readonly AppUser _nobody = Database.NewUser();
    private SignedInHost _host = null!;
    private Device _device = null!;
    private Device _second = null!;
    private RemoteTower _tower = null!;
    private RemoteTower _quiet = null!;

    public async Task InitializeAsync()
    {
        _technician.IsPlatformTechnician = true;
        _host = NewHost();
        await _host.SaveAsync(_family, _boss, _admin, _technician, _owner, _nobody,
            new AccessGrant { Id = Guid.NewGuid(), UserId = _owner.Id, FamilyId = _family.Id, Role = AccessRole.Owner });
        (_device, _tower) = await AddAsync(_host, "02DD00000001", _family.Id);
        (_second, _quiet) = await AddAsync(_host, "02DD00000002", _family.Id);
    }

    public async Task DisposeAsync() => await _host.DisposeAsync();

    private SignedInHost NewHost(Action<IWebHostBuilder>? more = null) => new(builder =>
    {
        builder.UseSetting("RemoteCommands:CommandKey", _keys.CommandKey);
        builder.UseSetting("RemoteCommands:CommandCertificate", Convert.ToHexString(_keys.CommandCertificate));
        builder.UseSetting("RemoteCommands:Owner", _boss.Id.ToString());
        builder.UseSetting("RemoteCommands:RootPublicKeys:0", Convert.ToHexString(_keys.Root.PublicKey));
        more?.Invoke(builder);
    });

    private static async Task<(Device, RemoteTower)> AddAsync(SignedInHost host, string mac, Guid? family)
    {
        var device = Database.NewDevice(mac, family);
        var keyId = Guid.NewGuid();
        var (text, hash) = TowerKeyText.Create(keyId);
        var identity = SimulatorKey.Create();
        await host.SaveAsync(device,
            new TowerKey { Id = keyId, DeviceId = device.Id, SecretHash = hash, CreatedAt = DateTime.UtcNow },
            new TowerIdentityKey
            {
                Id = Guid.NewGuid(), DeviceId = device.Id, Algorithm = 1, PublicKey = identity.PublicKey,
                SealingPublicKey = SimulatorKey.Create().PublicKey, KeyId = identity.KeyId,
                Status = IdentityKeyStatus.Active, Provenance = KeyProvenance.Technician, RegisteredAt = DateTime.UtcNow
            });
        return (device, new RemoteTower(mac, text, identity));
    }

    // Helpers

    private Task<HttpResponseMessage> AskAsync(
        string action, AppUser? user = null, Guid? tower = null, Guid? family = null, int? hours = null,
        string? confirm = null, string reason = "Test of the remote commands") =>
        _host.As(user ?? _boss).PostAsJsonAsync("api/v1/remote/commands", new RemoteRequestDto(
            action, family is null ? tower ?? _device.Id : null, family, hours, 2, reason,
            confirm ?? (family is null ? _device.Name : _family.Name)));

    private async Task<JsonElement> AskedAsync(string action, int? hours = null, Guid? family = null) =>
        await SignedInHost.JsonAsync(await AskAsync(action, hours: hours, family: family));

    private async Task<JsonElement> OverviewAsync(AppUser? user = null) => await SignedInHost.JsonAsync(
        await _host.As(user ?? _boss).GetAsync($"api/v1/remote?towerId={_device.Id}"));

    private async Task<string[]> StatusesAsync() => (await OverviewAsync()).GetProperty("commands")
        .EnumerateArray().Reverse().Select(c => c.GetProperty("status").GetString()!).ToArray();

    private async Task<JsonElement> PublicDeviceAsync() =>
        (await SignedInHost.JsonAsync(await _host.Anonymous().GetAsync("api/devices"))).EnumerateArray()
            .Single(d => d.GetProperty("id").GetGuid() == _device.Id);

    private Task<List<RemoteCommand>> CommandsAsync() => _host.DbAsync(db =>
        db.RemoteCommands.AsNoTracking().OrderBy(c => c.Number).ToListAsync());

    /// <summary>One poll to be given the command, and one to bring the answer back.</summary>
    private async Task RoundAsync()
    {
        Assert.Equal(HttpStatusCode.OK, await _tower.PollAsync(_host.Anonymous()));
        Assert.Equal(HttpStatusCode.OK, await _tower.PollAsync(_host.Anonymous()));
    }

    // Who may

    [Fact]
    public async Task Only_the_named_owner_may_command()
    {
        foreach (var user in new[] { _admin, _technician, _owner, _nobody })
            Assert.Equal(HttpStatusCode.Forbidden, (await AskAsync("disable", user, hours: 1)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _host.Anonymous().PostAsJsonAsync("api/v1/remote/commands",
            new RemoteRequestDto("disable", _device.Id, null, 1, 1, "Anonymous", _device.Name))).StatusCode);

        Assert.Empty(await CommandsAsync());
        Assert.True(await _host.DbAsync(db => db.AuditEntries.AnyAsync(a => a.EntityType == "RemoteCommand"
            && a.Reason == "Not the named owner")));
        // The family's owner may read what was done; a stranger may not.
        Assert.False((await OverviewAsync(_owner)).GetProperty("mayCommand").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound,
            (await _host.As(_nobody).GetAsync($"api/v1/remote?towerId={_device.Id}")).StatusCode);
    }

    [Fact]
    public async Task Without_a_named_owner_or_a_key_nothing_can_be_commanded()
    {
        await using var noOwner = NewHost(b => b.UseSetting("RemoteCommands:Owner", ""));
        await noOwner.SaveAsync(Database.NewUser(admin: true));
        var admin = await noOwner.DbAsync(db => db.Users.AsNoTracking().FirstAsync(u => u.IsPlatformAdmin));
        Assert.Equal(HttpStatusCode.Forbidden, (await noOwner.As(admin).PostAsJsonAsync("api/v1/remote/commands",
            new RemoteRequestDto("enable", Guid.NewGuid(), null, null, 1, "No owner", "x"))).StatusCode);

        await using var noKey = NewHost(b => b.UseSetting("RemoteCommands:CommandKey", ""));
        var boss = new AppUser
        {
            Id = _boss.Id, ExternalId = _boss.ExternalId, Email = _boss.Email, IsPlatformAdmin = true
        };
        var device = Database.NewDevice("02DD000000FF");
        await noKey.SaveAsync(boss, device);
        var refused = await noKey.As(boss).PostAsJsonAsync("api/v1/remote/commands",
            new RemoteRequestDto("enable", device.Id, null, null, 1, "No key here", device.Name));
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("No command key is configured", await refused.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_second_sign_in_step_is_needed_where_the_setting_asks_for_it()
    {
        await using var host = NewHost(b => b.UseSetting("Authentication:RequireMfaForRemoteCommands", "true"));
        var boss = new AppUser
        {
            Id = _boss.Id, ExternalId = _boss.ExternalId, Email = _boss.Email, IsPlatformAdmin = true
        };
        var device = Database.NewDevice("02DD000000FE");
        await host.SaveAsync(boss, device);
        var request = new RemoteRequestDto("enable", device.Id, null, null, 1, "Needs a second step", device.Name);

        var client = host.As(boss);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.PostAsJsonAsync("api/v1/remote/commands", request)).StatusCode);

        client.DefaultRequestHeaders.Add("X-Test-Amr", "pwd,mfa");
        // Now it gets as far as the tower, which has no registered key.
        var answer = await client.PostAsJsonAsync("api/v1/remote/commands", request);
        Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);
        Assert.Contains("no registered key", await answer.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_reason_and_the_typed_name_are_needed()
    {
        foreach (var response in new[]
                 {
                     await AskAsync("disable", hours: 1, confirm: "wrong name"),
                     await AskAsync("disable", hours: 1, reason: " "),
                     await AskAsync("disable", hours: 0),
                     await AskAsync("disable", hours: 73),
                     await AskAsync("explode"),
                     await AskAsync("disable", hours: 1, family: _family.Id, confirm: _device.Name)
                 })
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await CommandsAsync());
    }

    // Requested, delivered, confirmed

    [Fact]
    public async Task A_disable_is_done_only_when_the_tower_signs_that_it_is()
    {
        var before = await PublicDeviceAsync();
        var asked = await AskedAsync("disable", hours: 2);
        Assert.Equal("requested", asked.GetProperty("commands")[0].GetProperty("status").GetString());

        // Delivered, not done: nothing about the tower has changed.
        await _tower.PollAsync(_host.Anonymous());
        Assert.Equal(["delivered"], await StatusesAsync());
        var delivered = await PublicDeviceAsync();
        Assert.Equal(before.GetProperty("name").GetString(), delivered.GetProperty("name").GetString());
        Assert.Equal("none", (await OverviewAsync()).GetProperty("towers")[0].GetProperty("disable").GetString());

        await _tower.PollAsync(_host.Anonymous());
        Assert.Equal(["confirmed"], await StatusesAsync());
        Assert.Equal("timed", (await OverviewAsync()).GetProperty("towers")[0].GetProperty("disable").GetString());

        // The store app's shape, saying Offline and why in the name.
        var shown = await PublicDeviceAsync();
        Assert.Equal(before.EnumerateObject().Select(p => p.Name), shown.EnumerateObject().Select(p => p.Name));
        Assert.Equal((int)DeviceState.Offline, shown.GetProperty("state").GetInt32());
        Assert.False(shown.GetProperty("isOnline").GetBoolean());
        Assert.EndsWith(" (DISABLED)", shown.GetProperty("name").GetString());

        foreach (var path in new[] { "api/devices/markers", $"api/devices/{_device.Id}", "api/v1/public/live" })
        {
            var text = await _host.Anonymous().GetStringAsync(path);
            Assert.True(text.Contains("(DISABLED)") || text.Contains("\"disabled\":true"), path);
        }
        var monitor = (await SignedInHost.JsonAsync(await _host.As(_owner).GetAsync("api/v1/monitor")))
            .GetProperty("towers").EnumerateArray().Single(t => t.GetProperty("id").GetGuid() == _device.Id);
        Assert.True(monitor.GetProperty("disabled").GetBoolean());
        Assert.NotEqual((int)DeviceState.Armed, monitor.GetProperty("state").GetInt32());

        var events = await _host.As(_owner).GetStringAsync($"api/v1/events?towerId={_device.Id}&types=remote");
        Assert.Contains("Disabled: not protecting", events);
        Assert.Contains("Disable for 2 hours requested", events);

        // Every River Sentry administrator and the family's owner is told, and nobody else.
        var told = await _host.DbAsync(db => db.UserNotifications.AsNoTracking()
            .Where(n => n.Kind == NotificationKind.RemoteDisabled).Select(n => n.UserId).ToListAsync());
        Assert.Equal(new[] { _boss.Id, _admin.Id, _owner.Id }.Order(), told.Order());

        Assert.True(await _host.DbAsync(db => db.AuditEntries.AnyAsync(a => a.EntityType == "RemoteCommand")));
    }

    [Fact]
    public async Task An_answer_signed_by_anyone_else_counts_for_nothing()
    {
        await AskedAsync("disable", hours: 2);
        var target = new RemoteTower(_device.MacAddress, _tower.UploadKey, _tower.Identity);
        await target.PollAsync(_host.Anonymous());

        var forged = _tower.Answer(1, RemoteAction.Disable, RemoteResult.Applied, SimulatorKey.Create());
        await _quiet.PollAsync(_host.Anonymous(), forged);
        var broken = _tower.Answer(1, RemoteAction.Disable, RemoteResult.Applied);
        broken[^2] ^= 1;
        await _quiet.PollAsync(_host.Anonymous(), broken);

        Assert.Equal(["delivered"], await StatusesAsync());
        Assert.DoesNotContain("(DISABLED)", (await PublicDeviceAsync()).GetProperty("name").GetString());
    }

    [Fact]
    public async Task A_refusal_is_shown_and_changes_nothing()
    {
        _tower.Refuses = RemoteResult.Limit;
        await AskedAsync("disable", hours: 2);
        await RoundAsync();

        var command = (await OverviewAsync()).GetProperty("commands")[0];
        Assert.Equal("refused", command.GetProperty("status").GetString());
        Assert.Contains("own limit", command.GetProperty("summary").GetString());
        Assert.DoesNotContain("(DISABLED)", (await PublicDeviceAsync()).GetProperty("name").GetString());
    }

    [Fact]
    public async Task A_restarted_tower_is_given_the_command_again_with_a_new_date()
    {
        await AskedAsync("disable", hours: 2);
        await _tower.PollAsync(_host.Anonymous());
        // It restarts after the command was signed, and never applied it.
        var restarted = new RemoteTower(_device.MacAddress, _tower.UploadKey, _tower.Identity) { Boot = 6, Uptime = 10 };

        await restarted.PollAsync(_host.Anonymous());
        Assert.Equal(6u, RemoteWire.ParseCommand(restarted.Received.Single())!.Fields.Boot);
        await restarted.PollAsync(_host.Anonymous());

        Assert.Equal(["confirmed"], await StatusesAsync());
    }

    [Fact]
    public async Task A_lost_answer_is_recovered_from_the_signed_status()
    {
        await AskedAsync("disable", hours: 2);
        await _tower.PollAsync(_host.Anonymous());
        // Only the status reaches the platform, with the disable and the command's number in it.
        _tower.Uptime += 100;
        await _quiet.PollAsync(_host.Anonymous(), _tower.Status());

        Assert.Equal(["confirmed"], await StatusesAsync());
    }

    [Fact]
    public async Task An_old_status_played_again_does_not_arm_a_disabled_tower()
    {
        _tower.Disable = RemoteDisableKind.None;
        var armed = _tower.Status();
        await AskedAsync("disable", hours: 2);
        await RoundAsync();

        await _quiet.PollAsync(_host.Anonymous(), armed);

        Assert.EndsWith("(DISABLED)", (await PublicDeviceAsync()).GetProperty("name").GetString());
    }

    [Fact]
    public async Task A_timed_disable_that_has_ended_is_unknown_not_armed()
    {
        await AskedAsync("disable", hours: 1);
        await RoundAsync();
        await _host.DbAsync(async db =>
        {
            var device = await db.Devices.SingleAsync(d => d.Id == _device.Id);
            device.RemoteDisabledUntil = DateTime.UtcNow.AddMinutes(-1);
            device.LastStatusAt = DateTime.UtcNow.AddMinutes(-5);
            device.State = DeviceState.Armed;
            return await db.SaveChangesAsync();
        });

        var shown = await PublicDeviceAsync();
        Assert.Equal((int)DeviceState.Unknown, shown.GetProperty("state").GetInt32());
    }

    // Carried by radio

    [Fact]
    public async Task A_tower_without_internet_is_reached_through_its_family()
    {
        await AskedAsync("disable", hours: 2);
        await _quiet.PollAsync(_host.Anonymous());
        Assert.Empty(_quiet.Carried); // never heard from, so there is no clock to date a command by

        // Its status arrives over radio through its family, and the command goes back the same way.
        await _quiet.PollAsync(_host.Anonymous(), _tower.Status());
        var carried = Assert.Single(_quiet.Carried);
        var overview = (await OverviewAsync()).GetProperty("commands")[0];
        Assert.Equal("delivered", overview.GetProperty("status").GetString());
        Assert.Contains("carry by radio", overview.GetProperty("summary").GetString());

        _tower.Receive(_keys.CommandCertificate);
        _tower.Receive(carried);
        await _quiet.PollAsync(_host.Anonymous(), _tower.Answer(1, RemoteAction.Disable, RemoteResult.Applied));

        Assert.Equal(["confirmed"], await StatusesAsync());
    }

    // Alarm off

    private async Task WaterAlarmAsync()
    {
        var incident = new Incident
        {
            Id = Guid.NewGuid(), ScopeId = _family.Id, OriginNode = _tower.Node, OriginSequence = 7,
            StartedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        };
        await _host.SaveAsync(incident, new IncidentTower
        {
            Id = Guid.NewGuid(), IncidentId = incident.Id, DeviceId = _device.Id, LogId = 1, OnSequence = 7,
            AlarmKind = (byte)TowerAlarmKind.Water, Reality = (byte)TowerReality.Real, IsActive = true,
            OnReceivedAt = DateTime.UtcNow
        });
    }

    [Fact]
    public async Task Alarm_off_names_the_alarm_and_is_allowed_three_times_a_day()
    {
        var none = await AskAsync("alarmOff");
        Assert.Equal(HttpStatusCode.BadRequest, none.StatusCode);
        Assert.Contains("No active alarm", await none.Content.ReadAsStringAsync());

        await WaterAlarmAsync();
        for (var i = 0; i < 3; i++)
        {
            await AskedAsync("alarmOff");
            await RoundAsync();
        }
        var fields = RemoteWire.ParseCommand(_tower.Received[0])!.Fields;
        Assert.Equal([new RemoteIncident(_tower.Node, 7)], fields.Incidents);
        Assert.InRange(fields.Deadline - _tower.Uptime, 0u, 600u);
        Assert.Equal(["confirmed", "confirmed", "confirmed"], await StatusesAsync());

        var fourth = await AskAsync("alarmOff");
        Assert.Equal(HttpStatusCode.BadRequest, fourth.StatusCode);
        Assert.Contains("3 times", await fourth.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task An_unanswered_alarm_off_expires_and_is_not_sent_again()
    {
        await WaterAlarmAsync();
        await AskedAsync("alarmOff");
        await _host.DbAsync(db => db.RemoteCommands.ExecuteUpdateAsync(s =>
            s.SetProperty(c => c.ExpiresAt, DateTime.UtcNow.AddSeconds(-1))));

        await RoundAsync();

        Assert.Empty(_tower.Received);
        Assert.Equal(["expired"], await StatusesAsync());
        Assert.Contains("not delivered",
            (await OverviewAsync()).GetProperty("commands")[0].GetProperty("summary").GetString());
    }

    // Permanent

    [Fact]
    public async Task A_permanent_disable_needs_the_second_signature()
    {
        var asked = await AskedAsync("permanent");
        var second = asked.GetProperty("commands").EnumerateArray().Single(c => c.GetProperty("stage").GetInt32() == 2);
        var needed = second.GetProperty("signatureNeeded");
        Assert.Contains("--sign-permanent", needed.GetProperty("command").GetString());
        await RoundAsync();

        // Until it is signed, it is a 72 hour disable and said to be nothing more.
        var tower = (await OverviewAsync()).GetProperty("towers")[0];
        Assert.Equal("timed", tower.GetProperty("disable").GetString());
        Assert.True(tower.GetProperty("permanentPending").GetBoolean());

        var id = second.GetProperty("id").GetGuid();
        var number = needed.GetProperty("number").GetUInt32();
        var message = RemoteWire.PermanentPreimage(0, _tower.Node, _tower.Identity.KeyId, number, 1);
        Task<HttpResponseMessage> UploadAsync(byte[] signature, byte[] certificate) => _host.As(_boss)
            .PostAsJsonAsync($"api/v1/remote/commands/{id}/signature", new RemoteSignatureDto(
                Convert.ToHexString(signature), Convert.ToHexString(certificate)));

        Assert.Equal(HttpStatusCode.BadRequest,
            (await UploadAsync(SimulatorKey.Create().Sign(message), _keys.PermanentCertificate)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await UploadAsync(_keys.Permanent.Sign(message), new RemoteKeys().PermanentCertificate)).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await UploadAsync(_keys.Permanent.Sign(message), _keys.PermanentCertificate)).StatusCode);
        await RoundAsync();

        Assert.Equal(RemoteDisableKind.Permanent, _tower.Disable);
        Assert.Equal("permanent", (await OverviewAsync()).GetProperty("towers")[0].GetProperty("disable").GetString());

        await AskedAsync("enable");
        await RoundAsync();
        Assert.Equal("none", (await OverviewAsync()).GetProperty("towers")[0].GetProperty("disable").GetString());
        Assert.DoesNotContain("(DISABLED)", (await PublicDeviceAsync()).GetProperty("name").GetString());
    }

    [Fact]
    public async Task Cancelling_a_disable_already_sent_sends_an_enable()
    {
        var asked = await AskedAsync("disable", hours: 2);
        var id = asked.GetProperty("commands")[0].GetProperty("id").GetGuid();
        await _tower.PollAsync(_host.Anonymous());

        var cancelled = await SignedInHost.JsonAsync(
            await _host.As(_boss).PostAsync($"api/v1/remote/commands/{id}/cancel", null));

        Assert.Equal("enable", cancelled.GetProperty("action").GetString());
        Assert.Equal(["cancelled", "requested"], await StatusesAsync());
    }

    // Against misuse

    [Fact]
    public async Task Disabling_many_families_at_once_is_refused()
    {
        var others = new List<(Device Device, Family Family)>();
        for (var i = 0; i < 4; i++)
        {
            var family = new Family { Id = Guid.NewGuid(), Name = $"Limit family {i}" };
            await _host.SaveAsync(family);
            var (device, _) = await AddAsync(_host, $"02DD0000001{i}", family.Id);
            others.Add((device, family));
        }

        foreach (var (device, _) in others.Take(3))
            Assert.Equal(HttpStatusCode.OK,
                (await AskAsync("disable", tower: device.Id, hours: 1, confirm: device.Name)).StatusCode);
        var fourth = await AskAsync("disable", tower: others[3].Device.Id, hours: 1, confirm: others[3].Device.Name);

        Assert.Equal(HttpStatusCode.BadRequest, fourth.StatusCode);
        Assert.Contains("Limit reached", await fourth.Content.ReadAsStringAsync());
        Assert.Equal(3, (await CommandsAsync()).Count);
    }

    [Fact]
    public async Task A_family_command_is_one_for_each_tower()
    {
        var asked = await AskedAsync("disable", hours: 1, family: _family.Id);

        Assert.Equal(2, asked.GetProperty("commands").GetArrayLength());
        Assert.Single(asked.GetProperty("commands").EnumerateArray().Select(c => c.GetProperty("batchId").GetGuid())
            .Distinct());
    }

    [Fact]
    public async Task Any_administrator_can_stop_signing_and_only_the_owner_can_lift_it()
    {
        await AskedAsync("disable", hours: 1);
        Task<HttpResponseMessage> FreezeAsync(AppUser user, bool frozen) => _host.As(user)
            .PostAsJsonAsync("api/v1/remote/freeze", new RemoteFreezeDto(frozen, "Something is wrong"));

        Assert.Equal(HttpStatusCode.Forbidden, (await FreezeAsync(_owner, true)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await FreezeAsync(_admin, true)).StatusCode);

        await _tower.PollAsync(_host.Anonymous());
        Assert.Empty(_tower.Received);
        Assert.Equal(HttpStatusCode.BadRequest, (await AskAsync("disable", hours: 1)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await AskAsync("enable")).StatusCode);
        await _tower.PollAsync(_host.Anonymous());
        Assert.Equal(RemoteAction.Enable, RemoteWire.ParseCommand(_tower.Received.Single())!.Fields.Action);

        Assert.Equal(HttpStatusCode.Forbidden, (await FreezeAsync(_admin, false)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await FreezeAsync(_boss, false)).StatusCode);
    }

    [Fact]
    public async Task The_tower_route_needs_the_towers_own_key_and_well_formed_records()
    {
        var anonymous = await _host.Anonymous().PostAsync("api/v1/tower-commands", new ByteArrayContent([]));
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        async Task<HttpResponseMessage> SendAsync(byte[] body)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "api/v1/tower-commands")
            {
                Content = new ByteArrayContent(body)
            };
            request.Headers.Authorization = new("Tower", _tower.UploadKey);
            return await _host.Anonymous().SendAsync(request);
        }

        var empty = await SendAsync([]);
        Assert.Equal(HttpStatusCode.OK, empty.StatusCode);
        Assert.Empty(await empty.Content.ReadAsByteArrayAsync());
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync([1, 2, 3])).StatusCode);
    }
}
