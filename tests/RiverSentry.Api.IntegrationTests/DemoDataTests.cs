using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RiverSentry.Api.Demo;
using RiverSentry.Api.Notifications;
using RiverSentry.Contracts.DTOs;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Contracts.Remote;
using RiverSentry.Domain;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;

namespace RiverSentry.Api.IntegrationTests;

/// <summary>
/// Demo data: only on a development system that switched it on, always labelled, never where the public or the
/// store app reads, and never touching a real tower.
/// </summary>
public sealed class DemoDataTests : IAsyncLifetime
{
    private readonly AppUser _admin = Database.NewUser(admin: true);
    private readonly AppUser _person = Database.NewUser();
    private readonly Family _realFamily = new() { Id = Guid.NewGuid(), Name = "Real family" };
    private Device _real = null!;
    private readonly RemoteKeys _keys = new();
    private readonly Outbox _outbox = new();
    private SignedInHost _host = null!;

    public async Task InitializeAsync()
    {
        _host = new SignedInHost(b =>
        {
            b.UseSetting(DemoGate.Setting, "true");
            // The buttons answer when they are done, however busy this machine is.
            b.UseSetting("Demo:AnswerWithinMilliseconds", "120000");
            // Everything that could send something out is switched on, so that a refusal is the demo's own.
            b.UseSetting("RemoteCommands:CommandKey", _keys.CommandKey);
            b.UseSetting("RemoteCommands:CommandCertificate", Convert.ToHexString(_keys.CommandCertificate));
            b.UseSetting("RemoteCommands:Owner", _admin.Id.ToString());
            b.UseSetting("RemoteCommands:RootPublicKeys:0", Convert.ToHexString(_keys.Root.PublicKey));
            b.ConfigureTestServices(services => services.AddSingleton<INotificationChannel>(_outbox));
        });
        await SeedAsync(_host);
    }

    public async Task DisposeAsync() => await _host.DisposeAsync();

    private async Task SeedAsync(SignedInHost host)
    {
        _real = Database.NewDevice("02AA00000001", _realFamily.Id);
        _real.State = DeviceState.AlarmWater;
        _real.LastStatusAt = DateTime.UtcNow;
        await host.SaveAsync(_admin, _person, _realFamily, _real);
    }

    private HttpClient Admin => _host.As(_admin);

    private async Task LoadAsync() =>
        Assert.Equal(HttpStatusCode.NoContent, (await Admin.PostAsync("api/v1/admin/demo/load", null)).StatusCode);

    private async Task FloodAsync(double frontKm)
    {
        using var scope = _host.Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<DemoService>().FloodAsync(frontKm, 1, default);
    }

    private Task<List<string>> SoundingFamiliesAsync() => _host.DbAsync(db => db.Incidents
        .Join(db.Families, i => i.ScopeId, f => f.Id, (_, f) => f.Name).OrderBy(n => n).ToListAsync());

    private Task<(int Devices, int Families, int Areas, int Keys, int Reports, int Follows, int Incidents)> CountAsync() =>
        _host.DbAsync(async db => (await db.Devices.CountAsync(), await db.Families.CountAsync(),
            await db.Areas.CountAsync(), await db.TowerIdentityKeys.CountAsync(), await db.TowerReports.CountAsync(),
            await db.FollowEntries.CountAsync(), await db.Incidents.CountAsync()));

    [Theory]
    [InlineData(null, "Testing", true)]
    [InlineData(null, "Development", true)]
    [InlineData(null, "Production", false)]
    [InlineData(null, "Staging", false)]
    [InlineData("riversentry-api-dev", "Production", true)]
    [InlineData("riversentry-api", "Production", false)]
    // The production site cannot be talked into it by its environment name.
    [InlineData("riversentry-api", "Development", false)]
    public void Only_a_development_system_counts(string? site, string environment, bool expected) =>
        Assert.Equal(expected, DemoGate.IsDevelopmentSystem(site, new Env(environment)));

