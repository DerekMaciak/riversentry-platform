using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RiverSentry.Contracts.Ingest;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;
using RiverSentry.TowerSimulator;

namespace RiverSentry.Api.IntegrationTests;

/// <summary>Uploads from a family of towers: repeats, disorder, gaps, two gateways, keys, and what is shown.</summary>
public sealed class TowerIngestTests : IAsyncLifetime
{
    private readonly SignedInHost _host = new();
    private readonly Family _family = new() { Id = Guid.NewGuid(), Name = "Chain family" };
    private readonly Family _other = new() { Id = Guid.NewGuid(), Name = "Other family" };
    private readonly AppUser _admin = Database.NewUser(admin: true);
    private readonly AppUser _viewer = Database.NewUser();
    private readonly List<Device> _devices = [];
    private readonly List<SimTower> _towers = [];
    private Device _stranger = null!;
    private SimulatedChain _chain = null!;

    public async Task InitializeAsync()
    {
        var rows = new List<object> { _family, _other, _admin, _viewer };
        for (var i = 0; i < 4; i++)
        {
            var device = Database.NewDevice($"02AA0000000{i}", _family.Id);
            var keyId = Guid.NewGuid();
            var (text, hash) = TowerKeyText.Create(keyId);
            _devices.Add(device);
            _towers.Add(new SimTower(device.MacAddress, text, i is 0 or 3, 100u + (uint)i));
            rows.Add(device);
            rows.Add(new TowerKey { Id = keyId, DeviceId = device.Id, SecretHash = hash, CreatedAt = DateTime.UtcNow });
        }
        _stranger = Database.NewDevice("02BB00000000", _other.Id);
        rows.Add(_stranger);
        rows.Add(new AccessGrant { Id = Guid.NewGuid(), UserId = _viewer.Id, FamilyId = _family.Id, Role = AccessRole.Viewer });
        await _host.SaveAsync([.. rows]);
        _chain = new SimulatedChain(_towers, _host.Anonymous());
    }

    public async Task DisposeAsync() => await _host.DisposeAsync();

    private Task<int> EventCountAsync() => _host.DbAsync(db => db.TowerEvents.CountAsync());

    private Task<Device> DeviceAsync(int i) =>
        _host.DbAsync(db => db.Devices.AsNoTracking().SingleAsync(d => d.Id == _devices[i].Id));

    private async Task<(HttpStatusCode Status, IngestResponse? Response)> SendAsync(
        SimTower gateway, params TowerSection[] sections) =>
        await SendBytesAsync(gateway.Key, new IngestRequest(gateway.Node, sections).Encode());

    private async Task<(HttpStatusCode, IngestResponse?)> SendBytesAsync(string? key, byte[] body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "api/v1/ingest") { Content = new ByteArrayContent(body) };
        if (key is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Tower", key);
        using var response = await _host.Anonymous().SendAsync(request);
        return (response.StatusCode, response.IsSuccessStatusCode
            ? IngestResponse.Decode(await response.Content.ReadAsByteArrayAsync())
            : null);
    }

    private static TowerSection Section(SimTower t, IEnumerable<TowerEventRecord> events, bool status = false,
        uint first = 1) => new()
    {
        NodeId = t.Node, LogId = t.LogId, FirstAvailable = first, Newest = t.Newest,
        Events = events.Select(e => e.Encode()).ToList(), Status = status ? t.Status() : null
    };

    private async Task<JsonElement> LiveAsync(AppUser? user) => await SignedInHost.JsonAsync(user is null
        ? await _host.Anonymous().GetAsync("api/v1/public/live")
        : await _host.As(user).GetAsync("api/v1/live"));

