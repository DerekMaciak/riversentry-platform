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

        Assert.Contains("River Inn", familyNames);
        Assert.Contains("Vista Camps", familyNames);
        Assert.Contains("Criders Rodeo and Dancehall", familyNames);
        Assert.Contains("Cypress Point", familyNames);
        Assert.Contains("Camp La Junta", familyNames);
        Assert.Contains("Camp Mystic", familyNames);
        Assert.Contains("Waltonia", familyNames);
        Assert.Contains("Sandy Creek", familyNames);
        Assert.Contains("Casa Bonita", familyNames);
        Assert.Contains("Pawnee Path Tower", familyNames);
        Assert.Contains("El Tambo", familyNames);
        Assert.Contains("Sherman Mills Neighborhood", familyNames);
        Assert.Contains("Texas Lions Camp", familyNames);
        Assert.Contains("Hope House", familyNames);
        Assert.Contains("Big Springs Youth Ranch", familyNames);
        Assert.DoesNotContain("Johnston Residence", familyNames);
        Assert.Equal(27, familyNames.Count);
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
        Assert.Equal(
            ["Tower 1", "Tower 7", "Tower 8", "Tower 9", "Tower 10", "Tower 11", "Tower 12", "Tower 13", "Tower 14", "Tower 15", "Tower 16", "Tower 17", "Tower 18", "Tower 19", "Tower 20", "Tower 23", "Tower 24", "Tower 25", "Tower 26"],
            guadalupeDevices.OrderBy(name => int.Parse(name[6..])));
    }

    [Fact]
    public void GetDevices_IncludesNewLocationsAndUpdatedDeviceNames()
    {
        var families = SeedData.GetFamilies().ToDictionary(f => f.Name, f => f.Id);
        var devices = SeedData.GetDevices();

        Assert.Equal(["Sherman", "Joan"], devices
            .Where(d => d.FamilyId == families["Sherman Mills Neighborhood"])
            .Select(d => d.Name));
        Assert.Equal(["Pawnee Path Tower"], devices
            .Where(d => d.FamilyId == families["Pawnee Path Tower"])
            .Select(d => d.Name));
        Assert.Equal(["El Tambo"], devices
            .Where(d => d.FamilyId == families["El Tambo"])
            .Select(d => d.Name));
        Assert.Equal(["Asher Acres"], devices
            .Where(d => d.FamilyId == families["Sandy Creek"])
            .Select(d => d.Name));

        var sandyCreek = devices.Single(d => d.FamilyId == families["Sandy Creek"]);
        Assert.Equal(30.57968091, sandyCreek.Latitude);
        Assert.Equal(-97.96548555, sandyCreek.Longitude);
        Assert.Equal(875.01, sandyCreek.Elevation);
        Assert.Equal(867.774, sandyCreek.WaterElevation);

        var cypressPoint = devices.Single(d => d.FamilyId == families["Cypress Point"]);
        Assert.Equal(1722.067, cypressPoint.Elevation);
        Assert.Equal(1693.215, cypressPoint.WaterElevation);

        var bigSprings = devices
            .Where(d => d.FamilyId == families["Big Springs Youth Ranch"])
            .ToArray();
        var expectedBigSprings = new[]
        {
            new { Name = "Tower 1", Latitude = 29.8426466, Longitude = -99.66659492, Elevation = 1784.73 },
            new { Name = "Tower 2", Latitude = 29.84253731, Longitude = -99.66618247, Elevation = 1782.693 },
            new { Name = "Tower 3", Latitude = 29.83547662, Longitude = -99.66124847, Elevation = 1790.257 },
            new { Name = "Tower 4", Latitude = 29.83306937, Longitude = -99.6612482, Elevation = 1787.377 },
        };

        Assert.Equal(expectedBigSprings.Length, bigSprings.Length);
        for (var i = 0; i < expectedBigSprings.Length; i++)
        {
            Assert.Equal(expectedBigSprings[i].Name, bigSprings[i].Name);
            Assert.Equal(expectedBigSprings[i].Latitude, bigSprings[i].Latitude);
            Assert.Equal(expectedBigSprings[i].Longitude, bigSprings[i].Longitude);
            Assert.Equal(expectedBigSprings[i].Elevation, bigSprings[i].Elevation);
            Assert.Equal(1763.213, bigSprings[i].WaterElevation);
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
