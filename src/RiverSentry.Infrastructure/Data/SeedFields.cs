using RiverSentry.Domain.Entities;

namespace RiverSentry.Infrastructure.Data;

/// <summary>
/// The properties startup seeding writes. A person changing any of them marks the record as theirs.
/// Everything else (state, last heard from, keys, ...) is runtime data seeding never touches.
/// </summary>
internal static class SeedFields
{
    private static readonly IReadOnlyDictionary<Type, string[]> ByType = new Dictionary<Type, string[]>
    {
        [typeof(Device)] =
        [
            nameof(Device.Name), nameof(Device.MacAddress), nameof(Device.ProductTypeId), nameof(Device.FamilyId),
            nameof(Device.Latitude), nameof(Device.Longitude), nameof(Device.Altitude), nameof(Device.Elevation),
            nameof(Device.WaterElevation), nameof(Device.HeightAboveWater), nameof(Device.LocationDescription),
            nameof(Device.InstalledAt)
        ],
        [typeof(Family)] =
        [
            nameof(Family.Name), nameof(Family.Description), nameof(Family.ContactEmail), nameof(Family.ContactPhone),
            nameof(Family.Address), nameof(Family.WebsiteUrl), nameof(Family.LogoUrl), nameof(Family.IsActive)
        ],
        [typeof(ProductType)] =
        [
            nameof(ProductType.Name), nameof(ProductType.Description), nameof(ProductType.IsActive),
            nameof(ProductType.DisplayOrder), nameof(ProductType.HasWaterSensor), nameof(ProductType.HasLights),
            nameof(ProductType.HasSpeaker), nameof(ProductType.HasBattery), nameof(ProductType.HasCharger),
            nameof(ProductType.HasWifi), nameof(ProductType.HasCellular), nameof(ProductType.ImageRef),
            nameof(ProductType.IsPublicByDefault), nameof(ProductType.ReportsState)
        ]
    };

    public static string[] For(Type type) => ByType.TryGetValue(type, out var fields) ? fields : [];
}
