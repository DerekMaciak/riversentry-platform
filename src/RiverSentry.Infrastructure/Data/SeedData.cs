using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;

namespace RiverSentry.Infrastructure.Data;

public static class SeedData
{
    public static ProductType[] GetProductTypes() =>
    [
        new() { Id = 1, Code = "RS-1A", Name = "River Sentry 1A", Description = "Standard flood warning unit", IsActive = true, DisplayOrder = 1,
                ReportsState = false },
        new() { Id = 2, Code = "RS-1B", Name = "River Sentry 1B", Description = "Enhanced unit with upstream relay", IsActive = true, DisplayOrder = 2,
                HasWaterSensor = true, HasLights = true, HasSpeaker = true, HasBattery = true, HasCharger = true,
                HasWifi = true, HasCellular = true, ReportsState = true },

        // Types from docs/accounts-and-access-design.md. No Id: they are matched by code, and the
        // database assigns the number. Only capabilities the owner has stated are set; null is "not yet defined".
        // Cellular is optional hardware on every type that has it: true means a unit may have the modem.
        new() { Code = "RG-1A", Name = "River Guard residential flood warning", IsActive = true, DisplayOrder = 3,
                HasWaterSensor = false, HasLights = true, HasSpeaker = true, HasBattery = true, HasCharger = true,
                HasWifi = true, IsPublicByDefault = false },
        new() { Code = "CT-1A", Name = "Camp Tower", IsActive = true, DisplayOrder = 4,
                HasWaterSensor = false, HasLights = true, HasSpeaker = true, HasBattery = true, HasCharger = true,
                HasWifi = true, HasCellular = true },
        new() { Code = "CT-1B", Name = "City Tower", IsActive = true, DisplayOrder = 5,
                HasWaterSensor = false, HasLights = true, HasSpeaker = true, HasBattery = true, HasCharger = true,
                HasWifi = true, HasCellular = true },
        new() { Code = "CS-1A", Name = "Crossing Sentry low water warning", IsActive = true, DisplayOrder = 6 },
        new() { Code = "EW-1A", Name = "Early Warning remote high water sensor", IsActive = true, DisplayOrder = 7,
                HasWaterSensor = true, HasLights = false, HasSpeaker = false, HasBattery = true, HasCharger = true,
                HasWifi = true, HasCellular = true },
    ];

    private static readonly DateTime FamilyCreatedDate = new(2024, 2, 1, 0, 0, 0, DateTimeKind.Utc);

