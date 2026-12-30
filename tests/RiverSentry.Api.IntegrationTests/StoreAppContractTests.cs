using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RiverSentry.Domain.Enums;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Api.IntegrationTests;

/// <summary>
/// Section 1 of docs/mobile-app-compatibility.md: the published store app calls GET /api/devices
/// with its own compiled copy of DeviceDto. A failure here means the store app may break.
/// Adding a new property is allowed; renaming, removing or retyping one is not.
/// </summary>
[Collection(ApiCollection.Name)]
public class StoreAppContractTests(ApiFixture api)
{
    private enum Kind { Text, Guid, Timestamp, Number, Integer, Boolean }

    private sealed record Field(string Name, Kind Kind, bool Nullable = false);

    private static readonly Field[] DeviceFields =
    [
        new("id", Kind.Guid),
        new("name", Kind.Text),
        new("productTypeCode", Kind.Text, true),
        new("productTypeName", Kind.Text, true),
        new("familyName", Kind.Text, true),
        new("latitude", Kind.Number),
        new("longitude", Kind.Number),
        new("altitude", Kind.Number, true),
        new("elevation", Kind.Number, true),
        new("waterElevation", Kind.Number, true),
        new("heightAboveWater", Kind.Number, true),
        new("locationDescription", Kind.Text, true),
        new("notes", Kind.Text, true),
        new("state", Kind.Integer),
        new("isOnline", Kind.Boolean),
        new("lastStatusAt", Kind.Timestamp, true),
        new("lastCommunicationCheckAt", Kind.Timestamp, true),
        new("installedDate", Kind.Timestamp, true),
        new("firmwareVersion", Kind.Text, true),
        new("hardwareVersion", Kind.Text, true),
        new("isAlarming", Kind.Boolean),
    ];

    private async Task<JsonElement> GetDevicesAsync()
    {
        // A bare client: no token, no API key, no extra headers.
        using var response = await api.CreateClient().GetAsync("/api/devices");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    private static JsonElement Find(JsonElement devices, Guid id) =>
        devices.EnumerateArray().Single(d => d.GetProperty("id").GetGuid() == id);

    private static void AssertType(JsonElement device, Field field)
    {
        Assert.True(device.TryGetProperty(field.Name, out var value), $"Property '{field.Name}' is missing.");
        if (value.ValueKind == JsonValueKind.Null)
        {
            Assert.True(field.Nullable, $"Property '{field.Name}' must not be null.");
            return;
        }

        var ok = field.Kind switch
        {
            Kind.Text => value.ValueKind == JsonValueKind.String,
            Kind.Guid => value.ValueKind == JsonValueKind.String && value.TryGetGuid(out _),
            Kind.Timestamp => value.ValueKind == JsonValueKind.String && value.TryGetDateTime(out _),
            Kind.Number => value.ValueKind == JsonValueKind.Number,
            Kind.Integer => value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out _),
            Kind.Boolean => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
            _ => false
        };
        Assert.True(ok, $"Property '{field.Name}' should be {field.Kind} but is {value.ValueKind}: {value}");
    }

    [Fact]
    public async Task Device_list_is_a_bare_unpaged_array()
    {
        var devices = await GetDevicesAsync();

        Assert.Equal(JsonValueKind.Array, devices.ValueKind);
        var stored = await api.WithDbAsync(db => db.Devices.CountAsync());
        Assert.Equal(stored, devices.GetArrayLength());
        Assert.True(stored > 9, "The seeded towers should be present as well as the test towers.");
    }

    [Fact]
    public async Task Every_device_has_the_frozen_property_names_and_types()
    {
        var devices = await GetDevicesAsync();

        foreach (var device in devices.EnumerateArray())
            foreach (var field in DeviceFields)
                AssertType(device, field);
    }

