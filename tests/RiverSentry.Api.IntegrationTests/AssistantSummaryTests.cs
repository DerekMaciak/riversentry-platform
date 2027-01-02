using RiverSentry.Assistant;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Domain.Enums;

namespace RiverSentry.Api.IntegrationTests;

public sealed class AssistantSummaryTests
{
    private static readonly DateTime Now = new(2027, 1, 2, 12, 0, 0, DateTimeKind.Utc);

    private static MonitorTowerDto Tower(string name, DeviceState state, bool simulated) => new(
        Guid.NewGuid(), name, null, "Some family", [], "RS-1B", "River Sentry 1B", 30, -99, null, state, true, true,
        Now.AddMinutes(-3), false, false, null, null, null, null, null, null, null, null, true, false, simulated, false);

    [Fact]
    public void Simulated_alarms_are_counted_apart_and_never_as_real()
    {
        var towers = Enumerable.Range(0, 600).Select(i => Tower($"Demo {i:000}", DeviceState.AlarmWater, true))
            .Append(Tower("Bridge", DeviceState.Armed, false)).ToList();

        var text = AgentTools.Summary(new MonitorDto(Now, 30, towers, [], [], [], [], []), Now);

        Assert.Contains("REAL towers: 1. flood alarm: 0,", text);
        Assert.Contains("SIMULATED towers", text);
        Assert.Contains("flood alarm: 600,", text);
        Assert.Contains("and 585 more not named here.", text);
        Assert.True(text.IndexOf("REAL towers", StringComparison.Ordinal) < text.IndexOf("SIMULATED", StringComparison.Ordinal));
        Assert.True(text.Length < 12_000, $"Too long for the model: {text.Length}");
    }

    [Fact]
    public void Real_towers_without_a_current_report_are_called_out_as_not_known()
    {
        var quiet = Tower("Ford", DeviceState.Unknown, false) with { Current = false, LastHeardAt = null };
        var towers = new List<MonitorTowerDto> { Tower("Bridge", DeviceState.Armed, false), quiet };

        var text = AgentTools.Summary(new MonitorDto(Now, 30, towers, [], [], [], [], []), Now);

        Assert.Contains("NOT KNOWN: 1 of the real towers have no current report (1 have never reported).", text);
    }
}
