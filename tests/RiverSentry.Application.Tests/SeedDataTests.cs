using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Application.Tests;

public class SeedDataTests
{
    [Fact]
    public void GetDevices_HasNoDuplicateIdsOrMacAddresses()
    {
        var devices = SeedData.GetDevices();

        Assert.Equal(95, devices.Length);
        Assert.Equal(devices.Length, devices.Select(d => d.Id).Distinct().Count());
        Assert.Equal(devices.Length, devices.Select(d => d.MacAddress).Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void GetDevices_AllFamilyIdsExist()
    {
        var familyIds = SeedData.GetFamilies().Select(f => f.Id).ToHashSet();

        Assert.All(SeedData.GetDevices(), device =>
            Assert.True(device.FamilyId.HasValue && familyIds.Contains(device.FamilyId.Value),
                $"Device {device.Name} has missing family id {device.FamilyId}"));
    }

    [Fact]
    public void GetFamilies_IncludesLocationsFromUpdatedSpreadsheet()
    {
        var familyNames = SeedData.GetFamilies().Select(f => f.Name).ToHashSet();

        Assert.Contains("River Inn", familyNames);
        Assert.Contains("Vista Camps", familyNames);
        Assert.Contains("Criders Rodeo and Dancehall", familyNames);
        Assert.Contains("Cypress Point", familyNames);
        Assert.Contains("Camp La Junta", familyNames);
        Assert.Contains("Camp Mystic Connection", familyNames);
        Assert.Contains("Waltonia", familyNames);
    }

    [Fact]
    public void GetDevices_RemovesCampMysticGuadalupeTowersOmittedFromUpdatedSpreadsheet()
    {
        var guadalupeFamilyId = SeedData.GetFamilies()
            .Single(f => f.Name == "Camp Mystic Guadalupe")
            .Id;

        var guadalupeDevices = SeedData.GetDevices()
            .Where(d => d.FamilyId == guadalupeFamilyId)
            .Select(d => d.Name)
            .ToHashSet();

        Assert.Equal(19, guadalupeDevices.Count);
        Assert.DoesNotContain("TXGUACMGRS1A02A", guadalupeDevices);
        Assert.DoesNotContain("TXGUACMGRS1A03A", guadalupeDevices);
        Assert.DoesNotContain("TXGUACMGRS1A04A", guadalupeDevices);
        Assert.DoesNotContain("TXGUACMGRS1A05A", guadalupeDevices);
        Assert.DoesNotContain("TXGUACMGRS1A20A", guadalupeDevices);
        Assert.DoesNotContain("TXGUACMGRS1A21A", guadalupeDevices);
        Assert.DoesNotContain("TXGUACMGRS1A26A", guadalupeDevices);
        Assert.DoesNotContain("TXGUACMGRS1A27A", guadalupeDevices);
    }

    [Fact]
    public void GetRetiredDeviceIds_ContainsOnlyDevicesOmittedFromCurrentSeed()
    {
        var currentDeviceIds = SeedData.GetDevices().Select(d => d.Id).ToHashSet();

        Assert.Equal(8, SeedData.GetRetiredDeviceIds().Length);
        Assert.All(SeedData.GetRetiredDeviceIds(), id => Assert.DoesNotContain(id, currentDeviceIds));
    }
}