using RiverSentry.Domain.Enums;
using RiverSentry.UI.Shared.Services;

namespace RiverSentry.Application.Tests;

public class TowerStatusTests
{
    private static readonly DateTime Now = new(2026, 12, 29, 12, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(DeviceState.Armed)]
    [InlineData(DeviceState.Offline)]
    [InlineData(DeviceState.Unknown)]
    public void Without_a_current_report_the_state_is_unknown(DeviceState stored)
    {
        Assert.Equal(DeviceState.Unknown, TowerStatus.Shown(stored, null, Now));
        Assert.Equal(DeviceState.Unknown, TowerStatus.Shown(stored, Now.AddMinutes(-31), Now));
        Assert.Equal(stored, TowerStatus.Shown(stored, Now.AddMinutes(-29), Now));
    }

    [Theory]
    [InlineData(DeviceState.AlarmWater)]
    [InlineData(DeviceState.AlarmUpstream)]
    [InlineData(DeviceState.AlarmSilent)]
    [InlineData(DeviceState.AlarmDrill)]
    public void An_alarm_never_disappears_by_going_stale(DeviceState alarm)
    {
        Assert.Equal(alarm, TowerStatus.Shown(alarm, null, Now));
        Assert.Equal(alarm, TowerStatus.Shown(alarm, Now.AddDays(-30), Now));
    }

    [Fact]
    public void Times_without_a_kind_are_read_as_utc()
    {
        var stored = DateTime.SpecifyKind(Now.AddMinutes(-5), DateTimeKind.Unspecified);

        Assert.True(TowerStatus.IsFresh(stored, Now));
        Assert.Equal("5 min ago", TowerStatus.Age(stored, Now));
        Assert.Equal("Never reported", TowerStatus.Age(null, Now));
    }

    [Theory]
    [InlineData(DeviceState.AlarmWater, true, true, "Flood alarm", "alarm")]
    [InlineData(DeviceState.AlarmDrill, true, true, "Drill", "drill")]
    [InlineData(DeviceState.Armed, true, true, "Disabled: not protecting", "disabled-tower")]
    [InlineData(DeviceState.Armed, false, true, "Disarmed", "disarmed")]
    [InlineData(DeviceState.Armed, false, false, "Armed", "armed")]
    [InlineData(DeviceState.Unknown, false, false, "Unknown", "unknown")]
    public void An_alarm_comes_before_disabled_and_disarmed(DeviceState state, bool disabled, bool disarmed, string word, string style)
    {
        var look = TowerStatus.Look(state, disabled, disarmed);

        Assert.Equal(word, look.Word);
        Assert.Equal(style, look.CssClass);
    }
}