    [Fact]
    public async Task A_water_alarm_travels_the_chain_and_is_one_incident_with_its_cause()
    {
        _chain.Water(3);
        Assert.True(await _chain.UploadAsync());

        var incident = (await LiveAsync(_viewer)).GetProperty("incidents").EnumerateArray().Single();
        Assert.True(incident.GetProperty("active").GetBoolean());
        Assert.False(incident.GetProperty("drill").GetBoolean());
        Assert.Equal("Flood alarm", incident.GetProperty("title").GetString());
        Assert.Equal($"Water detected at {_devices[3].Name}", incident.GetProperty("cause").GetString());
        Assert.Equal($"{TowerNodeId.Text(_towers[3].Node)}-1", incident.GetProperty("number").GetString());
        Assert.Equal(4, incident.GetProperty("towers").GetArrayLength());
        var relayed = incident.GetProperty("towers").EnumerateArray()
            .Single(t => t.GetProperty("towerId").GetGuid() == _devices[1].Id);
        Assert.Equal($"Set off by {_devices[2].Name}", relayed.GetProperty("cause").GetString());

        Assert.Equal(DeviceState.AlarmWater, (await DeviceAsync(3)).State);
        Assert.Equal(DeviceState.AlarmUpstream, (await DeviceAsync(0)).State);

        _chain.Clear();
        Assert.True(await _chain.UploadAsync());
        incident = (await LiveAsync(_viewer)).GetProperty("incidents").EnumerateArray().Single();
        Assert.False(incident.GetProperty("active").GetBoolean());
        Assert.Equal(DeviceState.Armed, (await DeviceAsync(3)).State);
    }

    [Fact]
    public async Task The_same_upload_again_changes_nothing()
    {
        _chain.Water(0);
        var sections = _towers.Select(t => Section(t, t.Log, status: true)).ToArray();
        await SendAsync(_towers[0], sections);
        var events = await EventCountAsync();
        var reports = await _host.DbAsync(db => db.TowerReports.CountAsync());

        var (_, again) = await SendAsync(_towers[0], sections);

        Assert.Equal(events, await EventCountAsync());
        Assert.Equal(reports, await _host.DbAsync(db => db.TowerReports.CountAsync()));
        Assert.All(again!.Receipts, r => Assert.Equal((ReceiptCode.Ok, 1u, 0), (r.Code, r.SavedUpTo, r.Missing.Count)));
        Assert.Equal(1, await _host.DbAsync(db => db.Incidents.CountAsync()));
        Assert.Equal(0, await _host.DbAsync(db => db.TowerLogs.SumAsync(l => l.ReusedCount)));
    }

    [Fact]
    public async Task An_off_that_arrives_before_its_on_still_ends_the_alarm()
    {
        _chain.Water(0);
        _chain.Clear();
        var t = _towers[0];

        var (_, first) = await SendAsync(t, Section(t, t.Log.Where(e => e.Type == TowerEventType.AlarmOff)));
        var receipt = first!.Receipts.Single();
        Assert.Equal(0u, receipt.SavedUpTo);
        Assert.Equal([(1u, 1u)], receipt.Missing);

        var (_, second) = await SendAsync(t, Section(t, t.Log.Where(e => e.Type == TowerEventType.AlarmOn)));
        Assert.Equal(2u, second!.Receipts.Single().SavedUpTo);

        var part = await _host.DbAsync(db => db.IncidentTowers.AsNoTracking().SingleAsync(p => p.DeviceId == _devices[0].Id));
        Assert.False(part.IsActive);
        Assert.NotEqual(DeviceState.AlarmWater, (await DeviceAsync(0)).State);
    }

    [Fact]
    public async Task Gaps_are_asked_for_and_what_the_tower_no_longer_has_is_counted_lost()
    {
        var t = _towers[1];
        for (var i = 0; i < 10; i++) t.Record(TowerEventType.CommandReceived);
        var gateway = _towers[0];

        var (_, response) = await SendAsync(gateway, Section(t, t.Log.Where(e => e.Sequence is 1 or 2 or 5 or 9)));
        var receipt = response!.Receipts.Single();
        Assert.Equal(2u, receipt.SavedUpTo);
        Assert.Equal([(3u, 4u), (6u, 8u), (10u, 10u)], receipt.Missing);

        // The tower's ring has moved past 3 and 4: they are gone.
        (_, response) = await SendAsync(gateway, Section(t, t.Log.Where(e => e.Sequence >= 6), first: 5));
        Assert.Equal(10u, response!.Receipts.Single().SavedUpTo);
        Assert.Equal(2, await _host.DbAsync(db => db.TowerLogs.Where(l => l.DeviceId == _devices[1].Id)
            .Select(l => l.LostCount).SingleAsync()));
    }

