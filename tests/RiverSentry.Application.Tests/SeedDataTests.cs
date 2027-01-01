using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Application.Tests;

public class SeedDataTests
{
    [Fact]
    public void GetDevices_HasNoDuplicateIdsOrMacAddresses()
    {
        var devices = SeedData.GetDevices();

        Assert.Equal(109, devices.Length);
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

        Assert.Contains("Drowsy Heron Inn", familyNames);
        Assert.Contains("Starling Camps", familyNames);
        Assert.Contains("Pickled Boot Dancehall", familyNames);
        Assert.Contains("Mossback Point", familyNames);
        Assert.Contains("Camp Quillfeather", familyNames);
        Assert.Contains("Camp Amberlight", familyNames);
        Assert.Contains("Willowmere", familyNames);
        Assert.Contains("Sandy Creek", familyNames);
        Assert.Contains("Casa Luneta", familyNames);
        Assert.Contains("Quail Path Tower", familyNames);
        Assert.Contains("El Farolito", familyNames);
        Assert.Contains("Cobblewren Neighborhood", familyNames);
        Assert.Contains("Camp Sunpetal", familyNames);
        Assert.Contains("Kindle House", familyNames);
        Assert.Contains("Tumbleseed Youth Ranch", familyNames);
        Assert.DoesNotContain("Maplewink Residence", familyNames);
        Assert.Equal(27, familyNames.Count);
    }

    [Fact]
    public void GetDevices_RemovesCampAmberlightGuadalupeTowersOmittedFromUpdatedSpreadsheet()
    {
        var guadalupeFamilyId = SeedData.GetFamilies()
            .Single(f => f.Name == "Camp Amberlight Guadalupe")
            .Id;

        var guadalupeDevices = SeedData.GetDevices()
            .Where(d => d.FamilyId == guadalupeFamilyId)
            .Select(d => d.Name)
            .ToHashSet();

        Assert.Equal(19, guadalupeDevices.Count);
        Assert.Equal(
            ["Tower 1", "Tower 7", "Tower 8", "Tower 9", "Tower 10", "Tower 11", "Tower 12", "Tower 13", "Tower 14", "Tower 15", "Tower 16", "Tower 17", "Tower 18", "Tower 19", "Tower 20", "Tower 23", "Tower 24", "Tower 25", "Tower 26"],
            guadalupeDevices.OrderBy(name => int.Parse(name[6..])));
    }

    [Fact]
    public void GetDevices_IncludesNewLocationsAndUpdatedDeviceNames()
    {
        var families = SeedData.GetFamilies().ToDictionary(f => f.Name, f => f.Id);
        var devices = SeedData.GetDevices();

        Assert.Equal(["Cobble", "Wren"], devices
            .Where(d => d.FamilyId == families["Cobblewren Neighborhood"])
            .Select(d => d.Name));
        Assert.Equal(["Quail Path Tower"], devices
            .Where(d => d.FamilyId == families["Quail Path Tower"])
            .Select(d => d.Name));
        Assert.Equal(["El Farolito"], devices
            .Where(d => d.FamilyId == families["El Farolito"])
            .Select(d => d.Name));
        Assert.Equal(["Plumtree Acres"], devices
            .Where(d => d.FamilyId == families["Sandy Creek"])
            .Select(d => d.Name));

        var sandyCreek = devices.Single(d => d.FamilyId == families["Sandy Creek"]);
        Assert.Equal(29.8545056, sandyCreek.Latitude);
        Assert.Equal(-98.4081797, sandyCreek.Longitude);
        Assert.Equal(1087.808, sandyCreek.Elevation);
        Assert.Equal(1067.719, sandyCreek.WaterElevation);

        var cypressPoint = devices.Single(d => d.FamilyId == families["Mossback Point"]);
        Assert.Equal(1204.565, cypressPoint.Elevation);
        Assert.Equal(1184.212, cypressPoint.WaterElevation);

        var bigSprings = devices
            .Where(d => d.FamilyId == families["Tumbleseed Youth Ranch"])
            .ToArray();
        var expectedBigSprings = new[]
        {
            new { Name = "Tower 1", Latitude = 29.9552617, Longitude = -98.9143128, Elevation = 1400.842 },
            new { Name = "Tower 2", Latitude = 29.9550352, Longitude = -98.9138277, Elevation = 1393.963 },
            new { Name = "Tower 3", Latitude = 29.9548254, Longitude = -98.9133696, Elevation = 1394.596 },
            new { Name = "Tower 4", Latitude = 29.9547268, Longitude = -98.9127814, Elevation = 1395.789 },
        };

        Assert.Equal(expectedBigSprings.Length, bigSprings.Length);
        for (var i = 0; i < expectedBigSprings.Length; i++)
        {
            Assert.Equal(expectedBigSprings[i].Name, bigSprings[i].Name);
            Assert.Equal(expectedBigSprings[i].Latitude, bigSprings[i].Latitude);
            Assert.Equal(expectedBigSprings[i].Longitude, bigSprings[i].Longitude);
            Assert.Equal(expectedBigSprings[i].Elevation, bigSprings[i].Elevation);
            Assert.Equal(1373.381, bigSprings[i].WaterElevation);
        }
    }

    [Fact]
    public void GetRetiredDeviceIds_ContainsOnlyDevicesOmittedFromCurrentSeed()
    {
        var currentDeviceIds = SeedData.GetDevices().Select(d => d.Id).ToHashSet();

        Assert.Equal(9, SeedData.GetRetiredDeviceIds().Length);
        Assert.All(SeedData.GetRetiredDeviceIds(), id => Assert.DoesNotContain(id, currentDeviceIds));
    }
}
