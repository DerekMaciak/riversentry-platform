using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Contracts.Follow;
using RiverSentry.Contracts.Identity;
using RiverSentry.Contracts.Ingest;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;
using RiverSentry.TowerSimulator;

namespace RiverSentry.Api.IntegrationTests;

/// <summary>
/// Which towers of other families a family follows: who may change it, that "applied" and "path confirmed" come
/// only from a tower's own signature, and that nothing followed is dropped without somebody deciding.
/// </summary>
public sealed class FollowListTests : IAsyncLifetime
{
    private readonly RemoteKeys _keys = new();
    private readonly Family _here = new() { Id = Guid.NewGuid(), Name = "Followers" };
    private readonly Family _there = new() { Id = Guid.NewGuid(), Name = "Upstream" };
    private readonly AppUser _admin = Database.NewUser(admin: true);
    private readonly AppUser _technician = Database.NewUser();
    private readonly AppUser _owner = Database.NewUser();
    private readonly AppUser _nobody = Database.NewUser();
    private SignedInHost _host = null!;
    private Device _followerDevice = null!;
    private Device _secondDevice = null!;
    private Device _sourceA = null!;
    private Device _sourceB = null!;
    private FollowerTower _follower = null!;
    private FollowerTower _second = null!;
    private SimulatorKey _keyA = null!;
    private SimulatorKey _keyB = null!;

    public async Task InitializeAsync()
    {
        _technician.IsPlatformTechnician = true;
        _host = NewHost();
        await _host.SaveAsync(_here, _there, _admin, _technician, _owner, _nobody,
            new AccessGrant { Id = Guid.NewGuid(), UserId = _owner.Id, FamilyId = _here.Id, Role = AccessRole.Owner });
        (_followerDevice, _, var firstKey, var firstUpload) = await AddAsync("02EE00000001", _here.Id);
        (_secondDevice, _, var secondKey, var secondUpload) = await AddAsync("02EE00000002", _here.Id);
        (_sourceA, _, _keyA, _) = await AddAsync("02EE000000A1", _there.Id);
        (_sourceB, _, _keyB, _) = await AddAsync("02EE000000B1", _there.Id);
        _follower = new FollowerTower(_followerDevice.MacAddress, firstUpload, firstKey);
        _second = new FollowerTower(_secondDevice.MacAddress, secondUpload, secondKey);
    }

    public async Task DisposeAsync() => await _host.DisposeAsync();

    private SignedInHost NewHost(Action<IWebHostBuilder>? more = null) => new(builder =>
    {
        builder.UseSetting("RemoteCommands:CommandKey", _keys.CommandKey);
        builder.UseSetting("RemoteCommands:CommandCertificate", Convert.ToHexString(_keys.CommandCertificate));
        more?.Invoke(builder);
    });

    private async Task<(Device, string, SimulatorKey, string)> AddAsync(string mac, Guid? family, int type = 2)
    {
        var device = Database.NewDevice(mac, family, type);
        var keyId = Guid.NewGuid();
        var (upload, hash) = TowerKeyText.Create(keyId);
        var identity = SimulatorKey.Create();
        await _host.SaveAsync(device,
            new TowerKey { Id = keyId, DeviceId = device.Id, SecretHash = hash, CreatedAt = DateTime.UtcNow },
            new TowerIdentityKey
            {
                Id = Guid.NewGuid(), DeviceId = device.Id, Algorithm = 1, PublicKey = identity.PublicKey,
                SealingPublicKey = SimulatorKey.Create().PublicKey, KeyId = identity.KeyId,
                Status = IdentityKeyStatus.Active, Provenance = KeyProvenance.Technician, RegisteredAt = DateTime.UtcNow
            });
        return (device, mac, identity, upload);
    }

    private string Url => $"api/v1/families/{_here.Id}/follow-list";

    private async Task<FollowListViewDto> ViewAsync(AppUser? user = null) =>
        (await _host.As(user ?? _admin).GetFromJsonAsync<FollowListViewDto>(Url))!;

    private async Task<FollowListViewDto> SaveAsync(params Device[] sources) =>
        await SavedAsync(await PutAsync(_admin, (await ViewAsync()).Version, sources));

