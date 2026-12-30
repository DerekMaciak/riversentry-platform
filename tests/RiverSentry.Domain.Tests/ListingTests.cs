using RiverSentry.Domain;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;

namespace RiverSentry.Domain.Tests;

public class ListingTests
{
    private static readonly ProductType Silent = new() { Id = 1, Code = "A", ReportsState = false };
    private static readonly ProductType Reporting = new() { Id = 2, Code = "B", ReportsState = true };
    private static readonly ProductType Unstated = new() { Id = 3, Code = "C" };

    private static Device Tower(ProductType type, DeviceState state = DeviceState.Unknown) =>
        new() { ProductType = type, ProductTypeId = type.Id, State = state };

    [Theory]
    [InlineData(DeviceState.Unknown)]
    [InlineData(DeviceState.Armed)]
    [InlineData(DeviceState.Offline)]
    public void A_model_without_software_is_armed_and_never_goes_stale(DeviceState stored)
    {
        var tower = Tower(Silent, stored);

        Assert.Equal(DeviceState.Armed, tower.ShownState);
        tower.LastStatusAt = DateTime.UtcNow.AddYears(-2);
        Assert.Equal(DeviceState.Armed, tower.ShownState);
    }

    [Fact]
    public void An_alarm_recorded_for_a_model_without_software_is_still_shown() =>
        Assert.Equal(DeviceState.AlarmWater, Tower(Silent, DeviceState.AlarmWater).ShownState);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_reporting_tower_never_heard_from_is_unknown_not_armed(bool unstated) =>
        Assert.Equal(DeviceState.Unknown, Tower(unstated ? Unstated : Reporting, DeviceState.Armed).ShownState);

    [Fact]
    public void A_tower_that_has_uploaded_reports_whatever_its_type_says()
    {
        var tower = Tower(Silent, DeviceState.Armed);
        tower.LastIngestAt = DateTime.UtcNow.AddDays(-1);

        Assert.True(tower.ReportsState);
        Assert.Equal(DeviceState.Unknown, tower.ShownState);
    }

    [Fact]
    public void A_new_reporting_tower_is_listed_only_once_registered()
    {
        var listing = new PublicListing();
        var tower = Tower(Reporting);

        Assert.False(listing.Lists(tower));
        tower.RegisteredAt = DateTime.UtcNow;
        Assert.True(listing.Lists(tower));
        tower.PublicVisibility = false;
        Assert.False(listing.Lists(tower));
    }

    [Fact]
    public void A_model_without_software_needs_no_registration() =>
        Assert.True(new PublicListing(DateTime.UtcNow.AddDays(-1)).Lists(Tower(Silent)));

    [Fact]
    public void Earlier_towers_stay_listed_until_the_cutoff_if_one_is_set()
    {
        var tower = Tower(Reporting);
        tower.GrandfatheredAt = DateTime.UtcNow.AddDays(-30);

        Assert.True(new PublicListing().Lists(tower));
        Assert.True(new PublicListing(DateTime.UtcNow.AddDays(1)).Lists(tower));
        Assert.False(new PublicListing(DateTime.UtcNow.AddDays(-1)).Lists(tower));
    }

    [Fact]
    public void Retyping_a_listed_tower_keeps_it_on_the_map_and_starts_it_unheard()
    {
        var tower = Tower(Silent, DeviceState.Armed);
        tower.IsOnline = true;

        tower.ChangeType(Reporting, new PublicListing().Lists(tower), DateTime.UtcNow);

        Assert.True(new PublicListing().Lists(tower));
        Assert.Equal(DeviceState.Unknown, tower.ShownState);
        Assert.False(tower.IsOnline);
    }
}
