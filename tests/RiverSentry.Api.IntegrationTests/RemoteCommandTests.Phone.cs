using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Contracts.Remote;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;
using RiverSentry.TowerSimulator;

namespace RiverSentry.Api.IntegrationTests;

/// <summary>
/// Commands carried to towers without internet by a person's phone. The tower here never polls: everything it
/// learns and everything it says goes through the phone, and only its signature counts.
/// </summary>
public sealed partial class RemoteCommandTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private async Task<RemoteCarryDto> CollectAsync(AppUser? user = null)
    {
        var response = await _host.As(user ?? _technician).PostAsync("api/v1/remote/carry/collect", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<RemoteCarryDto>(Web))!;
    }

    private async Task<RemoteCarryResultDto> ReportAsync(
        AppUser? user = null, IEnumerable<byte[]>? answers = null, int age = 0, RemoteHandedDto? handed = null)
    {
        var response = await _host.As(user ?? _technician).PostAsJsonAsync("api/v1/remote/carry/report",
            new RemoteCarryReportDto(
                (answers ?? []).Select(a => new RemoteCarriedAnswerDto(Convert.ToHexString(a), age)).ToList(),
                handed is null ? [] : [handed]));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<RemoteCarryResultDto>(Web))!;
    }

    /// <summary>The phone gives what it holds to the tower, as over Bluetooth.</summary>
    private static void Deliver(RemoteTower tower, RemoteCarryCommandDto command)
    {
        foreach (var certificate in command.Certificates) tower.Receive(Convert.FromHexString(certificate));
        tower.Receive(Convert.FromHexString(command.Frame));
    }

    private async Task<string> SummaryAsync() =>
        (await OverviewAsync()).GetProperty("commands")[0].GetProperty("summary").GetString()!;

    [Fact]
    public async Task A_phone_takes_a_disable_to_a_tower_without_internet()
    {
        await AskedAsync("disable", hours: 2);
        Assert.Equal(["requested"], await StatusesAsync());
        // Never heard from: there is no clock to date it by, so the phone is given nothing.
        Assert.Empty((await CollectAsync()).Commands);
        Assert.Equal(["requested"], await StatusesAsync());

        // At the tower, with a signal: the tower's signed status goes up and the command comes down.
        Assert.Empty((await ReportAsync(answers: [_tower.Status()])).Receipts);
        var command = Assert.Single((await CollectAsync()).Commands);
        Assert.Equal((long)_tower.Node, command.Node);
        Assert.Equal([(long)_tower.Node, _quiet.Node], command.ViaNodes);
        Assert.InRange(command.UsableSeconds, 1800, 3600);
        Assert.Equal(["onPhone"], await StatusesAsync());
        Assert.Contains("Not given to the tower yet", await SummaryAsync());

        Deliver(_tower, command);
        await ReportAsync(handed: new(command.Id, _tower.Node));
        Assert.Equal(["delivered"], await StatusesAsync());
        Assert.Contains("phone gave it to the tower", await SummaryAsync());
        // Delivered is not applied, whatever the phone says.
        Assert.Equal("none", (await OverviewAsync()).GetProperty("towers")[0].GetProperty("disable").GetString());
        Assert.DoesNotContain("(DISABLED)", (await PublicDeviceAsync()).GetProperty("name").GetString());

        _tower.Uptime += 5;
        var result = await ReportAsync(answers: _tower.Answers);
        Assert.Equal(["confirmed"], await StatusesAsync());
        Assert.EndsWith("(DISABLED)", (await PublicDeviceAsync()).GetProperty("name").GetString());
        _tower.Receive(Convert.FromHexString(Assert.Single(result.Receipts)));
        Assert.Empty(_tower.Answers);
        Assert.Empty((await CollectAsync()).Commands);
    }

    [Fact]
    public async Task Only_the_towers_own_signature_makes_a_carried_command_applied()
    {
        await ReportAsync(answers: [_tower.Status()]);
        await AskedAsync("disable", hours: 2);
        var command = Assert.Single((await CollectAsync()).Commands);
        await ReportAsync(handed: new(command.Id, _tower.Node));

        var forged = await ReportAsync(answers:
            [_tower.Answer(command.Number > 0 ? (uint)command.Number : 1, RemoteAction.Disable,
                RemoteResult.Applied, SimulatorKey.Create())]);

        Assert.Equal(1, forged.Unverified);
        Assert.Empty(forged.Receipts);
        Assert.Equal(["delivered"], await StatusesAsync());
        Assert.Equal("none", (await OverviewAsync()).GetProperty("towers")[0].GetProperty("disable").GetString());
        Assert.True(await _host.DbAsync(db => db.AuditEntries.AnyAsync(a =>
            a.Reason == "Unverified answer to a remote command")));
    }

    [Fact]
    public async Task Only_those_who_manage_a_tower_carry_its_commands()
    {
        await ReportAsync(answers: [_tower.Status()]);
        await AskedAsync("disable", hours: 2);
        var viewer = Database.NewUser();
        var elsewhere = Database.NewUser();
        var other = new Family { Id = Guid.NewGuid(), Name = "Another family" };
        await _host.SaveAsync(other, viewer, elsewhere,
            new AccessGrant { Id = Guid.NewGuid(), UserId = viewer.Id, FamilyId = _family.Id, Role = AccessRole.Viewer },
            new AccessGrant { Id = Guid.NewGuid(), UserId = elsewhere.Id, FamilyId = other.Id, Role = AccessRole.Owner },
            Database.NewDevice("02DD00000009", other.Id));

        foreach (var user in new[] { _nobody, viewer, elsewhere })
            Assert.Empty((await CollectAsync(user)).Commands);
        Assert.Equal(["requested"], await StatusesAsync());
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await _host.Anonymous().PostAsync("api/v1/remote/carry/collect", null)).StatusCode);
        var report = new RemoteCarryReportDto([], []);
        Assert.Equal(HttpStatusCode.NotFound,
            (await _host.As(_nobody).PostAsJsonAsync("api/v1/remote/carry/report", report)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await _host.Anonymous().PostAsJsonAsync("api/v1/remote/carry/report", report)).StatusCode);

        // The family's owner may carry it, but saying it was delivered does not let them command anything.
        Assert.Single((await CollectAsync(_owner)).Commands);
        Assert.Equal(HttpStatusCode.Forbidden, (await AskAsync("enable", _owner)).StatusCode);
    }

    [Fact]
    public async Task A_tower_that_restarted_refuses_the_held_frame_and_is_given_a_new_one()
    {
        await ReportAsync(answers: [_tower.Status()]);
        await AskedAsync("disable", hours: 2);
        var held = Assert.Single((await CollectAsync()).Commands);

        var restarted = new RemoteTower(_device.MacAddress, _tower.UploadKey, _tower.Identity) { Boot = 6, Uptime = 40 };
        Deliver(restarted, held);
        await ReportAsync(handed: new(held.Id, _tower.Node));
        await ReportAsync(answers: restarted.Answers);
        Assert.Equal(["requested"], await StatusesAsync());
        Assert.Contains("signed again", await SummaryAsync());
        Assert.Equal(RemoteDisableKind.None, restarted.Disable);

        var fresh = Assert.Single((await CollectAsync()).Commands);
        Assert.Equal(6u, RemoteWire.ParseCommand(Convert.FromHexString(fresh.Frame))!.Fields.Boot);
        Deliver(restarted, fresh);
        restarted.Uptime += 5;
        await ReportAsync(answers: restarted.Answers);
        Assert.Equal(["confirmed"], await StatusesAsync());
    }

    [Fact]
    public async Task A_status_the_phone_held_dates_the_command_from_when_it_was_read()
    {
        await ReportAsync(answers: [_tower.Status()], age: 1800);
        await AskedAsync("disable", hours: 2);
        var frame = Convert.FromHexString(Assert.Single((await CollectAsync()).Commands).Frame);
        Assert.InRange(RemoteWire.ParseCommand(frame)!.Fields.Deadline, _tower.Uptime + 1800 + 3000, _tower.Uptime + 1800 + 3660);

        // A claim of days is not believed: at most an hour.
        _tower.Uptime += 10;
        await ReportAsync(answers: [_tower.Status()], age: 1_000_000);
        var state = await _host.DbAsync(db => db.RemoteTowerStates.AsNoTracking().SingleAsync(s => s.DeviceId == _device.Id));
        Assert.InRange((DateTime.UtcNow - state.ReportedAt).TotalMinutes, 59, 61);
    }

    [Fact]
    public async Task A_command_run_out_on_a_phone_is_not_called_delivered()
    {
        await WaterAlarmAsync();
        await ReportAsync(answers: [_tower.Status()]);
        await AskedAsync("alarmOff");
        var held = Assert.Single((await CollectAsync()).Commands);
        Assert.InRange(held.UsableSeconds, 1, 600);
        await _host.DbAsync(db => db.RemoteCommands.ExecuteUpdateAsync(s =>
            s.SetProperty(c => c.ExpiresAt, DateTime.UtcNow.AddSeconds(-1))));

        Assert.Empty((await CollectAsync()).Commands);
        await ReportAsync(handed: new(held.Id, _tower.Node)); // too late to change anything

        Assert.Equal(["expired"], await StatusesAsync());
        Assert.Contains("never reported giving it", await SummaryAsync());
    }

    [Fact]
    public async Task Two_copies_of_an_alarm_off_are_never_called_refused()
    {
        await WaterAlarmAsync();
        await ReportAsync(answers: [_tower.Status()]);
        await AskedAsync("alarmOff");
        var held = Assert.Single((await CollectAsync()).Commands);
        Deliver(_tower, held);
        // The first answer is lost; the tower has used the number and says so to a second copy.
        _tower.Uptime += 5;
        await ReportAsync(answers: [_tower.Answer((uint)held.Number, RemoteAction.AlarmOff, RemoteResult.OldNumber)]);

        Assert.Equal(["onPhone"], await StatusesAsync());
        Assert.Contains("not known", await SummaryAsync());

        await ReportAsync(answers: [_tower.Answers[0]]);
        Assert.Equal(["confirmed"], await StatusesAsync());
    }

    [Fact]
    public async Task Taking_back_a_disable_that_is_on_a_phone_takes_an_enable()
    {
        await ReportAsync(answers: [_tower.Status()]);
        var asked = await AskedAsync("disable", hours: 2);
        var id = asked.GetProperty("commands")[0].GetProperty("id").GetGuid();
        var disable = Assert.Single((await CollectAsync()).Commands);

        var cancelled = await SignedInHost.JsonAsync(
            await _host.As(_boss).PostAsync($"api/v1/remote/commands/{id}/cancel", null));
        Assert.Equal("enable", cancelled.GetProperty("action").GetString());

        var enable = Assert.Single((await CollectAsync()).Commands);
        Assert.Equal("enable", enable.Action);
        Assert.True(enable.Number > disable.Number);
        // The old frame is delivered late all the same: the tower refuses it after the enable.
        Deliver(_tower, enable);
        Deliver(_tower, disable);
        Assert.Equal(RemoteDisableKind.None, _tower.Disable);
    }

    [Fact]
    public async Task While_signing_is_stopped_a_phone_is_given_only_enables()
    {
        await ReportAsync(answers: [_tower.Status(), _quiet.Status()]);
        await AskedAsync("disable", hours: 2);
        Assert.Equal(HttpStatusCode.OK, (await AskAsync("enable", tower: _second.Id, confirm: _second.Name)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await _host.As(_admin).PostAsJsonAsync(
            "api/v1/remote/freeze", new RemoteFreezeDto(true, "Something looks wrong"))).StatusCode);

        Assert.Equal("enable", Assert.Single((await CollectAsync()).Commands).Action);
        Assert.Equal(["requested"], await StatusesAsync());
    }

    [Fact]
    public async Task A_command_given_to_a_family_tower_is_carried_on_by_radio()
    {
        await ReportAsync(answers: [_tower.Status()]);
        await AskedAsync("disable", hours: 2);
        var command = Assert.Single((await CollectAsync()).Commands);

        await ReportAsync(handed: new(command.Id, _quiet.Node));

        Assert.Equal(["delivered"], await StatusesAsync());
        Assert.Contains($"{_second.Name} to send by radio", await SummaryAsync());
    }

    [Fact]
    public async Task Badly_formed_reports_are_refused()
    {
        var client = _host.As(_technician);
        foreach (var report in new[]
                 {
                     new RemoteCarryReportDto([new RemoteCarriedAnswerDto("zz", 0)], []),
                     new RemoteCarryReportDto([new RemoteCarriedAnswerDto(new string('z', 230), 0)], []),
                     new RemoteCarryReportDto(
                         Enumerable.Repeat(new RemoteCarriedAnswerDto(Convert.ToHexString(_tower.Status()), 0), 65)
                             .ToList(), [])
                 })
            Assert.Equal(HttpStatusCode.BadRequest,
                (await client.PostAsJsonAsync("api/v1/remote/carry/report", report)).StatusCode);
    }
}