    [Fact]
    public async Task Two_gateways_carrying_the_same_records_at_once_store_them_once()
    {
        _chain.Water(1);
        var sections = _towers.Select(t => Section(t, t.Log, status: true)).ToArray();

        var results = await Task.WhenAll(Enumerable.Range(0, 6)
            .Select(i => SendAsync(_towers[i % 2 == 0 ? 0 : 3], sections)));

        Assert.All(results, r => Assert.Equal(HttpStatusCode.OK, r.Status));
        // A tower's part may be refused for now ("try again"), never stored twice.
        await SendAsync(_towers[3], sections);
        Assert.Equal(4, await EventCountAsync());
        Assert.Equal(1, await _host.DbAsync(db => db.Incidents.CountAsync()));
        Assert.Equal(4, await _host.DbAsync(db => db.IncidentTowers.CountAsync(p => p.IsActive)));
    }

    [Fact]
    public async Task Lost_repeated_and_reordered_relays_end_the_same_as_a_clean_run()
    {
        _chain.Loss = 0.4;
        _chain.Repeat = 0.4;
        _chain.Water(3);
        _chain.Clear();
        _chain.Water(0);
        for (var round = 0; round < 30 && _towers.Any(t => t.SavedUpTo < t.Newest); round++) await _chain.UploadAsync();

        Assert.All(_towers, t => Assert.Equal(t.Newest, t.SavedUpTo));
        Assert.Equal(_towers.Sum(t => t.Log.Count), await EventCountAsync());
        var live = (await LiveAsync(_viewer)).GetProperty("incidents").EnumerateArray().ToList();
        Assert.Equal(2, live.Count);
        Assert.Single(live, i => i.GetProperty("active").GetBoolean());
    }

    [Theory]
    [InlineData("none")]
    [InlineData("garbage")]
    [InlineData("wrong secret")]
    [InlineData("revoked")]
    public async Task A_bad_key_stores_nothing(string kind)
    {
        var t = _towers[0];
        t.Record(TowerEventType.Restart);
        var key = kind switch
        {
            "none" => null,
            "garbage" => "rst_nonsense",
            "wrong secret" => t.Key![..^4] + "AAAA",
            _ => t.Key
        };
        if (kind == "revoked")
            await _host.DbAsync(db => db.TowerKeys.Where(k => k.DeviceId == _devices[0].Id)
                .ExecuteUpdateAsync(s => s.SetProperty(k => k.RevokedAt, DateTime.UtcNow)));

        var (status, _) = await SendBytesAsync(key, new IngestRequest(t.Node, [Section(t, t.Log, true)]).Encode());

        Assert.Equal(HttpStatusCode.Unauthorized, status);
        Assert.Equal(0, await EventCountAsync());
        Assert.True(await _host.DbAsync(db => db.AuditEntries.AnyAsync(a => a.Outcome == AuditOutcome.Refused)));
    }

    [Fact]
    public async Task A_key_cannot_speak_as_another_tower_or_for_another_family()
    {
        var t = _towers[0];
        t.Record(TowerEventType.Restart);

        var (status, _) = await SendBytesAsync(t.Key, new IngestRequest(_towers[1].Node, [Section(t, t.Log)]).Encode());
        Assert.Equal(HttpStatusCode.Forbidden, status);

        var stranger = new SimTower(_stranger.MacAddress, null, false, 1);
        stranger.Record(TowerEventType.Restart);
        var (_, response) = await SendAsync(t, Section(stranger, stranger.Log, true));
        Assert.Equal(ReceiptCode.UnknownTower, response!.Receipts.Single().Code);
        Assert.Equal(0, await EventCountAsync());
    }

    [Fact]
    public async Task Damaged_bytes_are_not_stored_as_data()
    {
        var t = _towers[0];
        var good = t.Record(TowerEventType.Restart).Encode();
        var bad = (byte[])good.Clone();
        bad[20] ^= 1;

        var (_, response) = await SendAsync(t, new TowerSection { NodeId = t.Node, LogId = t.LogId, Events = [bad] });
        Assert.Equal(ReceiptCode.BadRecord, response!.Receipts.Single().Code);
        Assert.Equal(0u, response.Receipts.Single().SavedUpTo);

        var whole = new IngestRequest(t.Node, [Section(t, t.Log)]).Encode();
        var (status, _) = await SendBytesAsync(t.Key, whole[..^1]);
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal(0, await EventCountAsync());
    }

    [Fact]
    public async Task A_number_used_again_with_other_content_is_kept_and_counted()
    {
        var t = _towers[0];
        var record = t.Record(TowerEventType.Arm);
        await SendAsync(t, Section(t, [record]));
        await SendAsync(t, Section(t, [record with { Type = TowerEventType.Disarm }]));

        Assert.Equal(2, await EventCountAsync());
        Assert.Equal(1, await _host.DbAsync(db => db.TowerLogs.Select(l => l.ReusedCount).SingleAsync()));
    }

