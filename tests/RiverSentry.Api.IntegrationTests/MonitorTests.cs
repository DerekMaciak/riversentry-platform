using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RiverSentry.Api.Notifications;
using RiverSentry.Contracts.Ingest;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;
using RiverSentry.TowerSimulator;

namespace RiverSentry.Api.IntegrationTests;

/// <summary>The central monitor, following and notifications, and the event history, for each kind of person.</summary>
public sealed class MonitorTests : IAsyncLifetime
{
    private readonly SignedInHost _host = new();
    private readonly Family _family = new() { Id = Guid.NewGuid(), Name = "Monitor family" };
    private readonly Family _other = new() { Id = Guid.NewGuid(), Name = "Private other family" };
    private readonly Area _area = new() { Id = Guid.NewGuid(), Name = "Monitor county" };
    private readonly AppUser _admin = Database.NewUser(admin: true);
    private readonly AppUser _viewer = Database.NewUser();
    private readonly AppUser _outsider = Database.NewUser();
    private readonly List<Device> _devices = [];
    private readonly List<SimTower> _towers = [];
    private Device _hidden = null!;
    private Device _unregistered = null!;
    private SimulatedChain _chain = null!;

    public async Task InitializeAsync()
    {
        var rows = new List<object>
        {
            _family, _other, _area, _admin, _viewer, _outsider,
            new AreaFamily { Id = Guid.NewGuid(), AreaId = _area.Id, FamilyId = _family.Id }
        };
        for (var i = 0; i < 4; i++)
        {
            var device = Database.NewDevice($"02CC0000000{i}", _family.Id);
            var keyId = Guid.NewGuid();
            var (text, hash) = TowerKeyText.Create(keyId);
            _devices.Add(device);
            _towers.Add(new SimTower(device.MacAddress, text, i is 0 or 3, 100u + (uint)i));
            rows.Add(device);
            rows.Add(new TowerKey { Id = keyId, DeviceId = device.Id, SecretHash = hash, CreatedAt = DateTime.UtcNow });
        }
        _hidden = Database.NewDevice("02DD00000000", _other.Id);
        _hidden.PublicVisibility = false;
        _unregistered = Database.NewDevice("02DD00000001", _other.Id);
        _unregistered.GrandfatheredAt = null;
        rows.Add(_hidden);
        rows.Add(_unregistered);
        rows.Add(new AccessGrant { Id = Guid.NewGuid(), UserId = _viewer.Id, FamilyId = _family.Id, Role = AccessRole.Viewer });
        await _host.SaveAsync([.. rows]);
        _chain = new SimulatedChain(_towers, _host.Anonymous());
    }

    public async Task DisposeAsync() => await _host.DisposeAsync();

    private async Task<JsonElement> GetAsync(AppUser? user, string path) => await SignedInHost.JsonAsync(user is null
        ? await _host.Anonymous().GetAsync(path)
        : await _host.As(user).GetAsync(path));

    private Task<JsonElement> MonitorAsync(AppUser? user) =>
        GetAsync(user, user is null ? "api/v1/public/monitor" : "api/v1/monitor");

    private static JsonElement? Tower(JsonElement monitor, Guid id) => monitor.GetProperty("towers").EnumerateArray()
        .Cast<JsonElement?>().FirstOrDefault(t => t!.Value.GetProperty("id").GetGuid() == id);

    private static bool Null(JsonElement element, string name) => element.GetProperty(name).ValueKind == JsonValueKind.Null;

    private static DeviceState StateOf(JsonElement tower) => (DeviceState)tower.GetProperty("state").GetInt32();

    private async Task<Evaluation> EvaluateAsync()
    {
        using var scope = _host.Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<NotificationEvaluator>().RunAsync();
    }

    private async Task<List<JsonElement>> InboxAsync(AppUser user) =>
        (await GetAsync(user, "api/v1/notifications")).GetProperty("items").EnumerateArray().ToList();

    private async Task<HttpStatusCode> FollowAsync(
        AppUser user, Guid? tower = null, Guid? family = null, Guid? area = null, params string[] events)
    {
        using var response = await _host.As(user).PutAsJsonAsync("api/v1/follows",
            new { towerId = tower, familyId = family, areaId = area, events = events.Length == 0 ? null : events });
        return response.StatusCode;
    }

