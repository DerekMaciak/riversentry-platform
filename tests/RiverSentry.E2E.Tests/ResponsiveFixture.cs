using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;

namespace RiverSentry.E2E.Tests;

/// <summary>
/// A site of its own for the size sweep, with the longest names people may give (32 characters), a long
/// location and a drill beside the real alarm: layouts break on long values, not on short test ones.
/// </summary>
public sealed class ResponsiveSiteFixture : SiteFixture
{
    public Guid LongDeviceId { get; } = Guid.NewGuid();

    protected override Task AddMoreAsync() => DbAsync(async db =>
    {
        var now = DateTime.UtcNow;
        db.Devices.Add(new Device
        {
            Id = LongDeviceId, Name = "Wwwwwwwwwwwwwwwwwwwwwwwwwwwwwww1", MacAddress = "E2E000000005", ProductTypeId = 2,
            GrandfatheredAt = now, FamilyId = FamilyId, Latitude = 30.058, Longitude = -99.348,
            LocationDescription = "Below the low water crossing on the county road, north bank, by the old pecan tree",
            State = DeviceState.AlarmDrill, IsOnline = true, InstalledAt = now, CreatedAt = now, LastStatusAt = now
        });
        db.Families.Add(new Family { Id = Guid.NewGuid(), Name = "Longest Family Name Of Thirty-Two", CreatedAt = now });
        db.Users.Add(new AppUser
        {
            Id = Guid.NewGuid(), ExternalId = "e2e-long", DisplayName = "Maximiliana Featherstonehaugh-Wolstenholme",
            Email = "maximiliana.featherstonehaugh.wolstenholme@example.test"
        });
        return await db.SaveChangesAsync();
    });
}