    [Theory]
    [InlineData((byte)2, true)]    // owner admin
    [InlineData((byte)3, true)]    // owner
    [InlineData((byte)1, false)]   // technician
    public async Task A_disarm_from_an_owners_phone_is_told_to_River_Sentry_once(byte role, bool told)
    {
        var t = _towers[0];
        var record = t.Record(TowerEventType.Disarm) with { Cause = TowerCause.Phone, PhoneSession = 3 };
        var section = new TowerSection
        {
            NodeId = t.Node, LogId = t.LogId, Newest = record.Sequence, Events = [record.Encode()],
            Phones = [new TowerPhoneRecord { Session = 3, Role = role, InstallId = "i", Person = "Pat" }]
        };
        await SendAsync(t, section);
        await SendAsync(t, section);

        var notices = await _host.DbAsync(db => db.AdminNotices.AsNoTracking()
            .Where(n => n.Kind == "ownerDisarmed").ToListAsync());
        Assert.Equal(told ? 1 : 0, notices.Count);
        if (!told) return;
        Assert.Equal(_devices[0].Id, notices[0].DeviceId);
        Assert.Contains("(Pat)", notices[0].Reason);
    }

    [Fact]
    public async Task A_disarm_that_came_from_another_tower_raises_no_notice()
    {
        var t = _towers[0];
        var record = t.Record(TowerEventType.Disarm) with { Cause = TowerCause.Relay };
        await SendAsync(t, Section(t, [record]));

        Assert.Equal(0, await _host.DbAsync(db => db.AdminNotices.CountAsync(n => n.Kind == "ownerDisarmed")));
    }

    [Fact]
    public async Task Old_data_is_unknown_and_unmeasured_values_are_null()
    {
        var t = _towers[0];
        await SendAsync(t, new TowerSection
        {
            NodeId = t.Node, LogId = t.LogId,
            Status = t.Status(age: 3600) with { WaterInputs = 0xFF, BatteryVoltsX10 = 0xFF }
        });

        var report = await _host.DbAsync(db => db.TowerReports.AsNoTracking().SingleAsync());
        Assert.Null(report.BatteryVolts);
        Assert.Null(report.DcVolts);
        Assert.Null(report.WaterInputs);
        // With no water measurement there is no row on the old status route, which could only say "dry".
        Assert.Equal(0, await _host.DbAsync(db => db.DeviceStatuses.CountAsync()));

        var live = await SignedInHost.JsonAsync(await _host.As(_viewer).GetAsync($"api/v1/towers/{_devices[0].Id}/live"));
        Assert.False(live.GetProperty("health").GetProperty("fresh").GetBoolean());
        Assert.Equal("unknown", live.GetProperty("health").GetProperty("overall").GetString());
        Assert.DoesNotContain(live.GetProperty("health").GetProperty("checks").EnumerateArray(),
            c => c.GetProperty("status").GetString() == "ok");
        var open = await SignedInHost.JsonAsync(await _host.Anonymous().GetAsync($"api/devices/{_devices[0].Id}"));
        Assert.Equal((int)DeviceState.Unknown, open.GetProperty("state").GetInt32());
    }

    [Fact]
    public async Task An_older_report_arriving_late_does_not_replace_a_newer_one()
    {
        var t = _towers[0];
        await SendAsync(t, new TowerSection { NodeId = t.Node, LogId = t.LogId, Status = t.Status() });
        t.State = TowerState.Disarmed;
        await SendAsync(t, new TowerSection { NodeId = t.Node, LogId = t.LogId, Status = t.Status(age: 600) });

        Assert.Equal(DeviceState.Armed, (await DeviceAsync(0)).State);
    }

    [Fact]
    public async Task An_alarm_outlives_its_reports_and_ends_only_on_a_later_one_when_the_off_is_lost()
    {
        _chain.Water(0);
        var t = _towers[0];
        var before = t.Status() with { State = TowerState.Armed, AgeSeconds = 900 };
        await SendAsync(t, Section(t, t.Log));
        // Measured before the alarm: says nothing about it.
        await SendAsync(t, new TowerSection { NodeId = t.Node, LogId = t.LogId, Newest = 0, Status = before });
        Assert.Equal(DeviceState.AlarmWater, (await DeviceAsync(0)).State);

        t.State = TowerState.Armed;
        await SendAsync(t, new TowerSection { NodeId = t.Node, LogId = t.LogId, Newest = t.Newest, Status = t.Status() });

        Assert.Equal(DeviceState.Armed, (await DeviceAsync(0)).State);
        var part = await _host.DbAsync(db => db.IncidentTowers.AsNoTracking().SingleAsync(p => p.DeviceId == _devices[0].Id));
        Assert.False(part.IsActive);
        Assert.NotNull(part.EndedByReportAt);
    }

