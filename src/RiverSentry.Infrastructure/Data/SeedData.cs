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
            CreateDevice("deadbeef-0000-0000-0001-000000000001", "TXGUACAGRS1A01A", "000101AABBCC", families[0].Id, -99.3694744, 30.0099782, 805.232, RecentInstall1, "Main Bridge Sensor", waterElevation: 795.475, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0001-000000000006", "TXGUACAGRS1A06A", "000106AABBCC", families[0].Id, -99.37034405, 30.00968917, 807.596, waterElevation: 795.475, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0001-000000000007", "TXGUACAGRS1A07A", "000107AABBCC", families[0].Id, -99.37063273, 30.00960792, 806.325, waterElevation: 795.475, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0001-000000000008", "TXGUACAGRS1A08A", "000108AABBCC", families[0].Id, -99.37101099, 30.00944751, 808.124, waterElevation: 795.475, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0001-000000000009", "TXGUACAGRS1A09A", "000109AABBCC", families[0].Id, -99.37160044, 30.00912241, 811.231, waterElevation: 795.475, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0001-000000000010", "TXGUACAGRS1A10A", "00010AAABBCC", families[0].Id, -99.37197293, 30.0097887, 819.902, waterElevation: 795.475, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0001-000000000011", "TXGUACAGRS1A11A", "00010BAABBCC", families[0].Id, -99.37216845, 30.0098596, 825.298, waterElevation: 795.475, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0001-000000000012", "TXGUACAGRS1A12A", "00010CAABBCC", families[0].Id, -99.37238914, 30.00997181, 826.696, waterElevation: 795.475, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0001-000000000013", "TXGUACAGRS1A13A", "00010DAABBCC", families[0].Id, -99.37238909, 30.00997181, 826.691, waterElevation: 795.475, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0001-000000000014", "TXGUACAGRS1A14A", "00010EAABBCC", families[0].Id, -99.37242419, 30.00934914, 826.945, waterElevation: 795.475, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0001-000000000015", "TXGUACAGRS1A15A", "00010FAABBCC", families[0].Id, -99.37199326, 30.00958637, 825.074, waterElevation: 795.475, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0001-000000000016", "TXGUACAGRS1A16A", "000110AABBCC", families[0].Id, -99.37240688, 30.00863478, 816.201, waterElevation: 795.475, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0001-000000000017", "TXGUACAGRS1A17A", "000111AABBCC", families[0].Id, -99.37280102, 30.00830106, 817.741, waterElevation: 795.475, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0001-000000000018", "TXGUACAGRS1A18A", "000112AABBCC", families[0].Id, -99.37127382, 30.00809114, 815.109, waterElevation: 795.475, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0001-000000000019", "TXGUACAGRS1A19A", "000113AABBCC", families[0].Id, -99.37110596, 30.00778961, 817.479, waterElevation: 795.475, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0001-000000000022", "TXGUACAGRS1A22A", "000116AABBCC", families[0].Id, -99.37068589, 30.00759065, 785.946, waterElevation: 795.475, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0001-000000000023", "TXGUACAGRS1A23A", "000117AABBCC", families[0].Id, -99.36753384, 30.00736011, 788.788, waterElevation: 795.475, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0001-000000000024", "TXGUACAGRS1A24A", "000118AABBCC", families[0].Id, -99.3749444, 30.006568, 770.608, waterElevation: 795.475, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0001-000000000025", "TXGUACAGRS1A25A", "000119AABBCC", families[0].Id, -99.36806335, 30.00703359, 787.874, waterElevation: 795.475, deriveWaterElevation: false),

            // Pebblewick Landing - 2 devices
            CreateDevice("deadbeef-0000-0000-0002-000000000001", "TXGUAPLRS1A01A", "000201AABBCC", families[1].Id, -99.22289263, 30.06798887, 606.492, waterElevation: 595.404, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0002-000000000002", "TXGUAPLRS1A02A", "000202AABBCC", families[1].Id, -99.22315917, 30.06812038, 608.269, waterElevation: 595.404, deriveWaterElevation: false),

            // The Tin Otter Grill - 4 devices
            CreateDevice("deadbeef-0000-0000-0003-000000000001", "TXGUATOGRS1A01A", "000301AABBCC", families[2].Id, -99.22468281, 30.06877714, 606.305, waterElevation: 595.404, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0003-000000000002", "TXGUATOGRS1A02A", "000302AABBCC", families[2].Id, -99.224312, 30.06863946, 613.944, waterElevation: 595.404, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0003-000000000003", "TXGUATOGRS1A03A", "000303AABBCC", families[2].Id, -99.22398428, 30.06863208, 617.401, waterElevation: 595.404, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0003-000000000004", "TXGUATOGRS1A04A", "000304AABBCC", families[2].Id, -99.22379703, 30.06843206, 614.417, waterElevation: 595.404, deriveWaterElevation: false),

            // Camp Larkspindle - 3 devices
            CreateDevice("deadbeef-0000-0000-0004-000000000001", "TXGUACLSRS1A01A", "000401AABBCC", families[3].Id, -99.22319233, 29.97296512, 670.102, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0004-000000000002", "TXGUACLSRS1A02A", "000402AABBCC", families[3].Id, -99.22467612, 29.97454802, 679.047, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0004-000000000003", "TXGUACLSRS1A03A", "000403AABBCC", families[3].Id, -99.22113529, 29.97221406, 663.961, waterElevation: null, deriveWaterElevation: false),

            // Camp Amberlight Cypress Lake - 4 devices
            CreateDevice("deadbeef-0000-0000-0005-000000000001", "TXGUACACLRS1A01A", "000501AABBCC", families[4].Id, -99.3709434, 30.0041473, 507.7, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0005-000000000002", "TXGUACACLRS1A02A", "000502AABBCC", families[4].Id, -99.3715857, 30.0041458, 508.308, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0005-000000000003", "TXGUACACLRS1A03A", "000503AABBCC", families[4].Id, -99.3735959, 30.0042395, 507.713, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0005-000000000004", "TXGUACACLRS1A04A", "000504AABBCC", families[4].Id, -99.3721418, 30.0041158, 508.308, waterElevation: null, deriveWaterElevation: false),

            // Camp Thistledown - 4 devices
            CreateDevice("deadbeef-0000-0000-0006-000000000001", "TXGUACTDRS1A01A", "000601AABBCC", families[5].Id, -99.22241676, 29.98097138, 518.611, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0006-000000000002", "TXGUACTDRS1A02A", "000602AABBCC", families[5].Id, -99.22275495, 29.98061086, 519.061, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0006-000000000003", "TXGUACTDRS1A03A", "000603AABBCC", families[5].Id, -99.22301886, 29.98038644, 519.196, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0006-000000000004", "TXGUACTDRS1A04A", "000604AABBCC", families[5].Id, -99.22373977, 29.97992953, 519.196, waterElevation: null, deriveWaterElevation: false),

            // Bluequill Ranch - 6 devices (1 recent)
            CreateDevice("deadbeef-0000-0000-0007-000000000001", "TXGUABQRRS1A01A", "000701AABBCC", families[6].Id, -99.46961611, 30.06207745, 831.912, RecentInstall3, "River Crossing North", waterElevation: 827.01, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0007-000000000002", "TXGUABQRRS1A02A", "000702AABBCC", families[6].Id, -99.46994964, 30.06178873, 833.121, waterElevation: 827.01, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0007-000000000003", "TXGUABQRRS1A03A", "000703AABBCC", families[6].Id, -99.4707546, 30.05989571, 840.439, waterElevation: 827.01, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0007-000000000004", "TXGUABQRRS1A04A", "000704AABBCC", families[6].Id, -99.47083537, 30.05967711, 841.147, waterElevation: 827.01, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0007-000000000005", "TXGUABQRRS1A05A", "000705AABBCC", families[6].Id, -99.47089839, 30.05952082, 842.536, waterElevation: 827.01, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0007-000000000006", "TXGUABQRRS1A06A", "000706AABBCC", families[6].Id, -99.47102268, 30.05926831, 843.584, waterElevation: 827.01, deriveWaterElevation: false),

            // Copperkettle Scout Ranch - 9 devices (2 recent)
            CreateDevice("deadbeef-0000-0000-0008-000000000001", "TXGUACKSRRS1A01A", "000801AABBCC", families[7].Id, -99.42522693, 30.06640972, 813.977, RecentInstall4, "Lodge Creek Sensor", waterElevation: 810.814, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0008-000000000002", "TXGUACKSRRS1A02A", "000802AABBCC", families[7].Id, -99.42549197, 30.06682625, 814.555, RecentInstall5, "Campsite Delta", waterElevation: 810.814, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0008-000000000003", "TXGUACKSRRS1A03A", "000803AABBCC", families[7].Id, -99.42663694, 30.06875348, 822.175, waterElevation: 810.814, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0008-000000000004", "TXGUACKSRRS1A04A", "000804AABBCC", families[7].Id, -99.42777631, 30.07001801, 825.36, waterElevation: 810.814, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0008-000000000005", "TXGUACKSRRS1A05A", "000805AABBCC", families[7].Id, -99.42845193, 30.07095002, 818.353, waterElevation: 810.814, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0008-000000000006", "TXGUACKSRRS1A06A", "000806AABBCC", families[7].Id, -99.43195914, 30.07122278, 835.326, waterElevation: 810.814, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0008-000000000007", "TXGUACKSRRS1A07A", "000807AABBCC", families[7].Id, -99.43123548, 30.07103427, 836.601, waterElevation: 810.814, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0008-000000000008", "TXGUACKSRRS1A08A", "000808AABBCC", families[7].Id, -99.4270942, 30.0695858, null, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0008-000000000009", "TXGUACKSRRS1A09A", "000809AABBCC", families[7].Id, -99.4179103, 30.0621948, null, waterElevation: null, deriveWaterElevation: false),

            // Camp Fernwhistle - 2 devices
            CreateDevice("deadbeef-0000-0000-0009-000000000001", "TXGUACFWRS1A01A", "000901AABBCC", families[8].Id, -99.39774141, 30.06171351, 770.805, waterElevation: 761.876, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0009-000000000002", "TXGUACFWRS1A02A", "000902AABBCC", families[8].Id, -99.39979167, 30.06199463, 778.13, waterElevation: 761.876, deriveWaterElevation: false),

            // Lanternhill Camp - 2 devices
            CreateDevice("deadbeef-0000-0000-000a-000000000001", "TXGUALHCRS1A01A", "000A01AABBCC", families[9].Id, -99.37292199, 30.06480066, 756.54, waterElevation: 743.654, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000a-000000000002", "TXGUALHCRS1A02A", "000A02AABBCC", families[9].Id, -99.37384396, 30.06546065, 756.651, waterElevation: 743.654, deriveWaterElevation: false),

            // Camp Brindlewood - 7 devices
            CreateDevice("deadbeef-0000-0000-000b-000000000001", "TXGUACBWRS1A01A", "000B01AABBCC", families[10].Id, -99.3654531, 30.06465842, 776.611, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000b-000000000002", "TXGUACBWRS1A02A", "000B02AABBCC", families[10].Id, -99.36583385, 30.0643617, 776.779, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000b-000000000003", "TXGUACBWRS1A03A", "000B03AABBCC", families[10].Id, -99.36625949, 30.06406551, 777.063, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000b-000000000004", "TXGUACBWRS1A04A", "000B04AABBCC", families[10].Id, -99.36680324, 30.0638194, 777.436, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000b-000000000005", "TXGUACBWRS1A05A", "000B05AABBCC", families[10].Id, -99.36736492, 30.0637438, 778.278, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000b-000000000006", "TXGUACBWRS1A06A", "000B06AABBCC", families[10].Id, -99.36643365, 30.06098017, 775.886, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000b-000000000007", "TXGUACBWRS1A07A", "000B07AABBCC", families[10].Id, -99.3667649, 30.0610463, 775.886, waterElevation: null, deriveWaterElevation: false),

            // Camp Marigold Fork - 12 devices
            CreateDevice("deadbeef-0000-0000-000c-000000000001", "TXGUACMFRS1A01A", "000C01AABBCC", families[11].Id, -99.35371802, 30.09269175, 783.04, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000c-000000000002", "TXGUACMFRS1A02A", "000C02AABBCC", families[11].Id, -99.35365375, 30.09291723, 783.491, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000c-000000000003", "TXGUACMFRS1A03A", "000C03AABBCC", families[11].Id, -99.35348924, 30.09322647, 782.967, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000c-000000000004", "TXGUACMFRS1A04A", "000C04AABBCC", families[11].Id, -99.34966334, 30.09449588, 807.945, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000c-000000000005", "TXGUACMFRS1A05A", "000C05AABBCC", families[11].Id, -99.34958643, 30.09438655, 804.801, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000c-000000000006", "TXGUACMFRS1A06A", "000C06AABBCC", families[11].Id, -99.34954132, 30.09424209, 802.293, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000c-000000000007", "TXGUACMFRS1A07A", "000C07AABBCC", families[11].Id, -99.35016923, 30.09496923, 816.025, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000c-000000000008", "TXGUACMFRS1A08A", "000C08AABBCC", families[11].Id, -99.35041433, 30.09505477, 819.107, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000c-000000000009", "TXGUACMFRS1A09A", "000C09AABBCC", families[11].Id, -99.35066329, 30.09511713, 819.38, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000c-000000000010", "TXGUACMFRS1A10A", "000C0AAABBCC", families[11].Id, -99.35137778, 30.09494761, 807.749, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000c-000000000011", "TXGUACMFRS1A11A", "000C0BAABBCC", families[11].Id, -99.35157246, 30.09497971, 809.67, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000c-000000000012", "TXGUACMFRS1A12A", "000C0CAABBCC", families[11].Id, -99.3501777, 30.0946966, null, waterElevation: null, deriveWaterElevation: false),

            // Drowsy Heron Inn - 4 devices
            CreateDevice("deadbeef-0000-0000-000d-000000000001", "TXGUADHIRS1A01A", "000D01AABBCC", families[12].Id, -99.3875525, 30.0008382, null, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000d-000000000002", "TXGUADHIRS1A02A", "000D02AABBCC", families[12].Id, -99.3873084, 30.0006896, null, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000d-000000000003", "TXGUADHIRS1A03A", "000D03AABBCC", families[12].Id, -99.3866459, 30.0003318, null, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000d-000000000004", "TXGUADHIRS1A04A", "000D04AABBCC", families[12].Id, -99.3862892, 30.0001809, null, waterElevation: null, deriveWaterElevation: false),

            // Starling Camps - 6 devices
            CreateDevice("deadbeef-0000-0000-000e-000000000001", "TXGUASCRS1A01A", "000E01AABBCC", families[13].Id, -99.2836692, 30.0678793, null, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000e-000000000002", "TXGUASCRS1A02A", "000E02AABBCC", families[13].Id, -99.2835016, 30.0679946, null, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000e-000000000003", "TXGUASCRS1A03A", "000E03AABBCC", families[13].Id, -99.2832682, 30.068173, null, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000e-000000000004", "TXGUASCRS1A04A", "000E04AABBCC", families[13].Id, -99.2813543, 30.0691667, null, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000e-000000000005", "TXGUASCRS1A05A", "000E05AABBCC", families[13].Id, -99.2765732, 30.0699779, null, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-000e-000000000006", "TXGUASCRS1A06A", "000E06AABBCC", families[13].Id, -99.2761592, 30.0700799, null, waterElevation: null, deriveWaterElevation: false),

            // Pickled Boot Dancehall - 1 device
            CreateDevice("deadbeef-0000-0000-000f-000000000001", "TXGUAPBDRS1A01A", "000F01AABBCC", families[14].Id, -99.3591559, 30.0320012, null, waterElevation: null, deriveWaterElevation: false),

            // Mossback Point - 1 device
            CreateDevice("deadbeef-0000-0000-0010-000000000001", "TXGUAMPRS1A01A", "001001AABBCC", families[15].Id, -99.31954332, 30.06568189, 722.067, waterElevation: 693.215, deriveWaterElevation: false),

            // Camp Quillfeather - 5 devices
            CreateDevice("deadbeef-0000-0000-0011-000000000001", "TXGUACQFRS1A01A", "001101AABBCC", families[16].Id, -99.3380586, 30.0604425, null, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0011-000000000002", "TXGUACQFRS1A02A", "001102AABBCC", families[16].Id, -99.3380211, 30.060879, null, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0011-000000000003", "TXGUACQFRS1A03A", "001103AABBCC", families[16].Id, -99.337954, 30.0613224, null, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0011-000000000004", "TXGUACQFRS1A04A", "001104AABBCC", families[16].Id, -99.3379084, 30.0617286, null, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0011-000000000005", "TXGUACQFRS1A05A", "001105AABBCC", families[16].Id, -99.3375999, 30.0623322, null, waterElevation: null, deriveWaterElevation: false),

            // Camp Amberlight - 1 device
            CreateDevice("deadbeef-0000-0000-0012-000000000001", "TXGUACAMRS1A01A", "001201AABBCC", families[17].Id, -99.3779019, 30.0120615, null, waterElevation: null, deriveWaterElevation: false),

            // Willowmere - 3 devices
            CreateDevice("deadbeef-0000-0000-0013-000000000002", "TXGUAWMRS1A02A", "001302AABBCC", families[18].Id, -99.295298, 30.0676462, null, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0013-000000000003", "TXGUAWMRS1A03A", "001303AABBCC", families[18].Id, -99.2948795, 30.0675812, null, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0013-000000000001", "TXGUAWMRS1A01A", "001301AABBCC", families[18].Id, -99.2953458, 30.0680175, null, waterElevation: null, deriveWaterElevation: false),

            // Sandy Creek - 1 device
            CreateDevice("deadbeef-0000-0000-001b-000000000001", "Plumtree Acres", "001B01AABBCC", families[19].Id, -97.96548555, 30.57968091, 875.01, waterElevation: 867.774, deriveWaterElevation: false),

            // Casa Luneta - 2 devices
            CreateDevice("deadbeef-0000-0000-0015-000000000001", "Tower 1", "001501AABBCC", families[20].Id, -99.34851279, 30.04635886, 1717.743, waterElevation: 1704.728, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0015-000000000002", "Tower 2", "001502AABBCC", families[20].Id, -99.34900289, 30.0461933, 1719.064, waterElevation: 1704.728, deriveWaterElevation: false),

            // Quail Path Tower - 1 device
            CreateDevice("deadbeef-0000-0000-0016-000000000001", "Quail Path Tower", "001601AABBCC", families[21].Id, -99.35354765, 30.04591797, 1746.217, waterElevation: 1716.541, deriveWaterElevation: false),

            // El Farolito - 1 device
            CreateDevice("deadbeef-0000-0000-0017-000000000001", "El Farolito", "001701AABBCC", families[22].Id, -99.41719876, 30.05800623, 1784.946, waterElevation: 1772.529, deriveWaterElevation: false),

            // Cobblewren Neighborhood - 2 devices
            CreateDevice("deadbeef-0000-0000-0018-000000000001", "Cobble", "001801AABBCC", families[23].Id, -99.2966475, 30.0685379, 1662.679, waterElevation: 1639.643, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0018-000000000002", "Wren", "001802AABBCC", families[23].Id, -99.297699, 30.0688795, 1661.394, waterElevation: 1639.643, deriveWaterElevation: false),

            // Camp Sunpetal - 2 devices
            CreateDevice("deadbeef-0000-0000-0019-000000000001", "Tower 1", "001901AABBCC", families[24].Id, -99.0975755, 30.0153175, null, waterElevation: null, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-0019-000000000002", "Tower 2", "001902AABBCC", families[24].Id, -99.1033942, 30.0135963, null, waterElevation: null, deriveWaterElevation: false),

            // Kindle House - 1 device
            CreateDevice("deadbeef-0000-0000-001a-000000000001", "Tower 1", "001A01AABBCC", families[25].Id, -97.9996809, 30.6403591, null, waterElevation: null, deriveWaterElevation: false),

            // Tumbleseed Youth Ranch - 4 devices
            CreateDevice("deadbeef-0000-0000-001c-000000000001", "Tower 1", "001C01AABBCC", families[26].Id, -99.66659492, 29.8426466, 1784.73, waterElevation: 1763.213, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-001c-000000000002", "Tower 2", "001C02AABBCC", families[26].Id, -99.66618247, 29.84253731, 1782.693, waterElevation: 1763.213, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-001c-000000000003", "Tower 3", "001C03AABBCC", families[26].Id, -99.66124847, 29.83547662, 1790.257, waterElevation: 1763.213, deriveWaterElevation: false),
            CreateDevice("deadbeef-0000-0000-001c-000000000004", "Tower 4", "001C04AABBCC", families[26].Id, -99.6612482, 29.83306937, 1787.377, waterElevation: 1763.213, deriveWaterElevation: false),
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
            (-99.3694744, 30.0099782, 1805.232, 1795.475),
            (-99.37034405, 30.00968917, null, 1795.475),
            (-99.37063273, 30.00960792, null, 1795.475),
            (-99.37101099, 30.00944751, null, 1795.475),
            (-99.37160044, 30.00912241, null, 1795.475),
            (-99.37197293, 30.0097887, null, 1795.475),
            (-99.37216845, 30.0098596, null, 1795.475),
            (-99.37238914, 30.00997181, null, 1795.475),
            (-99.37238909, 30.00997181, null, 1795.475),
            (-99.37242419, 30.00934914, null, 1795.475),
            (-99.37199326, 30.00958637, null, 1795.475),
            (-99.37240688, 30.00863478, null, 1795.475),
            (-99.37280102, 30.00830106, null, 1795.475),
            (-99.37127382, 30.00809114, null, 1795.475),
            (-99.37110596, 30.00778961, null, 1795.475),
            (-99.37068589, 30.00759065, null, 1795.475),
            (-99.36753384, 30.00736011, null, 1795.475),
            (-99.3749444, 30.006568, 1789.35, 1795.475),
            (-99.36806335, 30.00703359, null, 1795.475),
            (-99.22284098, 30.06800065, 1606.492, 1585.089),
            (-99.22315519, 30.06812814, 1597.946, 1585.089),
            (-99.22468281, 30.06877714, 1616.305, null),
            (-99.224312, 30.06863946, 1613.944, null),
            (-99.22398428, 30.06863208, 1617.401, null),
            (-99.22379703, 30.06843206, 1614.417, null),
            (-99.22319233, 29.97296512, 1670.102, null),
            (-99.22467612, 29.97454802, 1679.047, null),
            (-99.22113529, 29.97221406, 1663.961, null),
            (-99.3709434, 30.0041473, 1804.877, null),
            (-99.3715857, 30.0041458, 1806.671, null),
            (-99.3735959, 30.0042395, 1805.024, null),
            (-99.3721418, 30.0041158, 1804.192, null),
            (-99.22241676, 29.98097138, 1701.479, null),
            (-99.22275495, 29.98061086, 1702.955, null),
            (-99.22301886, 29.98038644, 1703.399, null),
            (-99.22373977, 29.97992953, 1698.851, null),
            (-99.46961611, 30.06207745, 1831.912, 1827.01),
            (-99.46994964, 30.06178873, 1833.121, 1827.01),
            (-99.4707546, 30.05989571, 1840.439, 1827.01),
            (-99.47083537, 30.05967711, 1841.147, 1827.01),
            (-99.47089839, 30.05952082, 1842.536, 1827.01),
            (-99.47102268, 30.05926831, 1843.584, 1827.01),
            (-99.42522693, 30.06640972, 1813.977, null),
            (-99.42549197, 30.06682625, 1814.555, null),
            (-99.42663694, 30.06875348, 1822.175, 1810.814),
            (-99.42777631, 30.07001801, 1825.36, 1810.814),
            (-99.42845193, 30.07095002, 1818.353, 1810.814),
            (-99.43195914, 30.07122278, 1835.326, 1810.814),
            (-99.43123548, 30.07103427, 1836.601, 1810.814),
            (-99.4270942, 30.0695858, null, null),
            (-99.4179103, 30.0621948, null, null),
            (-99.39774141, 30.06171351, 1770.805, 1761.876),
            (-99.39979167, 30.06199463, 1778.13, 1761.876),
            (-99.37292199, 30.06480066, 1756.54, 1743.654),
            (-99.37384396, 30.06546065, 1756.651, 1743.654),
            (-99.3654531, 30.06465842, 1776.611, null),
            (-99.36583385, 30.0643617, 1776.779, null),
            (-99.36625949, 30.06406551, 1777.063, null),
            (-99.36680324, 30.0638194, 1777.436, null),
            (-99.36736492, 30.0637438, 1778.278, null),
            (-99.36643365, 30.06098017, 1775.886, null),
            (-99.3667649, 30.0610463, 1777.263, null),
            (-99.35371802, 30.09269175, 1783.04, null),
            (-99.35365375, 30.09291723, 1783.491, null),
            (-99.35348924, 30.09322647, 1782.967, null),
            (-99.34966334, 30.09449588, 1807.945, null),
            (-99.34958643, 30.09438655, 1804.801, null),
            (-99.34954132, 30.09424209, 1802.293, null),
            (-99.35016923, 30.09496923, 1816.025, null),
            (-99.35041433, 30.09505477, 1819.107, null),
            (-99.35066329, 30.09511713, 1819.38, null),
            (-99.35137778, 30.09494761, 1807.749, null),
            (-99.35157246, 30.09497971, 1809.67, null),
            (-99.3501777, 30.0946966, null, null),
            (-99.3875525, 30.0008382, null, null),
            (-99.3873084, 30.0006896, null, null),
            (-99.3866459, 30.0003318, null, null),
            (-99.3862892, 30.0001809, null, null),
            (-99.2836692, 30.0678793, null, null),
            (-99.2835016, 30.0679946, null, null),
            (-99.2832682, 30.068173, null, null),
            (-99.2813543, 30.0691667, null, null),
            (-99.2765732, 30.0699779, null, null),
            (-99.2761592, 30.0700799, null, null),
            (-99.3591559, 30.0320012, null, null),
            (-99.31954332, 30.06568189, 1722.067, 1693.215),
            (-99.3380586, 30.0604425, null, null),
            (-99.3380211, 30.060879, null, null),
            (-99.337954, 30.0613224, null, null),
            (-99.3379084, 30.0617286, null, null),
            (-99.3375999, 30.0623322, null, null),
            (-99.3779019, 30.0120615, null, null),
            (-99.295298, 30.0676462, 1665.728, 1642.833),
            (-99.2948795, 30.0675812, 1669.521, 1642.833),
            (-99.2953458, 30.0680175, 1668.458, 1642.833),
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