    public static Family[] GetFamilies() =>
    [
        new() { Id = Guid.Parse("11111111-1111-1111-1111-111111111101"), Name = "Camp Amberlight Guadalupe", Description = "Main campus on the Guadalupe River", IsActive = true, CreatedAt = FamilyCreatedDate },
        new() { Id = Guid.Parse("11111111-1111-1111-1111-111111111102"), Name = "Pebblewick Landing", Description = "Pebblewick Landing location", IsActive = true, CreatedAt = FamilyCreatedDate },
        new() { Id = Guid.Parse("11111111-1111-1111-1111-111111111103"), Name = "The Tin Otter Grill", Description = "The Tin Otter Grill location", IsActive = true, CreatedAt = FamilyCreatedDate },
        new() { Id = Guid.Parse("11111111-1111-1111-1111-111111111104"), Name = "Camp Larkspindle", Description = "Camp Larkspindle on the Guadalupe", IsActive = true, CreatedAt = FamilyCreatedDate },
        new() { Id = Guid.Parse("11111111-1111-1111-1111-111111111105"), Name = "Camp Amberlight Cypress Lake", Description = "Camp Amberlight Cypress Lake location", IsActive = true, CreatedAt = FamilyCreatedDate },
        new() { Id = Guid.Parse("11111111-1111-1111-1111-111111111106"), Name = "Camp Thistledown", Description = "Camp Thistledown location", IsActive = true, CreatedAt = FamilyCreatedDate },
        new() { Id = Guid.Parse("11111111-1111-1111-1111-111111111107"), Name = "Bluequill Ranch", Description = "Bluequill Ranch on the Guadalupe", IsActive = true, CreatedAt = FamilyCreatedDate },
        new() { Id = Guid.Parse("11111111-1111-1111-1111-111111111108"), Name = "Copperkettle Scout Ranch", Description = "Copperkettle Scout Ranch", IsActive = true, CreatedAt = FamilyCreatedDate },
        new() { Id = Guid.Parse("11111111-1111-1111-1111-111111111109"), Name = "Camp Fernwhistle", Description = "Camp Fernwhistle on the Guadalupe", IsActive = true, CreatedAt = FamilyCreatedDate },
        new() { Id = Guid.Parse("11111111-1111-1111-1111-111111111110"), Name = "Lanternhill Camp", Description = "Lanternhill Camp", IsActive = true, CreatedAt = FamilyCreatedDate },
        new() { Id = Guid.Parse("11111111-1111-1111-1111-111111111111"), Name = "Camp Brindlewood", Description = "Camp Brindlewood for Boys", IsActive = true, CreatedAt = FamilyCreatedDate },
        new() { Id = Guid.Parse("11111111-1111-1111-1111-111111111112"), Name = "Camp Marigold Fork", Description = "Camp Marigold Fork location", IsActive = true, CreatedAt = FamilyCreatedDate },
        new() { Id = Guid.Parse("11111111-1111-1111-1111-111111111113"), Name = "Drowsy Heron Inn", Description = "Drowsy Heron Inn location", IsActive = true, CreatedAt = FamilyCreatedDate },
        new() { Id = Guid.Parse("11111111-1111-1111-1111-111111111114"), Name = "Starling Camps", Description = "Starling Camps location", IsActive = true, CreatedAt = FamilyCreatedDate },
        new() { Id = Guid.Parse("11111111-1111-1111-1111-111111111115"), Name = "Pickled Boot Dancehall", Description = "Pickled Boot Dancehall location", IsActive = true, CreatedAt = FamilyCreatedDate },
        new() { Id = Guid.Parse("11111111-1111-1111-1111-111111111116"), Name = "Mossback Point", Description = "Mossback Point location", IsActive = true, CreatedAt = FamilyCreatedDate },
        new() { Id = Guid.Parse("11111111-1111-1111-1111-111111111117"), Name = "Camp Quillfeather", Description = "Camp Quillfeather location", IsActive = true, CreatedAt = FamilyCreatedDate },
        new() { Id = Guid.Parse("11111111-1111-1111-1111-111111111118"), Name = "Camp Amberlight", Description = "Camp Amberlight location", IsActive = true, CreatedAt = FamilyCreatedDate },
        new() { Id = Guid.Parse("11111111-1111-1111-1111-111111111119"), Name = "Willowmere", Description = "Willowmere location", IsActive = true, CreatedAt = FamilyCreatedDate },
        new() { Id = Guid.Parse("11111111-1111-1111-1111-111111111127"), Name = "Sandy Creek", Description = "Sandy Creek location", IsActive = true, CreatedAt = FamilyCreatedDate },
        new() { Id = Guid.Parse("11111111-1111-1111-1111-111111111121"), Name = "Casa Luneta", Description = "Casa Luneta location", IsActive = true, CreatedAt = FamilyCreatedDate },
        new() { Id = Guid.Parse("11111111-1111-1111-1111-111111111122"), Name = "Quail Path Tower", Description = "Quail Path Tower location", IsActive = true, CreatedAt = FamilyCreatedDate },
        new() { Id = Guid.Parse("11111111-1111-1111-1111-111111111123"), Name = "El Farolito", Description = "El Farolito location", IsActive = true, CreatedAt = FamilyCreatedDate },
        new() { Id = Guid.Parse("11111111-1111-1111-1111-111111111124"), Name = "Cobblewren Neighborhood", Description = "Cobblewren Neighborhood location", IsActive = true, CreatedAt = FamilyCreatedDate },
        new() { Id = Guid.Parse("11111111-1111-1111-1111-111111111125"), Name = "Camp Sunpetal", Description = "Camp Sunpetal location", IsActive = true, CreatedAt = FamilyCreatedDate },
        new() { Id = Guid.Parse("11111111-1111-1111-1111-111111111126"), Name = "Kindle House", Description = "Kindle House location", IsActive = true, CreatedAt = FamilyCreatedDate },
        new() { Id = Guid.Parse("11111111-1111-1111-1111-111111111128"), Name = "Tumbleseed Youth Ranch", Description = "Tumbleseed Youth Ranch location", IsActive = true, CreatedAt = FamilyCreatedDate },
    ];