    [Fact]
    public async Task Phone_details_are_for_administrators_and_health_for_people_with_access()
    {
        _chain.Phone(0, TowerAlarmKind.Drill, true, Cli.DemoPhone(1));
        Assert.True(await _chain.UploadAsync());

        static JsonElement Phone(JsonElement live) => live.GetProperty("incidents")[0].GetProperty("towers")
            .EnumerateArray().First(t => t.GetProperty("cause").GetString() == "Started from a phone").GetProperty("phone");

        var admin = await LiveAsync(_admin);
        Assert.Equal("Test phone", Phone(admin).GetProperty("model").GetString());
        Assert.True(admin.GetProperty("incidents")[0].GetProperty("drill").GetBoolean());
        Assert.StartsWith("Test or drill. ", admin.GetProperty("incidents")[0].GetProperty("cause").GetString());

        var viewer = await LiveAsync(_viewer);
        Assert.Equal(JsonValueKind.Null, Phone(viewer).ValueKind);

        var open = await LiveAsync(null);
        Assert.Equal(JsonValueKind.Null, Phone(open).ValueKind);
        Assert.DoesNotContain("Simulated person", open.GetRawText());
        Assert.All(open.GetProperty("towers").EnumerateArray(),
            t => Assert.Equal(JsonValueKind.Null, t.GetProperty("health").ValueKind));
        Assert.Equal(HttpStatusCode.NotFound,
            (await _host.As(Database.NewUser()).GetAsync($"api/v1/towers/{_devices[0].Id}/live")).StatusCode);
    }

    [Fact]
    public async Task Private_towers_do_not_appear_to_the_public()
    {
        await _host.DbAsync(db => db.Devices.Where(d => d.FamilyId == _family.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.PublicVisibility, false)));
        _chain.Water(0);
        Assert.True(await _chain.UploadAsync());