    private static async Task<FollowListViewDto> SavedAsync(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<FollowListViewDto>())!;
    }

    private Task<HttpResponseMessage> PutAsync(AppUser user, long version, params Device[] sources) =>
        _host.As(user).PutAsJsonAsync(Url, new FollowListSaveDto(version, sources.Select(d => d.Id).ToList()));

    private Task<HttpResponseMessage> ResolveAsync(string choice, string stamp, Guid? tower = null) =>
        _host.As(_admin).PostAsJsonAsync(Url + "/resolve", new FollowResolveDto(choice, tower, stamp));

    private FollowedTower Wire(Device device, SimulatorKey key) =>
        new(TowerNodeId.FromMac(device.MacAddress)!.Value, key.PublicKey, "x");

    private async Task PollAsync(FollowerTower tower, int times = 3)
    {
        for (var i = 0; i < times; i++) await tower.PollAsync(_host.Anonymous());
    }

    private static string StateOf(FollowListViewDto view, Device tower) =>
        view.Towers.Single(t => t.TowerId == tower.Id).State;

    // Who may

    [Fact]
    public async Task Only_River_Sentry_staff_change_a_list_and_a_family_owner_may_only_read_it()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await PutAsync(_owner, 0, _sourceA)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PutAsync(_nobody, 0, _sourceA)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _host.Anonymous().PutAsJsonAsync(Url,
            new FollowListSaveDto(0, [_sourceA.Id]))).StatusCode);
        Assert.False((await ViewAsync(_owner)).MayEdit);
        Assert.Equal(HttpStatusCode.NotFound, (await _host.As(_nobody).GetAsync(Url)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await _host.As(_owner).GetAsync("api/v1/follow-lists/directory")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _host.As(_owner).PostAsJsonAsync(
            "api/v1/follow-lists/field-report", new FollowFieldReportDto(_follower.Node, DateTime.UtcNow, [])))
            .StatusCode);

        var saved = await SavedAsync(await PutAsync(_technician, 0, _sourceA));
        Assert.Equal(1, saved.Version);
        Assert.True(await _host.DbAsync(db => db.AuditEntries.AnyAsync(a => a.EntityType == nameof(FollowEntry))));
        Assert.True(await _host.DbAsync(db => db.AuditEntries.AnyAsync(a => a.Reason == "Role is not enough")));
    }

    [Fact]
    public async Task A_change_needs_the_second_sign_in_step()
    {
        await using var strict = new SignedInHost(b =>
            b.UseSetting("Authentication:RequireMfaForRemoteCommands", "true"));
        var admin = Database.NewUser(admin: true);
        var family = new Family { Id = Guid.NewGuid(), Name = "Strict" };
        await strict.SaveAsync(admin, family);

        var response = await strict.As(admin).PutAsJsonAsync($"api/v1/families/{family.Id}/follow-list",
            new FollowListSaveDto(0, []));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains("second sign-in step", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_stale_screen_cannot_overwrite_a_newer_list()
    {
        await SaveAsync(_sourceA);
        Assert.Equal(HttpStatusCode.Conflict, (await PutAsync(_admin, 0, _sourceB)).StatusCode);
        Assert.Equal(_sourceA.Id, Assert.Single((await ViewAsync()).Followed).TowerId);
    }

    // Which towers may be followed

    [Fact]
    public async Task A_tower_that_can_never_set_anyone_off_cannot_be_picked()
    {
        var types = await _host.DbAsync(db => db.ProductTypes.ToDictionaryAsync(t => t.Code, t => t.Id));
        var (dry, _, _, _) = await AddAsync("02EE000000C1", _there.Id, types["CT-1A"]);
        var (unsure, _, _, _) = await AddAsync("02EE000000D1", _there.Id, types["CS-1A"]);

        var refused = await PutAsync(_admin, 0, dry);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("no water sensor", await refused.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.BadRequest, (await PutAsync(_admin, 0, _secondDevice)).StatusCode);

        var saved = await SaveAsync(unsure);
        Assert.Contains("Not confirmed", Assert.Single(saved.Followed).Warning);

        var directory = (await _host.As(_admin)
            .GetFromJsonAsync<FollowDirectoryDto>("api/v1/follow-lists/directory"))!;
        Assert.Contains("no water sensor", directory.Towers.Single(t => t.TowerId == dry.Id).Unavailable);
        Assert.Null(directory.Towers.Single(t => t.TowerId == unsure.Id).Unavailable);
        Assert.NotNull(directory.Towers.Single(t => t.TowerId == unsure.Id).Warning);
    }

    [Fact]
    public async Task A_followed_source_that_stops_qualifying_needs_attention_and_stays_listed()
    {
        await SaveAsync(_sourceA, _sourceB);
        var types = await _host.DbAsync(db => db.ProductTypes.ToDictionaryAsync(t => t.Code, t => t.Id));
        await _host.DbAsync(async db =>
        {
            (await db.Devices.SingleAsync(d => d.Id == _sourceA.Id)).ProductTypeId = types["CT-1B"];
            var key = await db.TowerIdentityKeys.SingleAsync(k => k.DeviceId == _sourceB.Id);
            key.Status = IdentityKeyStatus.Revoked;
            return await db.SaveChangesAsync();
        });

        var view = await ViewAsync();
        Assert.Equal(["attention", "attention"], view.Followed.Select(f => f.Status));
        // Saving something else does not quietly drop them.
        var saved = await SaveAsync(_sourceA, _sourceB);
        Assert.Equal(2, saved.Followed.Count);
    }

    // Delivery: only the tower's own word

    [Fact]
    public async Task Applied_is_said_only_when_the_towers_signed_report_matches()
    {
        var saved = await SaveAsync(_sourceA, _sourceB);
        Assert.Equal("waiting", saved.State);

        await PollAsync(_follower);

        Assert.Equal(2, _follower.List.Count);
        Assert.Equal(FollowOrigin.Platform, _follower.Origin);
        var view = await ViewAsync();
        Assert.Equal("applied", StateOf(view, _followerDevice));
        Assert.Equal("waiting", StateOf(view, _secondDevice));
        Assert.Equal("waiting", view.State);

        await PollAsync(_second);
        Assert.Equal("applied", (await ViewAsync()).State);
    }

    [Fact]
    public async Task A_report_signed_with_another_key_or_replayed_changes_nothing()
    {
        await SaveAsync(_sourceA);
        var before = _follower.Reports();
        await PollAsync(_follower);
        Assert.Equal("applied", StateOf(await ViewAsync(), _followerDevice));

        var forger = new FollowerTower(_followerDevice.MacAddress, "x", SimulatorKey.Create());
        await _second.PollAsync(_host.Anonymous(), [.. forger.Reports(), .. before]);

        Assert.Equal("applied", StateOf(await ViewAsync(), _followerDevice));
        Assert.True(await _host.DbAsync(db => db.AuditEntries.AnyAsync(a =>
            a.Reason == "Unverified follow-list report")));
    }

    [Fact]
    public async Task A_tower_that_has_not_reported_is_sent_nothing_so_older_firmware_is_left_alone()
    {
        await SaveAsync(_sourceA);
        var remote = new RemoteTower(_followerDevice.MacAddress,
            await UploadKeyAsync(_followerDevice), _follower.Identity);

        await remote.PollAsync(_host.Anonymous());

        Assert.Equal(0, remote.Certificates);
    }

    private async Task<string> UploadKeyAsync(Device device)
    {
        var id = Guid.NewGuid();
        var (text, hash) = TowerKeyText.Create(id);
        await _host.SaveAsync(new TowerKey { Id = id, DeviceId = device.Id, SecretHash = hash, CreatedAt = DateTime.UtcNow });
        return text;
    }

    [Fact]
    public async Task A_long_list_arrives_over_several_polls_and_a_gateway_carries_a_silent_towers_list()
    {
        var sources = new List<Device> { _sourceA, _sourceB };
        for (var i = 0; i < 10; i++) sources.Add((await AddAsync($"02EE0000F0{i:00}", _there.Id)).Item1);
        await SaveAsync([.. sources]);

        // The second tower has no internet: its report comes through the first, which is given its frames.
        var carriedReports = _second.Reports();
        await _follower.PollAsync(_host.Anonymous(), [.. carriedReports]);
        for (var i = 0; i < 12; i++) await _follower.PollAsync(_host.Anonymous());

        Assert.Equal(12, _follower.List.Count);
        Assert.Equal("applied", StateOf(await ViewAsync(), _followerDevice));
    }

    [Fact]
    public async Task A_phone_carries_a_list_to_a_tower_without_internet()
    {
        await SaveAsync(_sourceA);

        var carry = await CollectAsync(_technician);
        var list = carry.Lists.Single(l => l.Node == _follower.Node);
        Assert.Equal("onPhone", StateOf(await ViewAsync(), _followerDevice));

        foreach (var frame in list.Frames) _follower.Receive(Convert.FromHexString(frame));
        await ReportAsync(_technician, [], new FollowHandedDto(_follower.Node, list.ListVersion));
        var view = await ViewAsync();
        Assert.Equal("onPhone", StateOf(view, _followerDevice));
        Assert.Contains("Not confirmed", view.Towers.Single(t => t.TowerId == _followerDevice.Id).Text);

        _follower.Uptime += 10;
        var result = await ReportAsync(_technician, _follower.Reports());
        Assert.Equal(1, result.Accepted);
        Assert.Equal("applied", StateOf(await ViewAsync(), _followerDevice));
        Assert.DoesNotContain((await CollectAsync(_technician)).Lists, l => l.Node == _follower.Node);
        Assert.Empty((await CollectAsync(_nobody)).Lists);
    }

    private async Task<FollowCarryDto> CollectAsync(AppUser user)
    {
        var response = await _host.As(user).PostAsync("api/v1/follow-lists/carry/collect", null);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<FollowCarryDto>())!;
    }

    private async Task<FollowCarryResultDto> ReportAsync(
        AppUser user, IReadOnlyList<byte[]> reports, FollowHandedDto? handed = null, int age = 0)
    {
        var response = await _host.As(user).PostAsJsonAsync("api/v1/follow-lists/carry/report",
            new FollowCarryReportDto(
                reports.Select(r => new FollowCarriedReportDto(Convert.ToHexString(r), age)).ToList(),
                handed is null ? [] : [handed]));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<FollowCarryResultDto>())!;
    }

    // Paths

    [Fact]
    public async Task A_path_is_confirmed_only_by_a_followers_signed_word_that_it_checked_the_source()
    {
        await SaveAsync(_sourceA, _sourceB);
        await PollAsync(_follower);
        Assert.All((await ViewAsync()).Followed, f => Assert.Equal("notConfirmed", f.Status));

        var nodeA = Wire(_sourceA, _keyA).Node;
        var nodeB = Wire(_sourceB, _keyB).Node;
        _follower.Paths[nodeA] = (FollowPathFlags.Heard, 3600);
        _follower.Paths[nodeB] = (FollowPathFlags.NoAnswer, 60);
        await PollAsync(_follower, 1);

        var view = await ViewAsync();
        var a = view.Followed.Single(f => f.Node == nodeA);
        Assert.Equal("confirmed", a.Status);
        Assert.Equal(_followerDevice.Name, a.ConfirmedBy);
        Assert.InRange((DateTime.UtcNow - a.ConfirmedAt!.Value).TotalMinutes, 55, 65);
        Assert.Equal("noAnswer", view.Followed.Single(f => f.Node == nodeB).Status);
    }

    // Why it is sounding

    [Fact]
    public async Task A_family_set_off_by_a_followed_tower_is_told_which_and_which_of_its_towers_confirmed()
    {
        await SaveAsync(_sourceA);
        var origin = Wire(_sourceA, _keyA).Node;
        var incident = new Incident
        {
            Id = Guid.NewGuid(), ScopeId = _here.Id, OriginNode = origin, OriginSequence = 1,
            StartedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        };
        await _host.SaveAsync(incident, new IncidentTower
        {
            Id = Guid.NewGuid(), IncidentId = incident.Id, DeviceId = _followerDevice.Id, OnSequence = 1,
            AlarmKind = (byte)TowerAlarmKind.Upstream, Cause = (byte)TowerCause.Relay,
            OnAt = DateTime.UtcNow, OnReceivedAt = DateTime.UtcNow, IsActive = true
        });

        var live = (await _host.As(_owner).GetFromJsonAsync<LiveDto>("api/v1/live"))!;

        var alarm = Assert.Single(live.Incidents);
        // The whole name, not the 15 characters a tower is sent.
        Assert.Contains($"Water at {_sourceA.Name}, a tower this family follows", alarm.Cause);
        Assert.Equal(_sourceA.Name, alarm.Followed!.Source);
        Assert.Equal([_followerDevice.Name], alarm.Followed!.Sounding.Select(t => t.Name));
        Assert.Equal([_secondDevice.Name], alarm.Followed.NotConfirmed.Select(t => t.Name));
        // The public is told nothing about who follows whom.
        var open = await _host.Anonymous().GetStringAsync("api/v1/public/live");
        Assert.DoesNotContain("follows", open);
    }

    // Trigger towers

    [Fact]
    public async Task A_followed_tower_is_a_trigger_tower_and_only_real_water_counts_as_having_set_off()
    {
        await SaveAsync(_sourceA);
        var origin = (long)Wire(_sourceA, _keyA).Node;
        async Task IncidentAsync(DateTime at, TowerAlarmKind kind)
        {
            var incident = new Incident
            {
                Id = Guid.NewGuid(), ScopeId = _here.Id, OriginNode = origin, OriginSequence = at.Ticks,
                StartedAt = at, UpdatedAt = at
            };
            await _host.SaveAsync(incident, new IncidentTower
            {
                Id = Guid.NewGuid(), IncidentId = incident.Id, DeviceId = _followerDevice.Id,
                AlarmKind = (byte)kind, OnAt = at, OnReceivedAt = at
            });
        }
        var real = DateTime.UtcNow.AddDays(-9);
        await IncidentAsync(real, TowerAlarmKind.Upstream);
        await IncidentAsync(DateTime.UtcNow.AddDays(-1), TowerAlarmKind.Drill);

        var trigger = Assert.Single((await _host.As(_admin)
            .GetFromJsonAsync<TriggersDto>("api/v1/follow-lists/triggers"))!.Towers);

        Assert.Equal(_sourceA.Id, trigger.TowerId);
        var follower = Assert.Single(trigger.Followers);
        Assert.Equal((_here.Name, false, "notConfirmed", false),
            (follower.FamilyName, follower.OnSiteOnly, follower.Path, follower.InForce));
        Assert.Equal(real, trigger.LastSetOffAt!.Value, TimeSpan.FromSeconds(1));
        Assert.Contains("Nothing has been heard from it.", trigger.Concerns);
        Assert.NotNull(trigger.Model);
        // Who follows a tower is told to its own family and to River Sentry, not to the follower or a stranger.
        Assert.Empty((await _host.As(_owner).GetFromJsonAsync<TriggersDto>("api/v1/follow-lists/triggers"))!.Towers);
        var anonymous = await _host.Anonymous().GetAsync("api/v1/follow-lists/triggers");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        var directory = (await _host.As(_admin)
            .GetFromJsonAsync<FollowDirectoryDto>("api/v1/follow-lists/directory"))!.Towers;
        Assert.Equal([_here.Name], directory.Single(t => t.TowerId == _sourceA.Id).SetsOff!);
        Assert.Empty(directory.Single(t => t.TowerId == _sourceB.Id).SetsOff!);
    }

    // A change on site

    [Fact]
    public async Task A_change_on_site_is_shown_and_never_overwritten_until_a_person_decides()
    {
        await SaveAsync(_sourceA);
        await PollAsync(_follower);
        await PollAsync(_second);

        _follower.ChangeOnSite(Wire(_sourceB, _keyB));
        await PollAsync(_follower);

        var view = await ViewAsync();
        Assert.Equal("decide", view.State);
        var tower = view.Towers.Single(t => t.TowerId == _followerDevice.Id);
        Assert.Equal("decide", tower.State);
        Assert.Equal(_sourceB.Id, Assert.Single(tower.Holds!).TowerId);
        Assert.Equal(_sourceA.Id, Assert.Single(view.Followed).TowerId);

        // A later save on the platform still does not overwrite it.
        await SaveAsync(_sourceA);
        await PollAsync(_follower);
        Assert.Equal(Wire(_sourceB, _keyB).Node, Assert.Single(_follower.List).Node);
        Assert.Equal("decide", StateOf(await ViewAsync(), _followerDevice));
    }

    [Theory]
    [InlineData("platform", new[] { "A" })]
    [InlineData("tower", new[] { "B" })]
    [InlineData("combine", new[] { "A", "B" })]
    public async Task Each_decision_leaves_platform_and_towers_holding_what_was_chosen(string choice, string[] kept)
    {
        await SaveAsync(_sourceA);
        await PollAsync(_follower);
        await PollAsync(_second);
        _follower.ChangeOnSite(Wire(_sourceB, _keyB));
        await PollAsync(_follower);

        var view = await ViewAsync();
        await SavedAsync(await ResolveAsync(choice, view.Stamp,
            choice == "tower" ? _followerDevice.Id : null));
        await PollAsync(_follower);
        await PollAsync(_second);

        var after = await ViewAsync();
        var nodes = kept.Select(k => k == "A" ? Wire(_sourceA, _keyA).Node : Wire(_sourceB, _keyB).Node).Order();
        Assert.Equal(nodes, after.Followed.Select(f => (uint)f.Node).Order());
        Assert.Equal(nodes, _follower.List.Select(t => t.Node));
        Assert.Equal(nodes, _second.List.Select(t => t.Node));
        Assert.Equal("applied", after.State);
    }

    [Fact]
    public async Task A_decision_on_a_view_that_has_moved_on_is_refused()
    {
        await SaveAsync(_sourceA);
        await PollAsync(_follower);
        var view = await ViewAsync();
        _follower.ChangeOnSite(Wire(_sourceB, _keyB));
        await PollAsync(_follower);

        Assert.Equal(HttpStatusCode.Conflict, (await ResolveAsync("platform", view.Stamp)).StatusCode);
    }

    [Fact]
    public async Task A_followed_tower_the_platform_does_not_know_is_never_dropped_by_adopting_a_list()
    {
        await SaveAsync(_sourceA);
        await PollAsync(_follower);
        _follower.ChangeOnSite(new FollowedTower(0x1234, SimulatorKey.Create().PublicKey, "stranger"));
        await PollAsync(_follower);

        var view = await ViewAsync();
        Assert.Null(Assert.Single(view.Towers.Single(t => t.TowerId == _followerDevice.Id).Holds!).Name);
        var refused = await ResolveAsync("combine", view.Stamp);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("nothing was changed", await refused.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_phones_account_of_a_change_is_shown_as_changed_on_site_before_the_tower_reports()
    {
        await SaveAsync(_sourceA);
        await PollAsync(_follower);

        var response = await _host.As(_technician).PostAsJsonAsync("api/v1/follow-lists/field-report",
            new FollowFieldReportDto(_follower.Node, DateTime.UtcNow.AddSeconds(5),
                [new FollowEntryRefDto(Wire(_sourceB, _keyB).Node, Convert.ToHexStringLower(_keyB.KeyId))]));
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

        var view = await ViewAsync();
        var tower = view.Towers.Single(t => t.TowerId == _followerDevice.Id);
        Assert.Equal("decide", tower.State);
        Assert.False(tower.Signed);
        Assert.Equal(_sourceB.Id, Assert.Single(tower.Holds!).TowerId);
        // Nothing is sent to it while nobody has decided.
        Assert.DoesNotContain((await CollectAsync(_technician)).Lists, l => l.Node == _follower.Node);
    }

    [Fact]
    public async Task A_list_set_on_site_before_the_platform_had_one_can_be_adopted()
    {
        _follower.ChangeOnSite(Wire(_sourceA, _keyA));
        await PollAsync(_follower, 1);

        var view = await ViewAsync();
        Assert.Equal("decide", view.State);
        await SavedAsync(await ResolveAsync("tower", view.Stamp, _followerDevice.Id));

        var after = await ViewAsync();
        Assert.Equal(_sourceA.Id, Assert.Single(after.Followed).TowerId);
        Assert.Equal("applied", StateOf(after, _followerDevice));
    }

    [Fact]
    public async Task Emptying_the_list_reaches_the_towers()
    {
        await SaveAsync(_sourceA);
        await PollAsync(_follower);
        await SaveAsync();
        await PollAsync(_follower);

        Assert.Empty(_follower.List);
        Assert.Equal("applied", StateOf(await ViewAsync(), _followerDevice));
    }
}