    private sealed class Outbox : INotificationChannel
    {
        public List<UserNotification> Sent { get; } = [];
        public string Key => "push";
        public Task SendAsync(AppUser user, UserNotification notification, CancellationToken ct)
        {
            Sent.Add(notification);
            return Task.CompletedTask;
        }
    }

    private sealed class Env(string name) : Microsoft.Extensions.Hosting.IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "";
        public string ContentRootPath { get; set; } = "";
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = null!;
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("false", null)]
    [InlineData("true", "riversentry-api")]
    public async Task Where_it_is_not_allowed_every_button_refuses_and_nothing_is_written(string? setting, string? site)
    {
        await using var host = new SignedInHost(b =>
        {
            if (setting is not null) b.UseSetting(DemoGate.Setting, setting);
            if (site is not null) b.UseSetting("WEBSITE_SITE_NAME", site);
        });
        var admin = Database.NewUser(admin: true);
        await host.SaveAsync(admin);
        var seeded = await host.DbAsync(db => db.Devices.CountAsync());
        var client = host.As(admin);

        foreach (var response in new[]
                 {
                     await client.PostAsync("api/v1/admin/demo/load", null),
                     await client.PostAsync("api/v1/admin/demo/flood", null),
                     await client.DeleteAsync("api/v1/admin/demo/flood"),
                     await client.DeleteAsync("api/v1/admin/demo")
                 })
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

        Assert.False((await client.GetFromJsonAsync<DemoStatusDto>("api/v1/demo"))!.Enabled);
        Assert.Equal(seeded, await host.DbAsync(db => db.Devices.CountAsync()));
    }

    [Fact]
    public async Task Only_an_administrator_may_use_the_buttons()
    {
        var before = await CountAsync();
        Assert.Equal(HttpStatusCode.Forbidden,
            (await _host.As(_person).PostAsync("api/v1/admin/demo/load", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await _host.Anonymous().PostAsync("api/v1/admin/demo/load", null)).StatusCode);
        Assert.Equal(before, await CountAsync());
    }

    [Fact]
    public async Task Loading_twice_gives_the_same_labelled_data()
    {
        await LoadAsync();
        var first = await CountAsync();
        await LoadAsync();
        Assert.Equal(first, await CountAsync());

        var status = (await Admin.GetFromJsonAsync<DemoStatusDto>("api/v1/demo"))!;
        Assert.Equal((20, 600, 60), (status.Families, status.Towers, status.Guards));

        var demo = await _host.DbAsync(db => db.Devices.AsNoTracking().Include(d => d.ProductType)
            .Where(d => d.Id != _real.Id).ToListAsync());
        demo = demo.Where(d => DemoData.IsDemo(d.Id)).ToList();
        Assert.All(demo, d =>
        {
            Assert.True(DemoData.IsDemo(d.Id));
            Assert.True(d.IsSimulated);
            Assert.False(d.PublicVisibility);
            Assert.StartsWith(DemoData.NamePrefix, d.Name);
            Assert.StartsWith("02DE70", d.MacAddress);
        });
        var sizes = demo.Where(d => d.ProductType.Code != DemoData.RiverGuardType)
            .GroupBy(d => d.FamilyId).Select(g => g.Count()).OrderBy(n => n).ToList();
        Assert.Equal(Enumerable.Repeat(5, 8).Concat(Enumerable.Repeat(20, 7)).Concat([60, 60, 60, 60, 180]), sizes);
        Assert.All(demo.Where(d => d.ProductType.Code == DemoData.RiverGuardType),
            d => Assert.Equal((0d, 0d), (d.Latitude, d.Longitude)));
    }

    [Fact]
    public async Task A_slow_load_is_answered_at_once_followed_to_its_end_and_safe_to_press_again()
    {
        await using var host = new SignedInHost(b =>
        {
            b.UseSetting(DemoGate.Setting, "true");
            b.UseSetting("Demo:AnswerWithinMilliseconds", "0");
        });
        var admin = Database.NewUser(admin: true);
        await host.SaveAsync(admin);
        var client = host.As(admin);
        Assert.Equal(HttpStatusCode.NoContent, (await client.GetAsync("api/v1/admin/demo")).StatusCode);

        DemoJobDto first = null!;
        // Another writer holds the families, so the load cannot finish while this looks at it.
        await host.DbAsync(async db =>
        {
            await using var hold = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlRawAsync("SELECT TOP (0) 1 FROM Families WITH (TABLOCKX, HOLDLOCK)");

            var answer = await client.PostAsync("api/v1/admin/demo/load", null);
            Assert.Equal(HttpStatusCode.Accepted, answer.StatusCode);
            first = (await answer.Content.ReadFromJsonAsync<DemoJobDto>())!;
            Assert.Equal((DemoJobDto.Load, DemoJobDto.Working), (first.Kind, first.State));

            // Pressed again: the same load, not a second one.
            var again = await client.PostAsync("api/v1/admin/demo/load", null);
            Assert.Equal(HttpStatusCode.Accepted, again.StatusCode);
            Assert.Equal(first.Id, (await again.Content.ReadFromJsonAsync<DemoJobDto>())!.Id);

            // Nothing else is started on top of it.
            foreach (var other in new[]
                     {
                         await client.DeleteAsync("api/v1/admin/demo"),
                         await client.PostAsync("api/v1/admin/demo/flood", null),
                         await client.DeleteAsync("api/v1/admin/demo/flood")
                     })
            {
                Assert.Equal(HttpStatusCode.Conflict, other.StatusCode);
                Assert.Contains("still loading", await other.Content.ReadAsStringAsync());
            }
            Assert.Equal(DemoJobDto.Working, (await client.GetFromJsonAsync<DemoJobDto>("api/v1/admin/demo"))!.State);
            await hold.RollbackAsync();
            return 0;
        });

        var end = await EndOfAsync(client, first.Id);
        Assert.Equal((DemoJobDto.Done, (string?)null), (end.State, end.Error));
        var status = (await client.GetFromJsonAsync<DemoStatusDto>("api/v1/demo"))!;
        Assert.Equal((600, 60), (status.Towers, status.Guards));

        // Written after the request was answered, and still that person's doing.
        var id = admin.Id.ToString();
        var tower = DemoPlan.Towers[0].Id.ToString();
        var entry = await host.DbAsync(db => db.AuditEntries.AsNoTracking()
            .SingleAsync(a => a.EntityKey == tower && a.Action == "Created" && a.EntityType == nameof(Device)));
        Assert.Equal((ActorType.User, id, "POST /api/v1/admin/demo/load"), (entry.ActorType, entry.ActorId, entry.Source));

        // Removal is followed the same way.
        var removal = await client.DeleteAsync("api/v1/admin/demo");
        Assert.Equal(HttpStatusCode.Accepted, removal.StatusCode);
        var removed = await EndOfAsync(client, (await removal.Content.ReadFromJsonAsync<DemoJobDto>())!.Id);
        Assert.Equal((DemoJobDto.Remove, DemoJobDto.Done), (removed.Kind, removed.State));
        Assert.False((await client.GetFromJsonAsync<DemoStatusDto>("api/v1/demo"))!.Loaded);
    }

    private static async Task<DemoJobDto> EndOfAsync(HttpClient client, Guid job)
    {
        var until = DateTime.UtcNow.AddMinutes(3);
        while (true)
        {
            var now = (await client.GetFromJsonAsync<DemoJobDto>("api/v1/admin/demo"))!;
            Assert.Equal(job, now.Id);
            if (!now.Running) return now;
            Assert.True(DateTime.UtcNow < until, $"Still {now.Stage} after {now.Seconds}s.");
            await Task.Delay(200);
        }
    }

    [Fact]
    public async Task Demo_towers_are_not_on_anything_the_public_reads_even_if_marked_visible()
    {
        await LoadAsync();
        await _host.DbAsync(async db =>
        {
            foreach (var d in await db.Devices.Where(d => d.IsSimulated).Take(3).ToListAsync()) d.PublicVisibility = true;
            return await db.SaveChangesAsync();
        });
        await FloodAsync(DemoPlan.LastKm);
        var anonymous = _host.Anonymous();

        var devices = (await anonymous.GetFromJsonAsync<List<DeviceDto>>("api/devices"))!;
        Assert.Contains(devices, d => d.Id == _real.Id);
        Assert.DoesNotContain(devices, d => DemoData.IsDemo(d.Id));
        foreach (var url in new[] { "api/devices", "api/alerts/active", "api/devices/families", "api/v1/public/monitor", "api/v1/public/live" })
        {
            var response = await anonymous.GetAsync(url);
            if (response.StatusCode == HttpStatusCode.NotFound) continue;
            Assert.DoesNotContain("Demo ", await response.Content.ReadAsStringAsync());
        }
    }

    [Fact]
    public async Task A_licensed_client_granted_demo_families_and_areas_gets_nothing_of_the_demo()
    {
        await LoadAsync();
        var made = await SignedInHost.JsonAsync(await Admin.PostAsJsonAsync("api/v1/api-clients", new
        {
            name = "Customer",
            scopes = new[] { "status", "health", "alarms" },
            familyIds = new[] { _realFamily.Id, DemoPlan.Families[0].Id },
            areaIds = new[] { DemoPlan.Areas[0].Id },
            requestsPerMinute = 600
        }));
        var client = _host.Anonymous();
        client.DefaultRequestHeaders.Authorization = new("ApiKey", made.GetProperty("key").GetString()!);
        await FloodAsync(DemoPlan.LastKm);
        // A demo tower marked public, and no longer marked simulated, is still a demo tower.
        var marked = DemoPlan.Towers.First(t => t.Family == 1).Id;
        await _host.DbAsync(async db =>
        {
            var d = await db.Devices.SingleAsync(x => x.Id == marked);
            (d.PublicVisibility, d.IsSimulated) = (true, false);
            return await db.SaveChangesAsync();
        });

        foreach (var url in new[] { "me", "towers", "events?limit=1000" })
        {
            var response = await client.GetAsync("api/licensed/v1/" + url);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var text = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain("Demo ", text);
            Assert.DoesNotContain(DemoData.IdPrefix, text);
        }
        // The same key does see the real tower, so the empty answers are not a key that sees nothing.
        Assert.Contains(_real.Id.ToString(), await client.GetStringAsync("api/licensed/v1/towers"));
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.GetAsync($"api/licensed/v1/towers/{marked}")).StatusCode);
    }

    [Fact]
    public async Task A_demo_alarm_is_in_the_inbox_as_a_simulation_and_is_never_sent()
    {
        await LoadAsync();
        // Every demo family, so that the ones with a made-up fault or a disarmed tower are followed too.
        foreach (var family in DemoPlan.Families.Select(f => f.Id).Append(_realFamily.Id))
            Assert.True((await Admin.PutAsJsonAsync("api/v1/follows", new { familyId = family, events = new[] { "alarm", "fault", "disarmed", "connection" } }))
                .IsSuccessStatusCode);
        await FloodAsync(DemoPlan.LastKm);
        await _host.SaveAsync(new AlertEvent
        {
            Id = Guid.NewGuid(), DeviceId = _real.Id, AlarmType = AlarmType.HighWaterAlarm, TriggeredAt = DateTime.UtcNow
        });

        using (var scope = _host.Factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<NotificationEvaluator>().RunAsync();

        var inbox = await _host.DbAsync(db => db.UserNotifications.AsNoTracking().ToListAsync());
        var demo = inbox.Where(n => DemoData.IsDemo(n.DeviceId)).ToList();
        Assert.NotEmpty(demo);
        // Fault and state lines as much as alarms: none may read as news of a real tower.
        Assert.Contains(demo, n => n.Kind is not (NotificationKind.Alarm or NotificationKind.AlarmEnded));
        Assert.All(demo, n => Assert.StartsWith(DemoData.SimulationPrefix, n.Title));
        // The real tower's alarm goes out, so the channel works; nothing of the demo does.
        Assert.Contains(_outbox.Sent, n => n.DeviceId == _real.Id);
        Assert.DoesNotContain(_outbox.Sent, n => DemoData.IsDemo(n.DeviceId));
        Assert.DoesNotContain(_outbox.Sent, n => (n.Title + n.Body).Contains(DemoData.NamePrefix));
    }

    [Theory]
    [InlineData("alarmOff")]
    [InlineData("permanent")]
    [InlineData("disable")]
    [InlineData("enable")]
    public async Task A_remote_command_for_a_demo_tower_or_family_is_refused_and_not_kept(string action)
    {
        await LoadAsync();
        await FloodAsync(DemoPlan.LastKm);
        var tower = DemoPlan.Towers.First(t => t.Family == 1 && t.AtWater);
        var family = DemoPlan.Families[0];

        foreach (var request in new[]
                 {
                     new RemoteRequestDto(action, tower.Id, null, 1, 2, "Trying a demo tower", tower.Name),
                     new RemoteRequestDto(action, null, family.Id, 1, 2, "Trying a demo family", family.Name)
                 })
        {
            var response = await Admin.PostAsJsonAsync("api/v1/remote/commands", request);
            Assert.False(response.IsSuccessStatusCode);
            Assert.Contains("Demo towers take no commands", await response.Content.ReadAsStringAsync());
        }
        Assert.Equal(0, await _host.DbAsync(db => db.RemoteCommands.CountAsync()));
    }

    // The first step can take many seconds to write: the website must offer "Stop flood" all that time.
    [Fact]
    public async Task A_flood_is_reported_as_playing_as_soon_as_play_is_answered()
    {
        await LoadAsync();
        (await Admin.PostAsync("api/v1/admin/demo/flood", null)).EnsureSuccessStatusCode();
        Assert.True((await Admin.GetFromJsonAsync<DemoStatusDto>("api/v1/demo"))!.Playing);

        (await Admin.DeleteAsync("api/v1/admin/demo/flood")).EnsureSuccessStatusCode();
        Assert.False((await Admin.GetFromJsonAsync<DemoStatusDto>("api/v1/demo"))!.Playing);
    }

    [Fact]
    public async Task The_flood_follows_the_trigger_links_and_is_not_passed_on()
    {
        await LoadAsync();
        // Family 2 follows a tower of family 11, which only hears of the flood from family 1.
        await _host.DbAsync(async db =>
        {
            var source = DemoPlan.Towers.First(t => t.Family == 11 && t.AtWater);
            var key = await db.TowerIdentityKeys.SingleAsync(k => k.DeviceId == source.Id);
            var family = DemoPlan.Families[1].Id;
            db.FollowLists.Add(new FollowList { FamilyId = family, ListVersion = 1, UpdatedAt = DateTime.UtcNow, UpdatedByUserId = _admin.Id });
            db.FollowEntries.Add(new FollowEntry
            {
                Id = Guid.NewGuid(), FamilyId = family, SourceDeviceId = source.Id,
                Node = Contracts.Ingest.TowerNodeId.FromMac(source.Mac)!.Value, PublicKey = key.PublicKey,
                KeyId = key.KeyId, Name = source.Name, Label = "Demo", AddedAt = DateTime.UtcNow,
                AddedByUserId = _admin.Id
            });
            return await db.SaveChangesAsync();
        });

        // Only the head of the forks: Amber Heron and Dusty Comet are wet, and Kettle Moon follows both.
        await FloodAsync(-15.5);

        Assert.Equal(["Demo Amber Heron", "Demo Dusty Comet", "Demo Kettle Moon"], await SoundingFamiliesAsync());
        var kettle = await _host.DbAsync(db => db.IncidentTowers
            .Where(p => p.Incident.ScopeId == DemoPlan.Families[10].Id).ToListAsync());
        Assert.NotEmpty(kettle);
        Assert.All(kettle, p => Assert.Equal((byte)Contracts.Ingest.TowerCause.Relay, p.Cause));

        var live = (await Admin.GetFromJsonAsync<LiveDto>("api/v1/live"))!;
        Assert.All(live.Incidents.Where(i => i.Towers.All(t => DemoData.IsDemo(t.TowerId))),
            i => Assert.StartsWith(DemoData.SimulationPrefix, i.Title));
    }

    [Fact]
    public async Task A_flood_leaves_real_towers_alone_and_sends_nothing()
    {
        await LoadAsync();
        var before = await _host.DbAsync(db => db.Devices.AsNoTracking().SingleAsync(d => d.Id == _real.Id));

        await FloodAsync(DemoPlan.LastKm);

        var after = await _host.DbAsync(db => db.Devices.AsNoTracking().SingleAsync(d => d.Id == _real.Id));
        Assert.Equal((before.State, before.LastStatusAt, before.FamilyId), (after.State, after.LastStatusAt, after.FamilyId));
        Assert.Equal(20, (await SoundingFamiliesAsync()).Count);
        Assert.Equal(0, await _host.DbAsync(db => db.LicensedEvents.CountAsync()));
        Assert.Equal(0, await _host.DbAsync(db => db.WebhookDeliveries.CountAsync()));
        Assert.Equal(0, await _host.DbAsync(db => db.AlertEvents.CountAsync()));

        // Guards sound with their family and are never a source.
        var guards = DemoPlan.Towers.Where(t => t.Guard).Select(t => t.Id).ToList();
        var sounding = await _host.DbAsync(db => db.IncidentTowers.Where(p => guards.Contains(p.DeviceId)).ToListAsync());
        Assert.NotEmpty(sounding);
        Assert.All(sounding, p => Assert.Equal((byte)Contracts.Ingest.TowerCause.Relay, p.Cause));

        // Silent and disabled towers stay quiet.
        var quiet = DemoPlan.Towers.Where(t => t.Fault is DemoPlan.Fault.Silent or DemoPlan.Fault.Disabled)
            .Select(t => t.Id).ToList();
        Assert.Equal(0, await _host.DbAsync(db => db.IncidentTowers.CountAsync(p => quiet.Contains(p.DeviceId))));
    }

    [Fact]
    public async Task A_real_tower_and_a_demo_family_do_not_mix()
    {
        await LoadAsync();
        var moved = await Admin.PatchAsJsonAsync($"api/v1/towers/{_real.Id}", new { familyId = DemoPlan.Families[0].Id });
        Assert.Equal(HttpStatusCode.BadRequest, moved.StatusCode);
    }

    [Fact]
    public async Task Removing_takes_the_demo_rows_and_no_others()
    {
        var before = await CountAsync();
        await LoadAsync();
        await FloodAsync(DemoPlan.LastKm);

        Assert.Equal(HttpStatusCode.NoContent, (await Admin.DeleteAsync("api/v1/admin/demo")).StatusCode);

        Assert.Equal(before, await CountAsync());
        Assert.True(await _host.DbAsync(db => db.Devices.AnyAsync(d => d.Id == _real.Id)));
        Assert.Equal(0, await _host.DbAsync(db => db.IncidentTowers.CountAsync()));
    }

    [Fact]
    public async Task Removing_is_refused_while_a_real_tower_is_in_a_demo_family()
    {
        await LoadAsync();
        await _host.DbAsync(async db =>
        {
            (await db.Devices.SingleAsync(d => d.Id == _real.Id)).FamilyId = DemoPlan.Families[0].Id;
            return await db.SaveChangesAsync();
        });

        Assert.Equal(HttpStatusCode.Conflict, (await Admin.DeleteAsync("api/v1/admin/demo")).StatusCode);
        Assert.True(await _host.DbAsync(db => db.Devices.CountAsync()) > 600);
    }
}