    [Fact]
    public async Task Filled_optional_properties_keep_their_types()
    {
        var full = Find(await GetDevicesAsync(), api.FullDeviceId);

        // Notes keeps its name and type but is never sent to anonymous callers.
        Assert.Equal(JsonValueKind.Null, full.GetProperty("notes").ValueKind);
        foreach (var field in DeviceFields.Where(f => f.Name != "notes"))
        {
            Assert.NotEqual(JsonValueKind.Null, full.GetProperty(field.Name).ValueKind);
            AssertType(full, field);
        }
    }

    [Fact]
    public async Task Empty_optional_properties_are_sent_as_null_not_left_out()
    {
        var bare = Find(await GetDevicesAsync(), api.BareDeviceId);

        foreach (var field in DeviceFields.Where(f => f.Nullable && !f.Name.StartsWith("productType")))
            Assert.Equal(JsonValueKind.Null, bare.GetProperty(field.Name).ValueKind);
    }

    [Fact]
    public void DeviceState_values_are_unchanged()
    {
        var actual = Enum.GetValues<DeviceState>().Select(s => $"{(int)s}={s}");

        // A new value needs a store release first: the app has no pin or colour for it.
        Assert.Equal(
            ["0=Unknown", "1=Armed", "2=AlarmWater", "3=AlarmUpstream", "4=AlarmSilent", "5=AlarmDrill", "6=Offline"],
            actual);
    }

    [Fact]
    public async Task An_RS1A_is_armed_as_it_has_always_been()
    {
        // The bare tower is an RS-1A with no state stored and never heard from.
        var bare = Find(await GetDevicesAsync(), api.BareDeviceId);

        Assert.Equal((int)DeviceState.Armed, bare.GetProperty("state").GetInt32());
        Assert.False(bare.GetProperty("isAlarming").GetBoolean());
    }

    [Fact]
    public async Task Seeded_towers_are_RS1A_armed_online_and_listed()
    {
        var devices = await GetDevicesAsync();

        foreach (var seed in SeedData.GetDevices())
        {
            var device = Find(devices, seed.Id);
            Assert.Equal("RS-1A", device.GetProperty("productTypeCode").GetString());
            Assert.Equal((int)DeviceState.Armed, device.GetProperty("state").GetInt32());
            Assert.True(device.GetProperty("isOnline").GetBoolean());
        }
    }

    [Fact]
    public async Task A_reporting_tower_never_heard_from_is_unknown_and_not_online()
    {
        var tower = Database.NewDevice("NEVER0000001");
        tower.State = DeviceState.Armed;
        tower.IsOnline = true;
        await api.WithDbAsync(db => { db.Add(tower); return db.SaveChangesAsync(); });
        try
        {
            var device = Find(await GetDevicesAsync(), tower.Id);

            Assert.Equal((int)DeviceState.Unknown, device.GetProperty("state").GetInt32());
            Assert.False(device.GetProperty("isOnline").GetBoolean());
        }
        finally
        {
            await api.WithDbAsync(db => db.Devices.Where(d => d.Id == tower.Id).ExecuteDeleteAsync());
        }
    }

    [Theory]
    [InlineData(DeviceState.Unknown, 0, false)]
    [InlineData(DeviceState.Armed, 1, false)]
    [InlineData(DeviceState.AlarmWater, 2, true)]
    [InlineData(DeviceState.AlarmUpstream, 3, true)]
    [InlineData(DeviceState.AlarmSilent, 4, true)]
    [InlineData(DeviceState.AlarmDrill, 5, true)]
    [InlineData(DeviceState.Offline, 6, false)]
    public async Task State_is_sent_as_its_integer(DeviceState state, int wire, bool alarming)
    {
        var device = Find(await GetDevicesAsync(), api.DeviceByState[state]);

        Assert.Equal(JsonValueKind.Number, device.GetProperty("state").ValueKind);
        Assert.Equal(wire, device.GetProperty("state").GetInt32());
        Assert.Equal(alarming, device.GetProperty("isAlarming").GetBoolean());
    }
}