    // Applied at startup by DatabaseSeeder, which skips records a person has edited.
    // All values MUST be static/deterministic - no DateTime.Now, Guid.NewGuid(), Random, etc.
    // Base install date for most devices
    private static readonly DateTime InstallDate = new(2024, 3, 15, 10, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime CreatedDate = new(2024, 3, 1, 0, 0, 0, DateTimeKind.Utc);

    // Recent install dates (within last 90 days relative to April 2026)
    private static readonly DateTime RecentInstall1 = new(2026, 3, 28, 10, 0, 0, DateTimeKind.Utc);  // ~8 days ago
    private static readonly DateTime RecentInstall2 = new(2026, 3, 15, 10, 0, 0, DateTimeKind.Utc);  // ~21 days ago
    private static readonly DateTime RecentInstall3 = new(2026, 2, 25, 10, 0, 0, DateTimeKind.Utc);  // ~39 days ago
    private static readonly DateTime RecentInstall4 = new(2026, 2, 10, 10, 0, 0, DateTimeKind.Utc);  // ~54 days ago
    private static readonly DateTime RecentInstall5 = new(2026, 1, 20, 10, 0, 0, DateTimeKind.Utc);  // ~75 days ago

    public static Device[] GetDevices()
    {
        var families = GetFamilies();
        Device[] devices =
        [
            // Camp Amberlight Guadalupe - 19 devices from updated spreadsheet
            CreateDevice("deadbeef-0000-0000-0001-000000000001", "TXGUACAGRS1A01A", "000101AABBCC", families[0].Id, -98.7099123, 29.9571966, 1295.611, RecentInstall1, "Main Bridge Sensor", waterElevation: 1271.458, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0001-000000000006", "TXGUACAGRS1A06A", "000106AABBCC", families[0].Id, -98.7103116, 29.9575532, null, waterElevation: 1271.458, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0001-000000000007", "TXGUACAGRS1A07A", "000107AABBCC", families[0].Id, -98.7108433, 29.9577454, null, waterElevation: 1271.458, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0001-000000000008", "TXGUACAGRS1A08A", "000108AABBCC", families[0].Id, -98.7122148, 29.958745, null, waterElevation: 1271.458, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0001-000000000009", "TXGUACAGRS1A09A", "000109AABBCC", families[0].Id, -98.7135511, 29.9601441, null, waterElevation: 1271.458, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0001-000000000010", "TXGUACAGRS1A10A", "00010AAABBCC", families[0].Id, -98.7123859, 29.959287, null, waterElevation: 1271.458, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0001-000000000011", "TXGUACAGRS1A11A", "00010BAABBCC", families[0].Id, -98.7129914, 29.9593968, null, waterElevation: 1271.458, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0001-000000000012", "TXGUACAGRS1A12A", "00010CAABBCC", families[0].Id, -98.7116672, 29.9584557, null, waterElevation: 1271.458, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0001-000000000013", "TXGUACAGRS1A13A", "00010DAABBCC", families[0].Id, -98.7111882, 29.9581267, null, waterElevation: 1271.458, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0001-000000000014", "TXGUACAGRS1A14A", "00010EAABBCC", families[0].Id, -98.7138607, 29.9600435, null, waterElevation: 1271.458, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0001-000000000015", "TXGUACAGRS1A15A", "00010FAABBCC", families[0].Id, -98.7132919, 29.9597954, null, waterElevation: 1271.458, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0001-000000000016", "TXGUACAGRS1A16A", "000110AABBCC", families[0].Id, -98.7148466, 29.9594195, null, waterElevation: 1271.458, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0001-000000000017", "TXGUACAGRS1A17A", "000111AABBCC", families[0].Id, -98.7155671, 29.9576635, null, waterElevation: 1271.458, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0001-000000000018", "TXGUACAGRS1A18A", "000112AABBCC", families[0].Id, -98.7151902, 29.9590793, null, waterElevation: 1271.458, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0001-000000000019", "TXGUACAGRS1A19A", "000113AABBCC", families[0].Id, -98.7152816, 29.958619, null, waterElevation: 1271.458, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0001-000000000022", "TXGUACAGRS1A22A", "000116AABBCC", families[0].Id, -98.7155117, 29.9581923, null, waterElevation: 1271.458, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0001-000000000023", "TXGUACAGRS1A23A", "000117AABBCC", families[0].Id, -98.7140932, 29.9598736, null, waterElevation: 1271.458, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0001-000000000024", "TXGUACAGRS1A24A", "000118AABBCC", families[0].Id, -98.7159192, 29.9571496, 1296.95, waterElevation: 1271.458, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0001-000000000025", "TXGUACAGRS1A25A", "000119AABBCC", families[0].Id, -98.7146024, 29.9598131, null, waterElevation: 1271.458, deriveWaterElevation: false),

            // Pebblewick Landing - 2 devices
            CreateDevice("deadbeef-0000-0000-0002-000000000001", "TXGUAPLRS1A01A", "000201AABBCC", families[1].Id, -98.5018167, 29.8797252, 1134.382, waterElevation: 1118.687, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0002-000000000002", "TXGUAPLRS1A02A", "000202AABBCC", families[1].Id, -98.502292, 29.8800351, 1137.841, waterElevation: 1118.687, deriveWaterElevation: false),

            // The Tin Otter Grill - 4 devices
            CreateDevice("deadbeef-0000-0000-0003-000000000001", "TXGUATOGRS1A01A", "000301AABBCC", families[2].Id, -98.5496326, 29.9048954, 1163.509, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0003-000000000002", "TXGUATOGRS1A02A", "000302AABBCC", families[2].Id, -98.5490609, 29.9049461, 1158.497, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0003-000000000003", "TXGUATOGRS1A03A", "000303AABBCC", families[2].Id, -98.5483983, 29.9047959, 1168.054, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0003-000000000004", "TXGUATOGRS1A04A", "000304AABBCC", families[2].Id, -98.5477363, 29.9049558, 1157.354, waterElevation: null, deriveWaterElevation: false),

            // Camp Larkspindle - 3 devices
            CreateDevice("deadbeef-0000-0000-0004-000000000001", "TXGUACLSRS1A01A", "000401AABBCC", families[3].Id, -98.5316549, 29.8823632, 1147.016, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0004-000000000002", "TXGUACLSRS1A02A", "000402AABBCC", families[3].Id, -98.531265, 29.8819473, 1141.237, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0004-000000000003", "TXGUACLSRS1A03A", "000403AABBCC", families[3].Id, -98.5313035, 29.8814103, 1142.974, waterElevation: null, deriveWaterElevation: false),

            // Camp Amberlight Cypress Lake - 4 devices
            CreateDevice("deadbeef-0000-0000-0005-000000000001", "TXGUACACLRS1A01A", "000501AABBCC", families[4].Id, -98.7472755, 29.9541778, 1303.4, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0005-000000000002", "TXGUACACLRS1A02A", "000502AABBCC", families[4].Id, -98.7475063, 29.9546029, 1311.972, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0005-000000000003", "TXGUACACLRS1A03A", "000503AABBCC", families[4].Id, -98.7484019, 29.9552922, 1310.311, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0005-000000000004", "TXGUACACLRS1A04A", "000504AABBCC", families[4].Id, -98.7479655, 29.9548829, 1297.61, waterElevation: null, deriveWaterElevation: false),

            // Camp Thistledown - 4 devices
            CreateDevice("deadbeef-0000-0000-0006-000000000001", "TXGUACTDRS1A01A", "000601AABBCC", families[5].Id, -98.4727742, 29.8746749, 1131.219, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0006-000000000002", "TXGUACTDRS1A02A", "000602AABBCC", families[5].Id, -98.4732679, 29.8743826, 1131.733, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0006-000000000003", "TXGUACTDRS1A03A", "000603AABBCC", families[5].Id, -98.4738608, 29.8743327, 1130.132, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0006-000000000004", "TXGUACTDRS1A04A", "000604AABBCC", families[5].Id, -98.4742361, 29.874076, 1123.47, waterElevation: null, deriveWaterElevation: false),

            // Bluequill Ranch - 6 devices (1 recent)
            CreateDevice("deadbeef-0000-0000-0007-000000000001", "TXGUABQRRS1A01A", "000701AABBCC", families[6].Id, -98.8967419, 29.9582792, 1386.471, RecentInstall3, "River Crossing North", waterElevation: 1363.904, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0007-000000000002", "TXGUABQRRS1A02A", "000702AABBCC", families[6].Id, -98.8973033, 29.9580709, 1388.918, waterElevation: 1363.904, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0007-000000000003", "TXGUABQRRS1A03A", "000703AABBCC", families[6].Id, -98.897623, 29.9576043, 1378.435, waterElevation: 1363.904, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0007-000000000004", "TXGUABQRRS1A04A", "000704AABBCC", families[6].Id, -98.8982575, 29.9574568, 1381.574, waterElevation: 1363.904, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0007-000000000005", "TXGUABQRRS1A05A", "000705AABBCC", families[6].Id, -98.8986787, 29.9570853, 1378.383, waterElevation: 1363.904, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0007-000000000006", "TXGUABQRRS1A06A", "000706AABBCC", families[6].Id, -98.899092, 29.9567305, 1389.168, waterElevation: 1363.904, deriveWaterElevation: false),

            // Copperkettle Scout Ranch - 9 devices (2 recent)
            CreateDevice("deadbeef-0000-0000-0008-000000000001", "TXGUACKSRRS1A01A", "000801AABBCC", families[7].Id, -98.8762453, 29.9584855, 1373.508, RecentInstall4, "Lodge Creek Sensor", waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0008-000000000002", "TXGUACKSRRS1A02A", "000802AABBCC", families[7].Id, -98.8765531, 29.9586845, 1373.246, RecentInstall5, "Campsite Delta", waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0008-000000000003", "TXGUACKSRRS1A03A", "000803AABBCC", families[7].Id, -98.8766832, 29.9592335, 1368.584, waterElevation: 1350.356, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0008-000000000004", "TXGUACKSRRS1A04A", "000804AABBCC", families[7].Id, -98.8782351, 29.9594508, 1368.008, waterElevation: 1350.356, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0008-000000000005", "TXGUACKSRRS1A05A", "000805AABBCC", families[7].Id, -98.87836, 29.9591563, 1361.137, waterElevation: 1350.356, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0008-000000000006", "TXGUACKSRRS1A06A", "000806AABBCC", families[7].Id, -98.8788995, 29.9597741, 1359.0, waterElevation: 1350.356, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0008-000000000007", "TXGUACKSRRS1A07A", "000807AABBCC", families[7].Id, -98.8786163, 29.9593299, 1366.701, waterElevation: 1350.356, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0008-000000000008", "TXGUACKSRRS1A08A", "000808AABBCC", families[7].Id, -98.8775548, 29.9596192, null, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0008-000000000009", "TXGUACKSRRS1A09A", "000809AABBCC", families[7].Id, -98.8756398, 29.958522, null, waterElevation: null, deriveWaterElevation: false),

            // Camp Fernwhistle - 2 devices
            CreateDevice("deadbeef-0000-0000-0009-000000000001", "TXGUACFWRS1A01A", "000901AABBCC", families[8].Id, -98.8221592, 29.9658554, 1353.107, waterElevation: 1328.896, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0009-000000000002", "TXGUACFWRS1A02A", "000902AABBCC", families[8].Id, -98.8226407, 29.9656334, 1354.925, waterElevation: 1328.896, deriveWaterElevation: false),

            // Lanternhill Camp - 2 devices
            CreateDevice("deadbeef-0000-0000-000a-000000000001", "TXGUALHCRS1A01A", "000A01AABBCC", families[9].Id, -98.7710477, 29.9484263, 1304.283, waterElevation: 1292.339, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000a-000000000002", "TXGUALHCRS1A02A", "000A02AABBCC", families[9].Id, -98.7714152, 29.9488045, 1314.724, waterElevation: 1292.339, deriveWaterElevation: false),

            // Camp Brindlewood - 7 devices
            CreateDevice("deadbeef-0000-0000-000b-000000000001", "TXGUACBWRS1A01A", "000B01AABBCC", families[10].Id, -98.6878064, 29.966305, 1279.216, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000b-000000000002", "TXGUACBWRS1A02A", "000B02AABBCC", families[10].Id, -98.6882187, 29.9666194, 1286.908, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000b-000000000003", "TXGUACBWRS1A03A", "000B03AABBCC", families[10].Id, -98.6886289, 29.9669058, 1279.0, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000b-000000000004", "TXGUACBWRS1A04A", "000B04AABBCC", families[10].Id, -98.6890831, 29.9672023, 1283.563, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000b-000000000005", "TXGUACBWRS1A05A", "000B05AABBCC", families[10].Id, -98.6902815, 29.9681671, 1280.445, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000b-000000000006", "TXGUACBWRS1A06A", "000B06AABBCC", families[10].Id, -98.6893629, 29.9676605, 1281.299, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000b-000000000007", "TXGUACBWRS1A07A", "000B07AABBCC", families[10].Id, -98.689958, 29.9677983, 1291.816, waterElevation: null, deriveWaterElevation: false),

            // Camp Marigold Fork - 12 devices
            CreateDevice("deadbeef-0000-0000-000c-000000000001", "TXGUACMFRS1A01A", "000C01AABBCC", families[11].Id, -98.6687111, 29.9107095, 1248.528, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000c-000000000002", "TXGUACMFRS1A02A", "000C02AABBCC", families[11].Id, -98.6691205, 29.910371, 1236.887, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000c-000000000003", "TXGUACMFRS1A03A", "000C03AABBCC", families[11].Id, -98.6692845, 29.9098614, 1237.562, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000c-000000000004", "TXGUACMFRS1A04A", "000C04AABBCC", families[11].Id, -98.6716609, 29.9071546, 1245.279, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000c-000000000005", "TXGUACMFRS1A05A", "000C05AABBCC", families[11].Id, -98.6720573, 29.906764, 1238.623, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000c-000000000006", "TXGUACMFRS1A06A", "000C06AABBCC", families[11].Id, -98.6724848, 29.9063958, 1238.133, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000c-000000000007", "TXGUACMFRS1A07A", "000C07AABBCC", families[11].Id, -98.6707523, 29.9077542, 1234.789, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000c-000000000008", "TXGUACMFRS1A08A", "000C08AABBCC", families[11].Id, -98.6703167, 29.9081876, 1235.04, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000c-000000000009", "TXGUACMFRS1A09A", "000C09AABBCC", families[11].Id, -98.6702894, 29.9088291, 1242.429, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000c-000000000010", "TXGUACMFRS1A10A", "000C0AAABBCC", families[11].Id, -98.6700519, 29.9092668, 1237.334, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000c-000000000011", "TXGUACMFRS1A11A", "000C0BAABBCC", families[11].Id, -98.6697639, 29.9096252, 1242.708, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000c-000000000012", "TXGUACMFRS1A12A", "000C0CAABBCC", families[11].Id, -98.6711799, 29.9074431, null, waterElevation: null, deriveWaterElevation: false),

            // Drowsy Heron Inn - 4 devices
            CreateDevice("deadbeef-0000-0000-000d-000000000001", "TXGUADHIRS1A01A", "000D01AABBCC", families[12].Id, -98.8154939, 29.9684474, null, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000d-000000000002", "TXGUADHIRS1A02A", "000D02AABBCC", families[12].Id, -98.8158123, 29.9686657, null, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000d-000000000003", "TXGUADHIRS1A03A", "000D03AABBCC", families[12].Id, -98.816494, 29.968821, null, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000d-000000000004", "TXGUADHIRS1A04A", "000D04AABBCC", families[12].Id, -98.8160554, 29.9688921, null, waterElevation: null, deriveWaterElevation: false),

            // Starling Camps - 6 devices
            CreateDevice("deadbeef-0000-0000-000e-000000000001", "TXGUASCRS1A01A", "000E01AABBCC", families[13].Id, -98.5714783, 29.8810454, null, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000e-000000000002", "TXGUASCRS1A02A", "000E02AABBCC", families[13].Id, -98.5715126, 29.8815759, null, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000e-000000000003", "TXGUASCRS1A03A", "000E03AABBCC", families[13].Id, -98.5711311, 29.8820418, null, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000e-000000000004", "TXGUASCRS1A04A", "000E04AABBCC", families[13].Id, -98.570975, 29.8825952, null, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000e-000000000005", "TXGUASCRS1A05A", "000E05AABBCC", families[13].Id, -98.570768, 29.8831167, null, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000e-000000000006", "TXGUASCRS1A06A", "000E06AABBCC", families[13].Id, -98.5701532, 29.8833578, null, waterElevation: null, deriveWaterElevation: false),

            // Pickled Boot Dancehall - 1 device
            CreateDevice("deadbeef-0000-0000-000f-000000000001", "TXGUAPBDRS1A01A", "000F01AABBCC", families[14].Id, -98.6825074, 29.953292, null, waterElevation: null, deriveWaterElevation: false),

            // Mossback Point - 1 device
            CreateDevice("deadbeef-0000-0000-0010-000000000001", "TXGUAMPRS1A01A", "001001AABBCC", families[15].Id, -98.6144896, 29.9226094, 1204.565, waterElevation: 1184.212, deriveWaterElevation: false),

            // Camp Quillfeather - 5 devices
            CreateDevice("deadbeef-0000-0000-0011-000000000001", "TXGUACQFRS1A01A", "001101AABBCC", families[16].Id, -98.6280508, 29.8936878, null, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0011-000000000002", "TXGUACQFRS1A02A", "001102AABBCC", families[16].Id, -98.6274457, 29.8940654, null, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0011-000000000003", "TXGUACQFRS1A03A", "001103AABBCC", families[16].Id, -98.6273839, 29.8944911, null, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0011-000000000004", "TXGUACQFRS1A04A", "001104AABBCC", families[16].Id, -98.6270266, 29.8945198, null, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0011-000000000005", "TXGUACQFRS1A05A", "001105AABBCC", families[16].Id, -98.6266587, 29.8947044, null, waterElevation: null, deriveWaterElevation: false),

            // Camp Amberlight - 1 device
            CreateDevice("deadbeef-0000-0000-0012-000000000001", "TXGUACAMRS1A01A", "001201AABBCC", families[17].Id, -98.7958711, 29.9589661, null, waterElevation: null, deriveWaterElevation: false),

            // Willowmere - 3 devices
            CreateDevice("deadbeef-0000-0000-0013-000000000002", "TXGUAWMRS1A02A", "001302AABBCC", families[18].Id, -98.6058236, 29.8902634, 1194.486, waterElevation: 1168.611, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0013-000000000003", "TXGUAWMRS1A03A", "001303AABBCC", families[18].Id, -98.605744, 29.8892223, 1191.755, waterElevation: 1168.611, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0013-000000000001", "TXGUAWMRS1A01A", "001301AABBCC", families[18].Id, -98.6055018, 29.8897362, 1186.99, waterElevation: 1168.611, deriveWaterElevation: false),

            // Sandy Creek - 1 device
            CreateDevice("deadbeef-0000-0000-001b-000000000001", "Plumtree Acres", "001B01AABBCC", families[19].Id, -98.4081797, 29.8545056, 1087.808, waterElevation: 1067.719, deriveWaterElevation: false),

            // Casa Luneta - 2 devices
            CreateDevice("deadbeef-0000-0000-0015-000000000001", "Tower 1", "001501AABBCC", families[20].Id, -98.6590854, 29.8991975, 1237.906, waterElevation: 1213.059, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0015-000000000002", "Tower 2", "001502AABBCC", families[20].Id, -98.659441, 29.8988309, 1239.269, waterElevation: 1213.059, deriveWaterElevation: false),

            // Quail Path Tower - 1 device
            CreateDevice("deadbeef-0000-0000-0016-000000000001", "Quail Path Tower", "001601AABBCC", families[21].Id, -98.6738927, 29.9312759, 1262.578, waterElevation: 1237.82, deriveWaterElevation: false),

            // El Farolito - 1 device
            CreateDevice("deadbeef-0000-0000-0017-000000000001", "El Farolito", "001701AABBCC", families[22].Id, -98.8479322, 29.9640881, 1355.681, waterElevation: 1340.421, deriveWaterElevation: false),

            // Cobblewren Neighborhood - 2 devices
            CreateDevice("deadbeef-0000-0000-0018-000000000001", "Cobble", "001801AABBCC", families[23].Id, -98.5939952, 29.9063553, 1181.504, waterElevation: 1160.301, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0018-000000000002", "Wren", "001802AABBCC", families[23].Id, -98.5940091, 29.9069187, 1188.497, waterElevation: 1160.301, deriveWaterElevation: false),

            // Camp Sunpetal - 2 devices
            CreateDevice("deadbeef-0000-0000-0019-000000000001", "Tower 1", "001901AABBCC", families[24].Id, -98.440527, 29.8741575, null, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0019-000000000002", "Tower 2", "001902AABBCC", families[24].Id, -98.4409593, 29.8741947, null, waterElevation: null, deriveWaterElevation: false),

            // Kindle House - 1 device
            CreateDevice("deadbeef-0000-0000-001a-000000000001", "Tower 1", "001A01AABBCC", families[25].Id, -98.4363196, 29.8705724, null, waterElevation: null, deriveWaterElevation: false),

            // Tumbleseed Youth Ranch - 4 devices
            CreateDevice("deadbeef-0000-0000-001c-000000000001", "Tower 1", "001C01AABBCC", families[26].Id, -98.9143128, 29.9552617, 1400.842, waterElevation: 1373.381, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-001c-000000000002", "Tower 2", "001C02AABBCC", families[26].Id, -98.9138277, 29.9550352, 1393.963, waterElevation: 1373.381, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-001c-000000000003", "Tower 3", "001C03AABBCC", families[26].Id, -98.9133696, 29.9548254, 1394.596, waterElevation: 1373.381, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-001c-000000000004", "Tower 4", "001C04AABBCC", families[26].Id, -98.9127814, 29.9547268, 1395.789, waterElevation: 1373.381, deriveWaterElevation: false),
        ];

        // The spreadsheet's device names are human-facing tower labels. Keep the existing
        // seed IDs and MAC addresses stable while applying those names to matched rows.
        string[] spreadsheetNames =
        [
            "Tower 1", "Tower 7", "Tower 8", "Tower 9", "Tower 10", "Tower 11", "Tower 12", "Tower 13", "Tower 14", "Tower 15",
            "Tower 16", "Tower 17", "Tower 18", "Tower 19", "Tower 20", "Tower 23", "Tower 24", "Tower 25", "Tower 26",
            "Tower 1", "Tower 2",
            "Tower 1", "Tower 2", "Tower 3", "Tower 4",
            "Tower 1", "Tower 2", "Tower 3",
            "Tower 1", "Tower 2", "Tower 3", "Tower 4",
            "Tower 1", "Tower 2", "Tower 3", "Tower 4",
            "Tower 1", "Tower 2", "Tower 3", "Tower 4", "Tower 5", "Tower 6",
            "Tower 1", "Tower 2", "Tower 3", "Tower 4", "Tower 5", "Tower 6", "Tower 7", "Tower 8", "Tower 9",
            "Tower 1", "Tower 2",
            "Tower 1", "Tower 2",
            "Tower 1", "Tower 2", "Tower 3", "Tower 4", "Tower 5", "Tower 6", "Tower 7",
            "Tower 1", "Tower 2", "Tower 3", "Tower 4", "Tower 5", "Tower 6", "Tower 7", "Tower 8", "Tower 9", "Tower 10", "Tower 11", "Tower 12",
            "Tower 1", "Tower 2", "Tower 3", "Tower 4",
            "Tower 1", "Tower 2", "Tower 3", "Tower 4", "Tower 5", "Tower 6",
            "Tower 1",
            "Tower 1",
            "Tower 1", "Tower 2", "Tower 3", "Tower 4", "Tower 5",
            "Tower 1",
            "Tower 2", "Tower 3", "Tower 1",
        ];

        (double Longitude, double Latitude, double? Elevation, double? WaterElevation)[] spreadsheetLocations =
        [
            (-98.7099123, 29.9571966, 1295.611, 1271.458),
            (-98.7103116, 29.9575532, null, 1271.458),
            (-98.7108433, 29.9577454, null, 1271.458),
            (-98.7122148, 29.958745, null, 1271.458),
            (-98.7135511, 29.9601441, null, 1271.458),
            (-98.7123859, 29.959287, null, 1271.458),
            (-98.7129914, 29.9593968, null, 1271.458),
            (-98.7116672, 29.9584557, null, 1271.458),
            (-98.7111882, 29.9581267, null, 1271.458),
            (-98.7138607, 29.9600435, null, 1271.458),
            (-98.7132919, 29.9597954, null, 1271.458),
            (-98.7148466, 29.9594195, null, 1271.458),
            (-98.7155671, 29.9576635, null, 1271.458),
            (-98.7151902, 29.9590793, null, 1271.458),
            (-98.7152816, 29.958619, null, 1271.458),
            (-98.7155117, 29.9581923, null, 1271.458),
            (-98.7140932, 29.9598736, null, 1271.458),
            (-98.7159192, 29.9571496, 1296.95, 1271.458),
            (-98.7146024, 29.9598131, null, 1271.458),
            (-98.5018167, 29.8797252, 1134.382, 1118.687),
            (-98.502292, 29.8800351, 1137.841, 1118.687),
            (-98.5496326, 29.9048954, 1163.509, null),
            (-98.5490609, 29.9049461, 1158.497, null),
            (-98.5483983, 29.9047959, 1168.054, null),
            (-98.5477363, 29.9049558, 1157.354, null),
            (-98.5316549, 29.8823632, 1147.016, null),
            (-98.531265, 29.8819473, 1141.237, null),
            (-98.5313035, 29.8814103, 1142.974, null),
            (-98.7472755, 29.9541778, 1303.4, null),
            (-98.7475063, 29.9546029, 1311.972, null),
            (-98.7484019, 29.9552922, 1310.311, null),
            (-98.7479655, 29.9548829, 1297.61, null),
            (-98.4727742, 29.8746749, 1131.219, null),
            (-98.4732679, 29.8743826, 1131.733, null),
            (-98.4738608, 29.8743327, 1130.132, null),
            (-98.4742361, 29.874076, 1123.47, null),
            (-98.8967419, 29.9582792, 1386.471, 1363.904),
            (-98.8973033, 29.9580709, 1388.918, 1363.904),
            (-98.897623, 29.9576043, 1378.435, 1363.904),
            (-98.8982575, 29.9574568, 1381.574, 1363.904),
            (-98.8986787, 29.9570853, 1378.383, 1363.904),
            (-98.899092, 29.9567305, 1389.168, 1363.904),
            (-98.8762453, 29.9584855, 1373.508, null),
            (-98.8765531, 29.9586845, 1373.246, null),
            (-98.8766832, 29.9592335, 1368.584, 1350.356),
            (-98.8782351, 29.9594508, 1368.008, 1350.356),
            (-98.87836, 29.9591563, 1361.137, 1350.356),
            (-98.8788995, 29.9597741, 1359.0, 1350.356),
            (-98.8786163, 29.9593299, 1366.701, 1350.356),
            (-98.8775548, 29.9596192, null, null),
            (-98.8756398, 29.958522, null, null),
            (-98.8221592, 29.9658554, 1353.107, 1328.896),
            (-98.8226407, 29.9656334, 1354.925, 1328.896),
            (-98.7710477, 29.9484263, 1304.283, 1292.339),
            (-98.7714152, 29.9488045, 1314.724, 1292.339),
            (-98.6878064, 29.966305, 1279.216, null),
            (-98.6882187, 29.9666194, 1286.908, null),
            (-98.6886289, 29.9669058, 1279.0, null),
            (-98.6890831, 29.9672023, 1283.563, null),
            (-98.6902815, 29.9681671, 1280.445, null),
            (-98.6893629, 29.9676605, 1281.299, null),
            (-98.689958, 29.9677983, 1291.816, null),
            (-98.6687111, 29.9107095, 1248.528, null),
            (-98.6691205, 29.910371, 1236.887, null),
            (-98.6692845, 29.9098614, 1237.562, null),
            (-98.6716609, 29.9071546, 1245.279, null),
            (-98.6720573, 29.906764, 1238.623, null),
            (-98.6724848, 29.9063958, 1238.133, null),
            (-98.6707523, 29.9077542, 1234.789, null),
            (-98.6703167, 29.9081876, 1235.04, null),
            (-98.6702894, 29.9088291, 1242.429, null),
            (-98.6700519, 29.9092668, 1237.334, null),
            (-98.6697639, 29.9096252, 1242.708, null),
            (-98.6711799, 29.9074431, null, null),
            (-98.8154939, 29.9684474, null, null),
            (-98.8158123, 29.9686657, null, null),
            (-98.816494, 29.968821, null, null),
            (-98.8160554, 29.9688921, null, null),
            (-98.5714783, 29.8810454, null, null),
            (-98.5715126, 29.8815759, null, null),
            (-98.5711311, 29.8820418, null, null),
            (-98.570975, 29.8825952, null, null),
            (-98.570768, 29.8831167, null, null),
            (-98.5701532, 29.8833578, null, null),
            (-98.6825074, 29.953292, null, null),
            (-98.6144896, 29.9226094, 1204.565, 1184.212),
            (-98.6280508, 29.8936878, null, null),
            (-98.6274457, 29.8940654, null, null),
            (-98.6273839, 29.8944911, null, null),
            (-98.6270266, 29.8945198, null, null),
            (-98.6266587, 29.8947044, null, null),
            (-98.7958711, 29.9589661, null, null),
            (-98.6058236, 29.8902634, 1194.486, 1168.611),
            (-98.605744, 29.8892223, 1191.755, 1168.611),
            (-98.6055018, 29.8897362, 1186.99, 1168.611),
        ];

        for (var i = 0; i < spreadsheetNames.Length; i++)
        {
            var source = spreadsheetLocations[i];
            devices[i].Name = spreadsheetNames[i];
            devices[i].Longitude = source.Longitude;
            devices[i].Latitude = source.Latitude;
            devices[i].Elevation = source.Elevation;
            devices[i].Altitude = source.Elevation * 0.3048;
            devices[i].WaterElevation = source.WaterElevation;
            devices[i].HeightAboveWater = source.Elevation.HasValue && source.WaterElevation.HasValue
                ? source.Elevation.Value - source.WaterElevation.Value
                : null;
        }

        return devices;
    }

    public static Guid[] GetRetiredDeviceIds() =>
    [
        // Camp Amberlight Guadalupe devices omitted from the updated source spreadsheet.
        Guid.Parse("deadbeef-0000-0000-0001-000000000002"),
        Guid.Parse("deadbeef-0000-0000-0001-000000000003"),
        Guid.Parse("deadbeef-0000-0000-0001-000000000004"),
        Guid.Parse("deadbeef-0000-0000-0001-000000000005"),
        Guid.Parse("deadbeef-0000-0000-0001-000000000020"),
        Guid.Parse("deadbeef-0000-0000-0001-000000000021"),
        Guid.Parse("deadbeef-0000-0000-0001-000000000026"),
        Guid.Parse("deadbeef-0000-0000-0001-000000000027"),
        // Maplewink Residence was removed from the latest source spreadsheet.
        Guid.Parse("deadbeef-0000-0000-0014-000000000001"),
    ];

    private static Device CreateDevice(
        string id,
        string name,
        string mac,
        Guid familyId,
        double lon,
        double lat,
        double? elevation,
        DateTime? installedAt = null,
        string? locationDesc = null,
        double? waterElevation = null,
        bool deriveWaterElevation = true)
    {
        var resolvedWaterElevation = waterElevation
            ?? (deriveWaterElevation && elevation.HasValue ? elevation.Value - 15 : null);

        return new()
        {
            Id = Guid.Parse(id),
            Name = name,
            MacAddress = mac,
            ProductTypeId = 1, // RS-1A
            FamilyId = familyId,
            Longitude = lon,
            Latitude = lat,
            Altitude = elevation * 0.3048, // Convert feet to meters
            Elevation = elevation,
            WaterElevation = resolvedWaterElevation,
            HeightAboveWater = elevation.HasValue && resolvedWaterElevation.HasValue
                ? elevation.Value - resolvedWaterElevation.Value
                : null,
            LocationDescription = locationDesc,
            State = DeviceState.Armed,
            // These are installed towers, listed before registration was required.
            GrandfatheredAt = CreatedDate,
            IsOnline = true,
            FirmwareVersion = "1.0.0",
            HardwareVersion = "1.0.0",
            InstalledAt = installedAt ?? InstallDate,
            LastServiceAt = installedAt ?? InstallDate,
            CreatedAt = CreatedDate,
        };
    }
}