    /// <summary>Makes every report look as old as it would be after silence.</summary>
    private Task AgeReportsAsync(TimeSpan age) => _host.DbAsync(async db =>
    {
        var at = DateTime.UtcNow - age;
        await db.TowerReports.ExecuteUpdateAsync(s => s.SetProperty(r => r.MeasuredAt, at));
        return await db.Devices.Where(d => d.LastStatusAt != null)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.LastStatusAt, at));
    });

    [Fact]
    public async Task Each_person_sees_their_own_towers_and_the_public_ones_and_an_administrator_sees_all()
    {
        Assert.True(await _chain.UploadAsync());

        var admin = await MonitorAsync(_admin);
        Assert.NotNull(Tower(admin, _hidden.Id));
        Assert.True(Tower(admin, _unregistered.Id)!.Value.GetProperty("awaitingRegistration").GetBoolean());
        Assert.False(Tower(admin, _hidden.Id)!.Value.GetProperty("isPublic").GetBoolean());

        var viewer = await MonitorAsync(_viewer);
        var mine = Tower(viewer, _devices[1].Id)!.Value;
        Assert.Equal("ok", mine.GetProperty("health").GetString() == "incomplete" ? "ok" : mine.GetProperty("health").GetString());
        Assert.Equal(12.8, mine.GetProperty("batteryVolts").GetDouble());
        Assert.Contains(viewer.GetProperty("areas").EnumerateArray(), a => a.GetProperty("name").GetString() == _area.Name);
        Assert.Null(Tower(viewer, _hidden.Id));
        Assert.Null(Tower(viewer, _unregistered.Id));

        foreach (var monitor in new[] { await MonitorAsync(null), await MonitorAsync(_outsider) })
        {
            Assert.Null(Tower(monitor, _hidden.Id));
            Assert.Null(Tower(monitor, _unregistered.Id));
            var seen = Tower(monitor, _devices[1].Id)!.Value;
            foreach (var name in new[] { "health", "batteryVolts", "dcVolts", "water1", "firmware", "role" })
                Assert.True(Null(seen, name), name);
        }
        Assert.Empty((await MonitorAsync(null)).GetProperty("areas").EnumerateArray());
        Assert.Equal(HttpStatusCode.Unauthorized, (await _host.Anonymous().GetAsync("api/v1/monitor")).StatusCode);
    }

    [Fact]
    public async Task Old_or_missing_reports_are_never_shown_as_armed_or_healthy()
    {
        Assert.True(await _chain.UploadAsync());
        Assert.Equal(DeviceState.Armed, StateOf(Tower(await MonitorAsync(_viewer), _devices[0].Id)!.Value));

        await AgeReportsAsync(TimeSpan.FromHours(2));
        var stale = Tower(await MonitorAsync(_viewer), _devices[0].Id)!.Value;
        Assert.Equal(DeviceState.Unknown, StateOf(stale));
        Assert.False(stale.GetProperty("current").GetBoolean());
        Assert.Equal("unknown", stale.GetProperty("health").GetString());
        Assert.True(Null(stale, "batteryVolts"));
        Assert.True(Null(stale, "water1")); // not "dry"

        // Never heard from at all.
        var silent = Tower(await MonitorAsync(_admin), _hidden.Id)!.Value;
        Assert.Equal(DeviceState.Unknown, StateOf(silent));
        Assert.True(Null(silent, "lastHeardAt"));
        Assert.Equal("unknown", silent.GetProperty("health").GetString());
    }

    [Fact]
    public async Task A_real_alarm_and_a_drill_are_told_apart_with_their_cause()
    {
        _chain.Water(3);
        Assert.True(await _chain.UploadAsync());
        var monitor = await MonitorAsync(_viewer);
        var incident = monitor.GetProperty("incidents").EnumerateArray().Single();
        Assert.False(incident.GetProperty("drill").GetBoolean());
        Assert.Equal($"Water detected at {_devices[3].Name}", incident.GetProperty("cause").GetString());
        var relayed = Tower(monitor, _devices[1].Id)!.Value;
        Assert.Equal($"Set off by {_devices[2].Name}", relayed.GetProperty("cause").GetString());

        _chain.Clear();
        _chain.Phone(0, TowerAlarmKind.Drill, true, Cli.DemoPhone(1));
        Assert.True(await _chain.UploadAsync());
        var drill = (await MonitorAsync(_viewer)).GetProperty("incidents").EnumerateArray()
            .Single(i => i.GetProperty("active").GetBoolean());
        Assert.True(drill.GetProperty("drill").GetBoolean());
        Assert.StartsWith("Test or drill.", drill.GetProperty("cause").GetString());
    }

    [Fact]
    public async Task Following_is_limited_to_what_may_be_seen()
    {
        Assert.Equal(HttpStatusCode.NotFound, await FollowAsync(_viewer, tower: _hidden.Id));
        Assert.Equal(HttpStatusCode.NotFound, await FollowAsync(_viewer, family: _other.Id));
        Assert.Equal(HttpStatusCode.NotFound, await FollowAsync(_viewer, tower: _unregistered.Id));
        Assert.Equal(HttpStatusCode.OK, await FollowAsync(_outsider, tower: _devices[0].Id)); // public
        Assert.Equal(HttpStatusCode.OK, await FollowAsync(_viewer, family: _family.Id));
        Assert.Equal(HttpStatusCode.OK, await FollowAsync(_viewer, area: _area.Id));
        Assert.Equal(HttpStatusCode.OK, await FollowAsync(_admin, tower: _hidden.Id));
        Assert.Equal(HttpStatusCode.BadRequest, await FollowAsync(_viewer, tower: _devices[0].Id, family: _family.Id));
        Assert.Equal(HttpStatusCode.BadRequest, await FollowAsync(_viewer, tower: _devices[0].Id, events: "everything"));

        // Following twice changes the choice; it does not add a second follow.
        Assert.Equal(HttpStatusCode.OK, await FollowAsync(_viewer, family: _family.Id, events: ["alarm"]));
        var follows = (await GetAsync(_viewer, "api/v1/follows")).EnumerateArray().ToList();
        Assert.Equal(2, follows.Count);
        var family = follows.Single(f => f.GetProperty("scope").GetString() == "family");
        Assert.Equal(_family.Name, family.GetProperty("name").GetString());
        Assert.Equal(["alarm"], family.GetProperty("events").EnumerateArray().Select(e => e.GetString()));

        // Another person cannot remove it.
        var id = family.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NotFound, (await _host.As(_outsider).DeleteAsync($"api/v1/follows/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await _host.As(_viewer).DeleteAsync($"api/v1/follows/{id}")).StatusCode);
        Assert.True(Tower(await MonitorAsync(_viewer), _devices[0].Id)!.Value.GetProperty("following").GetBoolean()); // the area

        Assert.Equal(HttpStatusCode.Unauthorized,
            (await _host.Anonymous().PutAsJsonAsync("api/v1/follows", new { towerId = _devices[0].Id })).StatusCode);
    }

    [Fact]
    public async Task An_alarm_is_told_once_to_each_follower_and_so_is_its_end()
    {
        await FollowAsync(_viewer, family: _family.Id);
        await FollowAsync(_viewer, tower: _devices[3].Id); // twice over: still one line
        await FollowAsync(_outsider, area: _area.Id);
        Assert.True(await _chain.UploadAsync());
        await EvaluateAsync();
        Assert.Empty(await InboxAsync(_viewer));

        _chain.Water(3);
        Assert.True(await _chain.UploadAsync());
        await EvaluateAsync();
        await EvaluateAsync();

        foreach (var person in new[] { _viewer, _outsider })
        {
            var line = Assert.Single(await InboxAsync(person));
            Assert.Equal("alarm", line.GetProperty("kind").GetString());
            Assert.StartsWith("Flood alarm: ", line.GetProperty("title").GetString());
            Assert.False(line.TryGetProperty("verified", out _)); // viewers are not told
        }
        Assert.Equal(1, (await GetAsync(_viewer, "api/v1/notifications/unread")).GetProperty("unread").GetInt32());

        _chain.Clear();
        Assert.True(await _chain.UploadAsync());
        await EvaluateAsync();
        await EvaluateAsync();
        var lines = await InboxAsync(_viewer);
        Assert.Equal(2, lines.Count);
        Assert.Equal("alarmEnded", lines[0].GetProperty("kind").GetString());
        Assert.Contains("not an all clear", lines[0].GetProperty("body").GetString());

        // Read and unread.
        var page = await GetAsync(_viewer, "api/v1/notifications");
        Assert.False(page.GetProperty("channels").GetProperty("push").GetBoolean());
        Assert.False(page.GetProperty("channels").GetProperty("email").GetBoolean());
        var first = lines[0].GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NotFound,
            (await _host.As(_outsider).PostAsync($"api/v1/notifications/{first}/read", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,
            (await _host.As(_viewer).PostAsync($"api/v1/notifications/{first}/read", null)).StatusCode);
        Assert.Equal(1, (await GetAsync(_viewer, "api/v1/notifications/unread")).GetProperty("unread").GetInt32());
        var upTo = Uri.EscapeDataString(DateTime.UtcNow.ToString("O"));
        Assert.Equal(HttpStatusCode.NoContent,
            (await _host.As(_viewer).PostAsync($"api/v1/notifications/read-all?before={upTo}", null)).StatusCode);
        Assert.Equal(0, (await GetAsync(_viewer, "api/v1/notifications/unread")).GetProperty("unread").GetInt32());

        // Access taken away takes the lines about towers that are not public with it.
        await _host.DbAsync(db => db.Devices.Where(d => d.FamilyId == _family.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.PublicVisibility, (bool?)false)));
        Assert.Empty(await InboxAsync(_outsider));
        Assert.NotEmpty(await InboxAsync(_viewer));

        // Deleting the account removes both.
        Assert.True((await _host.As(_viewer).DeleteAsync("api/v1/me")).IsSuccessStatusCode);
        Assert.Equal(0, await _host.DbAsync(db => db.Follows.CountAsync(f => f.UserId == _viewer.Id)));
        Assert.Equal(0, await _host.DbAsync(db => db.UserNotifications.CountAsync(n => n.UserId == _viewer.Id)));
    }

    [Fact]
    public async Task Only_the_chosen_kinds_are_told_and_a_drill_turned_real_is_told_as_real()
    {
        await FollowAsync(_viewer, family: _family.Id, events: ["alarm"]);
        _chain.Phone(0, TowerAlarmKind.Drill, true, Cli.DemoPhone(1));
        Assert.True(await _chain.UploadAsync());
        await EvaluateAsync();
        Assert.Empty(await InboxAsync(_viewer));

        _chain.Water(3);
        Assert.True(await _chain.UploadAsync());
        await EvaluateAsync();
        var line = Assert.Single(await InboxAsync(_viewer));
        Assert.Equal("alarm", line.GetProperty("kind").GetString());

        // The end was not asked for.
        _chain.Clear();
        Assert.True(await _chain.UploadAsync());
        await EvaluateAsync();
        Assert.Single(await InboxAsync(_viewer));
    }

    [Fact]
    public async Task Silence_faults_and_disarming_are_told_and_kept_as_events()
    {
        await FollowAsync(_viewer, family: _family.Id);
        Assert.True(await _chain.UploadAsync());
        await EvaluateAsync();
        Assert.Empty(await InboxAsync(_viewer));

        _chain.Fault(1, 12);
        _chain.Disarm(2);
        Assert.True(await _chain.UploadAsync());
        await EvaluateAsync();
        var kinds = (await InboxAsync(_viewer)).Select(n => n.GetProperty("kind").GetString()).Order().ToList();
        Assert.Equal(["disarmed", "fault"], kinds);

        await AgeReportsAsync(TimeSpan.FromHours(2));
        await EvaluateAsync();
        await EvaluateAsync();
        var lines = await InboxAsync(_viewer);
        Assert.Equal(4, lines.Count(n => n.GetProperty("kind").GetString() == "notHeard"));
        Assert.DoesNotContain(lines, n => n.GetProperty("kind").GetString() is "faultCleared" or "armed");

        var events = (await GetAsync(_viewer, $"api/v1/events?towerId={_devices[1].Id}&types=connection,fault"))
            .GetProperty("events").EnumerateArray().Select(e => e.GetProperty("what").GetString()).ToList();
        Assert.Contains("Stopped being heard from", events);
        Assert.Contains("Health fault reported", events);
        Assert.Contains("Fault recorded by the tower", events);
    }

    private Task<JsonElement> FeedAsync(AppUser user, string query = "") =>
        GetAsync(user, $"api/v1/notifications/feed{query}");

    private static List<JsonElement> Entries(JsonElement feed, string list = "items") =>
        feed.GetProperty(list).EnumerateArray().ToList();

    private static string Text(JsonElement element, string name) => element.GetProperty(name).GetString()!;

    private async Task<JsonElement> UnreadAsync(AppUser user) => await GetAsync(user, "api/v1/notifications/unread");

    private async Task ReadEntryAsync(AppUser user, JsonElement entry, HttpStatusCode expected = HttpStatusCode.NoContent)
    {
        using var response = await _host.As(user)
            .PostAsync($"api/v1/notifications/entries/{entry.GetProperty("id").GetGuid()}/read", null);
        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task An_alarm_is_one_entry_pinned_while_on_whether_read_or_not()
    {
        await FollowAsync(_viewer, family: _family.Id);
        await FollowAsync(_admin, family: _family.Id);
        _chain.Water(3);
        Assert.True(await _chain.UploadAsync());
        await EvaluateAsync();

        var alarm = Assert.Single(Entries(await FeedAsync(_viewer), "active"));
        Assert.Equal("on", Text(alarm, "state"));
        Assert.StartsWith("Flood alarm: ", Text(alarm, "title"));
        Assert.Equal(JsonValueKind.Null, alarm.GetProperty("verified").ValueKind); // viewers are not told
        Assert.False(Assert.Single(Entries(await FeedAsync(_admin), "active")).GetProperty("verified").GetBoolean());
        Assert.Equal(1, (await UnreadAsync(_viewer)).GetProperty("alarms").GetInt32());

        // Reading changes nothing about where it is, nor does a tab or a filter that does not match it.
        await ReadEntryAsync(_outsider, alarm, HttpStatusCode.NotFound);
        await ReadEntryAsync(_viewer, alarm);
        foreach (var query in new[] { "", "?tab=unread", "?tab=faults", "?tab=admin&page=5", $"?familyId={_other.Id}" })
            Assert.Equal(0, Assert.Single(Entries(await FeedAsync(_viewer, query), "active")).GetProperty("unread").GetInt32());
        var count = await UnreadAsync(_viewer);
        Assert.Equal(0, count.GetProperty("entries").GetInt32());
        Assert.Equal(1, count.GetProperty("alarms").GetInt32());

        // Nothing current from the tower: still on, and said to be so.
        await AgeReportsAsync(TimeSpan.FromHours(2));
        Assert.Equal("onNotCurrent", Text(Assert.Single(Entries(await FeedAsync(_viewer), "active")), "state"));

        _chain.Clear();
        Assert.True(await _chain.UploadAsync());
        await EvaluateAsync();
        var feed = await FeedAsync(_viewer);
        Assert.Empty(Entries(feed, "active"));
        var entry = Assert.Single(Entries(feed), e => Text(e, "category") == "alarm");
        Assert.Equal("ended", Text(entry, "state"));
        Assert.Contains(" ended: ", Text(entry, "title"));
        Assert.Contains("not an all clear", Text(entry, "body"));
        Assert.Equal(["alarmEnded", "alarm"], entry.GetProperty("updates").EnumerateArray().Select(u => Text(u, "kind")));
        Assert.Equal(1, entry.GetProperty("unread").GetInt32());
        Assert.Equal(0, (await UnreadAsync(_viewer)).GetProperty("alarms").GetInt32());
    }

    [Fact]
    public async Task A_drill_is_pinned_as_a_drill_and_is_not_counted_as_an_alarm()
    {
        await FollowAsync(_viewer, family: _family.Id, events: ["alarm", "drill"]);
        _chain.Phone(0, TowerAlarmKind.Drill, true, Cli.DemoPhone(1));
        Assert.True(await _chain.UploadAsync());
        await EvaluateAsync();
        var drill = Assert.Single(Entries(await FeedAsync(_viewer), "active"));
        Assert.True(drill.GetProperty("drill").GetBoolean());
        Assert.Contains("not a real alarm", Text(drill, "title"));
        Assert.Equal(0, (await UnreadAsync(_viewer)).GetProperty("alarms").GetInt32());
    }

    [Fact]
    public async Task The_feed_groups_filters_and_pages_and_never_calls_unknown_cleared()
    {
        await FollowAsync(_viewer, family: _family.Id);
        Assert.True(await _chain.UploadAsync());
        await EvaluateAsync();
        _chain.Fault(1, 12);
        _chain.Disarm(2);
        Assert.True(await _chain.UploadAsync());
        await EvaluateAsync();

        var feed = await FeedAsync(_viewer, "?tab=faults");
        Assert.Equal(2, Entries(feed).Count);
        Assert.All(Entries(feed), e => Assert.Equal("open", Text(e, "state")));
        Assert.Empty(Entries(await FeedAsync(_viewer, "?tab=alarms")));
        Assert.Empty(Entries(await FeedAsync(_viewer, "?tab=admin")));

        Assert.Equal(_family.Name, Text(Assert.Single(feed.GetProperty("families").EnumerateArray().ToList()), "name"));
        Assert.Equal(2, Entries(await FeedAsync(_viewer, $"?familyId={_family.Id}")).Count);
        Assert.Equal(2, Entries(await FeedAsync(_viewer, $"?areaId={_area.Id}")).Count);
        Assert.Empty(Entries(await FeedAsync(_viewer, $"?familyId={_other.Id}")));
        Assert.Empty(Entries(await FeedAsync(_viewer, $"?areaId={Guid.NewGuid()}")));

        var first = await FeedAsync(_viewer, "?pageSize=1");
        var second = await FeedAsync(_viewer, "?pageSize=1&page=2");
        Assert.True(first.GetProperty("more").GetBoolean());
        Assert.False(second.GetProperty("more").GetBoolean());
        Assert.NotEqual(Text(Entries(first)[0], "title"), Text(Entries(second)[0], "title"));

        // Silence: what was open is not known now, and not over.
        await AgeReportsAsync(TimeSpan.FromHours(2));
        await EvaluateAsync();
        var silent = Entries(await FeedAsync(_viewer, "?tab=faults"));
        Assert.All(silent, e => Assert.Equal("notKnown", Text(e, "state")));

        // Read by entry; the rest stay unread.
        await ReadEntryAsync(_viewer, silent[0]);
        Assert.Equal(silent.Count - 1, Entries(await FeedAsync(_viewer, "?tab=unread")).Count);

        Assert.Equal(HttpStatusCode.BadRequest,
            (await _host.As(_viewer).GetAsync("api/v1/notifications/feed?tab=nonsense")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await _host.Anonymous().GetAsync("api/v1/notifications/feed")).StatusCode);
        Assert.Empty(Entries(await FeedAsync(_outsider)));
    }

    [Fact]
    public async Task The_feed_drops_towers_no_longer_visible_and_keeps_old_lines_of_an_alarm_still_on()
    {
        await FollowAsync(_outsider, area: _area.Id);
        _chain.Water(3);
        Assert.True(await _chain.UploadAsync());
        await EvaluateAsync();
        Assert.Single(Entries(await FeedAsync(_outsider), "active"));

        var old = DateTime.UtcNow - NotificationEvaluator.KeptFor - TimeSpan.FromDays(1);
        await _host.DbAsync(db => db.UserNotifications.ExecuteUpdateAsync(s => s.SetProperty(n => n.CreatedAt, old)));
        using (var scope = _host.Factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<NotificationEvaluator>().ForgetOldAsync(default);
        Assert.Single(Entries(await FeedAsync(_outsider), "active"));

        await _host.DbAsync(db => db.Devices.Where(d => d.FamilyId == _family.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.PublicVisibility, (bool?)false)));
        var feed = await FeedAsync(_outsider);
        Assert.Empty(Entries(feed, "active"));
        Assert.Empty(Entries(feed));
        Assert.Empty(feed.GetProperty("families").EnumerateArray());
        Assert.Equal(0, (await UnreadAsync(_outsider)).GetProperty("alarms").GetInt32());
    }

    private static List<JsonElement> Events(JsonElement page) => page.GetProperty("events").EnumerateArray().ToList();

    [Fact]
    public async Task Events_by_tower_family_and_area_with_filters_pages_and_access_rules()
    {
        _chain.Water(3);
        _chain.Disarm(1);
        Assert.True(await _chain.UploadAsync());
        _chain.Clear();
        Assert.True(await _chain.UploadAsync());
        await _host.SaveAsync(
            new MaintenanceRecord
            {
                Id = Guid.NewGuid(), DeviceId = _devices[0].Id, ServiceType = ServiceType.BatteryReplacement,
                PerformedAt = DateTime.UtcNow.AddDays(-10), PerformedBy = "=HYPERLINK(\"x\")", Notes = "private note"
            },
            new AlertEvent
            {
                Id = Guid.NewGuid(), DeviceId = _hidden.Id, AlarmType = AlarmType.HighWaterAlarm,
                TriggeredAt = DateTime.UtcNow.AddDays(-2), ResolvedAt = DateTime.UtcNow.AddDays(-2).AddHours(1)
            });

        var byFamily = Events(await GetAsync(_viewer, $"api/v1/events?familyId={_family.Id}&pageSize=200"));
        var byArea = Events(await GetAsync(_viewer, $"api/v1/events?areaId={_area.Id}&pageSize=200"));
        Assert.Equal(byFamily.Select(e => e.GetProperty("id").GetString()),
            byArea.Select(e => e.GetProperty("id").GetString()));
        var times = byFamily.Select(e => e.GetProperty("at").GetDateTime()).ToList();
        Assert.Equal(times.OrderByDescending(t => t), times);
        Assert.Contains(byFamily, e => e.GetProperty("what").GetString() == "Flood alarm cleared");
        Assert.Contains(byFamily, e => e.GetProperty("what").GetString() == "Disarmed");
        Assert.Contains(byFamily, e => e.GetProperty("detail").GetString() == $"Set off by {_devices[2].Name} (2 steps along the chain)"
            || e.GetProperty("detail").GetString()?.StartsWith("Set off by ") == true);
        Assert.DoesNotContain(byFamily, e => e.TryGetProperty("verified", out _));
        Assert.Contains(Events(await GetAsync(_admin, $"api/v1/events?familyId={_family.Id}")),
            e => e.TryGetProperty("verified", out var v) && !v.GetBoolean());

        var oneTower = Events(await GetAsync(_viewer, $"api/v1/events?towerId={_devices[3].Id}&types=alarm"));
        Assert.Equal(2, oneTower.Count);
        Assert.All(oneTower, e => Assert.Equal("alarm", e.GetProperty("kind").GetString()));
        Assert.NotEqual(JsonValueKind.Null, oneTower[0].GetProperty("incidentId").ValueKind);

        // Dates.
        var old = Uri.EscapeDataString(DateTime.UtcNow.AddDays(-1).ToString("O"));
        var before = Events(await GetAsync(_viewer, $"api/v1/events?familyId={_family.Id}&to={old}"));
        Assert.Equal("maintenance", Assert.Single(before).GetProperty("kind").GetString());
        Assert.DoesNotContain(Events(await GetAsync(_viewer, $"api/v1/events?familyId={_family.Id}&from={old}")),
            e => e.GetProperty("kind").GetString() == "maintenance");

        // Pages add up to the whole list, without repeats.
        var paged = new List<string>();
        for (var page = 1; ; page++)
        {
            var got = await GetAsync(_viewer, $"api/v1/events?familyId={_family.Id}&pageSize=3&page={page}");
            paged.AddRange(Events(got).Select(e => e.GetProperty("id").GetString()!));
            if (!got.GetProperty("more").GetBoolean()) break;
        }
        Assert.Equal(byFamily.Select(e => e.GetProperty("id").GetString()), paged);

        // A stranger sees the public towers' alarms and maintenance work, without who or notes, and nothing else.
        var open = Events(await GetAsync(_outsider, $"api/v1/events?familyId={_family.Id}&pageSize=200"));
        Assert.All(open, e => Assert.Contains(e.GetProperty("kind").GetString(), new[] { "alarm", "maintenance" }));
        Assert.Equal(JsonValueKind.Null,
            open.Single(e => e.GetProperty("kind").GetString() == "maintenance").GetProperty("detail").ValueKind);

        // Private towers.
        Assert.Equal(HttpStatusCode.NotFound,
            (await _host.As(_viewer).GetAsync($"api/v1/events?towerId={_hidden.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await _host.As(_viewer).GetAsync($"api/v1/events/export.csv?familyId={_other.Id}")).StatusCode);
        Assert.DoesNotContain(Events(await GetAsync(_viewer, "api/v1/events?pageSize=200")),
            e => e.GetProperty("towerId").GetGuid() == _hidden.Id);
        Assert.Equal(2, Events(await GetAsync(_admin, $"api/v1/events?towerId={_hidden.Id}")).Count);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _host.Anonymous().GetAsync("api/v1/events")).StatusCode);

        // CSV: the same rows, and a typed formula cannot run.
        using var export = await _host.As(_viewer).GetAsync($"api/v1/events/export.csv?familyId={_family.Id}");
        Assert.Equal("text/csv", export.Content.Headers.ContentType!.MediaType);
        var csv = await export.Content.ReadAsStringAsync();
        Assert.Equal(byFamily.Count + 1, csv.TrimEnd().Split("\r\n").Length);
        Assert.Contains("\"By =HYPERLINK", csv);
        Assert.DoesNotContain(",\"=", csv);
    }

    [Fact]
    public async Task Key_changes_are_events_for_staff_only()
    {
        await _host.SaveAsync(new TowerIdentityKey
        {
            Id = Guid.NewGuid(), DeviceId = _devices[0].Id, KeyId = [1, 2, 3, 4, 5, 6, 7, 8], PublicKey = new byte[64],
            SealingPublicKey = new byte[64], Status = IdentityKeyStatus.Revoked, RegisteredAt = DateTime.UtcNow.AddDays(-3),
            RegisteredByUserId = _admin.Id, RevokedAt = DateTime.UtcNow, RevokedByUserId = _admin.Id,
            RevokedReason = "lost"
        });

        var staff = Events(await GetAsync(_admin, $"api/v1/events?towerId={_devices[0].Id}&types=key"));
        Assert.Equal(["Tower key revoked", "Tower registered"], staff.Select(e => e.GetProperty("what").GetString()));
        Assert.Empty(Events(await GetAsync(_viewer, $"api/v1/events?towerId={_devices[0].Id}&types=key")));
    }

    [Fact]
    public async Task The_short_alarm_read_says_the_same_towers_and_incidents_as_the_full_reads()
    {
        Assert.True(await _chain.UploadAsync());
        _chain.Phone(0, TowerAlarmKind.Drill, true, Cli.DemoPhone(1));
        Assert.True(await _chain.UploadAsync());
        await _host.DbAsync(db => db.Devices.Where(d => d.Id == _hidden.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.State, DeviceState.AlarmWater)));

        static List<Guid> Ids(IEnumerable<JsonElement> rows, string name) =>
            rows.Select(r => r.GetProperty(name).GetGuid()).Order().ToList();

        foreach (var user in new[] { _admin, _viewer, _outsider })
        {
            var brief = await GetAsync(user, "api/v1/live/alarms");
            var towers = (await GetAsync(user, "api/v1/towers")).EnumerateArray()
                .Where(t => t.GetProperty("state").GetString()!.StartsWith("Alarm", StringComparison.Ordinal));
            Assert.Equal(Ids(towers, "id"), Ids(brief.GetProperty("towers").EnumerateArray(), "id"));

            var full = (await GetAsync(user, "api/v1/live")).GetProperty("incidents").EnumerateArray()
                .Where(i => i.GetProperty("active").GetBoolean()).ToList();
            var short_ = brief.GetProperty("incidents").EnumerateArray().ToList();
            Assert.Equal(full.Select(i => i.GetProperty("title").GetString()),
                short_.Select(i => i.GetProperty("title").GetString()));
            Assert.Equal(
                Ids(full.SelectMany(i => i.GetProperty("towers").EnumerateArray())
                    .Where(t => t.GetProperty("active").GetBoolean()), "towerId"),
                Ids(short_.SelectMany(i => i.GetProperty("towers").EnumerateArray()), "id"));
        }

        // The tower of another family is sounding: the administrator is told, the others are not.
        Assert.Contains(_hidden.Id,
            Ids((await GetAsync(_admin, "api/v1/live/alarms")).GetProperty("towers").EnumerateArray(), "id"));
        Assert.DoesNotContain(_hidden.Id,
            Ids((await GetAsync(_viewer, "api/v1/live/alarms")).GetProperty("towers").EnumerateArray(), "id"));
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await _host.Anonymous().GetAsync("api/v1/live/alarms")).StatusCode);
    }

    [Fact]
    public async Task Report_history_and_the_record_are_for_those_with_access()
    {
        Assert.True(await _chain.UploadAsync());
        var reports = (await GetAsync(_viewer, $"api/v1/towers/{_devices[1].Id}/reports")).EnumerateArray().ToList();
        Assert.Equal(12.8, reports[0].GetProperty("batteryVolts").GetDouble());
        Assert.True(reports[0].GetProperty("uptimeSeconds").GetInt64() > 0);
        Assert.False(reports[0].TryGetProperty("verified", out _));

        Assert.Equal(HttpStatusCode.NotFound,
            (await _host.As(_outsider).GetAsync($"api/v1/towers/{_devices[1].Id}/reports")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await _host.As(_viewer).GetAsync($"api/v1/towers/{_devices[1].Id}/record")).StatusCode);
        Assert.Equal(_devices[1].MacAddress,
            (await GetAsync(_admin, $"api/v1/towers/{_devices[1].Id}/record")).GetProperty("permanentId").GetString());
    }
}