        var open = await LiveAsync(null);
        Assert.Equal(0, open.GetProperty("incidents").GetArrayLength());
        Assert.Equal(0, open.GetProperty("towers").GetArrayLength());
        Assert.Equal(1, (await LiveAsync(_viewer)).GetProperty("incidents").GetArrayLength());
    }

    [Fact]
    public async Task Only_river_sentry_issues_keys_and_a_key_works_until_revoked()
    {
        var url = $"api/v1/towers/{_devices[1].Id}/keys";
        Assert.Equal(HttpStatusCode.Forbidden, (await _host.As(Database.NewUser()).PostAsync(url, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _host.As(_viewer).PostAsync(url, null)).StatusCode);

        var admin = _host.As(_admin);
        var issued = await SignedInHost.JsonAsync(await admin.PostAsync(url, null));
        var text = issued.GetProperty("key").GetString()!;
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync(url, null)).StatusCode); // it has two already
        var list = await (await admin.GetAsync(url)).Content.ReadAsStringAsync();
        Assert.DoesNotContain(TowerKeyText.Parse(text)!.Value.Secret, list);
        Assert.DoesNotContain("hash", list, StringComparison.OrdinalIgnoreCase);
        var audit = await _host.DbAsync(db => db.AuditEntries.AsNoTracking().Where(a => a.EntityType == "TowerKey").ToListAsync());
        Assert.DoesNotContain(audit, a => a.NewValues?.Contains(TowerKeyText.Hash(TowerKeyText.Parse(text)!.Value.Secret)) == true);
        Assert.NotEmpty(audit);

        var t = _towers[1];
        t.Key = text;
        t.Record(TowerEventType.Restart);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(t, Section(t, t.Log))).Status);
        Assert.Equal(HttpStatusCode.NoContent,
            (await admin.DeleteAsync($"{url}/{issued.GetProperty("id").GetGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(t, Section(t, t.Log))).Status);
    }

    [Fact]
    public async Task A_simulated_tower_is_private_and_only_it_can_be_deleted()
    {
        var admin = _host.As(_admin);
        object Request(bool isPublic) => new
        {
            name = "SIMULATED x", macAddress = "02CC00000001", typeCode = "RS-1B", isSimulated = true, isPublic
        };
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("api/v1/towers", Request(true))).StatusCode);
        var id = (await SignedInHost.JsonAsync(await admin.PostAsJsonAsync("api/v1/towers", Request(false))))
            .GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync("api/v1/towers", Request(false))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await admin.PatchAsJsonAsync($"api/v1/towers/{id}", new { isPublic = true })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _host.Anonymous().GetAsync($"api/devices/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.DeleteAsync($"api/v1/towers/{_devices[0].Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"api/v1/towers/{id}")).StatusCode);
    }

    [Fact]
    public async Task The_simulated_family_exists_only_while_its_setting_does()
    {
        await using var database = Database.Empty();
        await database.RunAsync(db => db.Database.MigrateAsync());
        await database.SeedAsync();
        var (_, hash) = TowerKeyText.Create(Infrastructure.Data.SimulatedTowers.KeyId(1));
        var log = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;

        await database.RunAsync(db => Infrastructure.Data.SimulatedTowers.ApplyAsync(db, $"{hash},{hash}", log));
        Assert.Equal(2, await database.QueryAsync(db => db.Devices.CountAsync(d => d.IsSimulated && d.PublicVisibility == false)));
        await database.RunAsync(db => Infrastructure.Data.SimulatedTowers.ApplyAsync(db, null, log));
        Assert.Equal(0, await database.QueryAsync(db => db.Devices.CountAsync(d => d.IsSimulated)));
        Assert.Equal(0, await database.QueryAsync(db => db.TowerKeys.CountAsync()));
    }

    [Fact]
    public async Task Removing_the_setting_also_removes_everything_the_simulated_towers_uploaded()
    {
        var log = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
        var keys = Enumerable.Range(1, 3).Select(n => TowerKeyText.Create(Infrastructure.Data.SimulatedTowers.KeyId(n))).ToList();
        await _host.DbAsync(async db =>
        {
            await Infrastructure.Data.SimulatedTowers.ApplyAsync(db, string.Join(",", keys.Select(k => k.SecretHash)), log);
            return 0;
        });
        var chain = new SimulatedChain(keys.Select((k, i) =>
            new SimTower(Infrastructure.Data.SimulatedTowers.Mac(i + 1), k.Text, i == 0, 500u + (uint)i)).ToList(), _host.Anonymous());
        chain.Phone(1, TowerAlarmKind.Fire, false, Cli.DemoPhone(1));
        Assert.True(await chain.UploadAsync());

        await _host.DbAsync(async db =>
        {
            await Infrastructure.Data.SimulatedTowers.ApplyAsync(db, "", log);
            return 0;
        });

        Assert.Equal(0, await _host.DbAsync(db => db.Devices.CountAsync(d => d.IsSimulated)));
        Assert.Equal(0, await EventCountAsync());
        Assert.Equal(0, await _host.DbAsync(db => db.Incidents.CountAsync()));
        Assert.Equal(0, await _host.DbAsync(db => db.TowerReports.CountAsync()));
    }

    /// <summary>The example bytes firmware can test against.</summary>
    [Fact]
    public void The_wire_format_is_what_the_specification_says()
    {
        Assert.Equal(0xCBF43926u, Crc32.Of("123456789"u8));
        var record = new TowerEventRecord { Generation = 1, Sequence = 2, TowerId = 0x11223344, Type = TowerEventType.AlarmOn };
        var bytes = record.Encode();
        Assert.Equal("450101000100000002000000" + "44332211", Convert.ToHexString(bytes[..16]));
        Assert.Equal(record, TowerEventRecord.Decode(bytes));
        var request = new IngestRequest(5, [new TowerSection
        {
            NodeId = 6, LogId = 7, Newest = 2, Events = [bytes], Phones = [Cli.DemoPhone(3)],
            Status = new TowerStatusBlock { AgeSeconds = 4, State = TowerState.Armed }
        }]);
        var encoded = request.Encode();
        Assert.Equal(encoded, IngestRequest.Decode(encoded)!.Encode());
        Assert.Equal(16 + 20 + 64 + 40, new IngestRequest(5, [new TowerSection
        {
            NodeId = 6, Events = [bytes], Status = new TowerStatusBlock()
        }]).Encode().Length);
        Assert.Null(IngestRequest.Decode([.. encoded, 0]));
    }
}
