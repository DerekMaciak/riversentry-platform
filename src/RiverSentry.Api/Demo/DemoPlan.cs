using RiverSentry.Domain;

namespace RiverSentry.Api.Demo;

/// <summary>
/// What the demo data is: invented families of towers along the Guadalupe in Kerr County, Texas. The river and
/// its creeks are real; every site, family and tower name is made up. The same every time it is loaded.
/// </summary>
public static class DemoPlan
{
    public enum Fault { None, Battery, LowBattery, WaterSensor, Speaker, Silent, Disabled, Disarmed }

    public sealed record Tower(
        int Number, Guid Id, int Family, string Name, string Type, double Latitude, double Longitude,
        string Location, double RiverKm, bool AtWater, Fault Fault)
    {
        public string Mac => $"02DE70{Number:X6}";
        public bool Guard => Type == DemoData.RiverGuardType;

        /// <summary>Has a water sensor, so it can be wet and can be followed.</summary>
        public bool Senses => Type is "RS-1B" or "EW-1A";

        public bool Reports => Type != "RS-1A";
    }

    public sealed record Family(int Number, Guid Id, string Name, string Reach);

    public sealed record Area(Guid Id, string Name, int[] Families);

    private sealed record Line(string Name, double StartKm, (double Lat, double Lng)[] Points);

    // Approximate courses. Distances are along the river from Hunt, negative upstream of it.
    private static readonly Line North = new("North Fork", -20,
        [(30.0720, -99.5050), (30.0740, -99.4650), (30.0650, -99.4300), (30.0700, -99.3950), (30.0730, -99.3650),
         (30.0700, -99.3370)]);

    private static readonly Line South = new("South Fork", -22,
        [(29.9100, -99.4550), (29.9450, -99.4200), (29.9750, -99.3950), (30.0100, -99.3750), (30.0400, -99.3600),
         (30.0700, -99.3370)]);

    private static readonly Line Main = new("Guadalupe", 0,
        [(30.0700, -99.3370), (30.0610, -99.3050), (30.0680, -99.2700), (30.0770, -99.2400), (30.0680, -99.2050),
         (30.0480, -99.1750), (30.0470, -99.1400), (30.0300, -99.1150), (29.9950, -99.0850), (29.9650, -99.0500),
         (29.9430, -99.0320), (29.9420, -98.9900), (29.9550, -98.9500), (29.9680, -98.9100)]);

    // Side creeks, ending where they join the river.
    private static readonly Line Johnson = new("Johnson Creek", 0,
        [(30.1550, -99.2950), (30.1300, -99.2750), (30.1050, -99.2600), (30.0770, -99.2400)]);

    private static readonly Line Turtle = new("Turtle Creek", 0,
        [(29.9550, -99.2100), (29.9800, -99.1850), (30.0050, -99.1700), (30.0470, -99.1400)]);

    /// <summary>How far down the river the flood starts and ends, in km from Hunt.</summary>
    public const double FirstKm = -22, LastKm = 50;

    // Name, towers, line, and the part of it (0 to 1) the family stands along.
    private static readonly (string Name, int Size, Line Line, double From, double To)[] Sites =
    [
        ("Amber Heron", 20, North, 0.00, 0.25), ("Blue Lantern", 5, North, 0.35, 0.40),
        ("Copper Mule", 60, North, 0.50, 0.95), ("Dusty Comet", 20, South, 0.05, 0.30),
        ("Elder Finch", 5, South, 0.45, 0.50), ("Fable Rock", 20, South, 0.60, 0.90),
        ("Glass Otter", 5, Johnson, 0.10, 0.20), ("Hollow Drum", 20, Johnson, 0.45, 0.90),
        ("Indigo Kite", 5, Turtle, 0.10, 0.20), ("Jolly Badger", 20, Turtle, 0.45, 0.80),
        ("Kettle Moon", 60, Main, 0.02, 0.17), ("Lark Anvil", 5, Main, 0.19, 0.20),
        ("Marble Fox", 20, Main, 0.22, 0.31), ("Nickel Sparrow", 5, Main, 0.33, 0.34),
        ("Opal Teapot", 180, Main, 0.36, 0.56), ("Pewter Owl", 5, Main, 0.57, 0.58),
        ("Quartz Paddle", 60, Main, 0.60, 0.77), ("Rusty Compass", 20, Main, 0.78, 0.84),
        ("Saffron Windmill", 60, Main, 0.85, 0.97), ("Tin Whistle", 5, Main, 0.98, 1.00)
    ];

    private static readonly string[] Spots =
        ["gravel bar", "low crossing", "boat ramp", "cypress bank", "footbridge", "picnic flat", "rock shelf",
         "pecan grove", "pump house", "trail bend"];

    private static readonly string[] GuardRooms = ["Kitchen", "Front desk", "Bunkhouse", "Night desk", "Porch"];

    /// <summary>The families that also have River Guards (indoor units).</summary>
    private static readonly int[] Guarded = [1, 3, 4, 6, 8, 10, 11, 13, 15, 17, 18, 19];

    public static readonly IReadOnlyList<Family> Families = Sites
        .Select((s, i) => new Family(i + 1, DemoData.Id(1, i + 1), $"{DemoData.NamePrefix}{s.Name}", s.Line.Name))
        .ToList();

    public static readonly IReadOnlyList<Tower> Towers = Build();

    public static readonly IReadOnlyList<Area> Areas =
    [
        new(DemoData.Id(5, 1), "Demo Upper Forks", [1, 2, 3, 4, 5, 6]),
        new(DemoData.Id(5, 2), "Demo Hunt to Ingram", [7, 8, 11, 12, 13]),
        new(DemoData.Id(5, 3), "Demo Kerrville", [9, 10, 14, 15, 16]),
        new(DemoData.Id(5, 4), "Demo Lower River", [17, 18, 19, 20])
    ];

    /// <summary>
    /// The trigger links set up when the data is first loaded: (following family, followed tower number). The
    /// other families start with none, so that one can be set up in front of people.
    /// </summary>
    public static readonly IReadOnlyList<(int Family, string Source)> Follows =
    [
        (11, "Demo Amber Heron 01"), (11, "Demo Dusty Comet 01"), (13, "Demo Copper Mule 01"),
        (17, "Demo Kettle Moon 01"), (19, "Demo Opal Teapot 01"), (19, "Demo Jolly Badger 01"),
        (18, "Demo Hollow Drum 01")
    ];

    private static List<Tower> Build()
    {
        var towers = new List<Tower>(660);
        var number = 0;
        for (var f = 0; f < Sites.Length; f++)
        {
            var site = Sites[f];
            for (var i = 0; i < site.Size; i++)
            {
                number++;
                var along = site.From + (site.To - site.From) * (site.Size == 1 ? 0 : (double)i / (site.Size - 1));
                var (lat, lng, km) = At(site.Line, along);
                // A few metres off the line, so that pins do not sit on one another.
                lat += ((i * 7 % 11) - 5) * 0.00018;
                lng += ((i * 5 % 13) - 6) * 0.00018;
                var type = i == 0 ? "RS-1B" : (i % 20) switch
                {
                    7 => "RS-1A", 11 => "CT-1A", 13 => "EW-1A", 17 => "CS-1A", 19 => "CT-1B", _ => "RS-1B"
                };
                var atWater = type is "RS-1B" or "EW-1A" && i % 3 == 0;
                towers.Add(new Tower(number, DemoData.Id(2, number), f + 1,
                    $"{DemoData.NamePrefix}{site.Name} {i + 1:D2}", type, Math.Round(lat, 6), Math.Round(lng, 6),
                    $"Demo site, {Spots[(f + i) % Spots.Length]}, {site.Line.Name} (invented)", km, atWater,
                    FaultFor(number, type)));
            }
        }

        foreach (var f in Guarded)
        {
            var site = Sites[f - 1];
            foreach (var room in GuardRooms)
            {
                number++;
                towers.Add(new Tower(number, DemoData.Id(2, number), f, $"{DemoData.NamePrefix}{site.Name} {room}",
                    DemoData.RiverGuardType, 0, 0, $"Demo indoor unit, {room.ToLowerInvariant()}", 0, false, Fault.None));
            }
        }
        return towers;
    }

    private static Fault FaultFor(int number, string type)
    {
        if (type == "RS-1A") return Fault.None;
        return number switch
        {
            9 or 212 or 455 => Fault.Battery,
            33 or 148 or 302 or 391 or 540 => Fault.LowBattery,
            52 or 360 => Fault.WaterSensor,
            95 or 505 => Fault.Speaker,
            44 or 171 or 333 or 418 or 566 => Fault.Silent,
            66 or 250 or 481 => Fault.Disabled,
            122 or 523 => Fault.Disarmed,
            _ => Fault.None
        };
    }

    /// <summary>The point that far (0 to 1) along a line, and how far down the river it is.</summary>
    private static (double Lat, double Lng, double Km) At(Line line, double part)
    {
        var lengths = line.Points.Skip(1).Select((p, i) => Km(line.Points[i], p)).ToList();
        var total = lengths.Sum();
        var left = Math.Clamp(part, 0, 1) * total;
        var i = 0;
        while (i < lengths.Count - 1 && left > lengths[i]) left -= lengths[i++];
        var t = lengths[i] == 0 ? 0 : Math.Min(1, left / lengths[i]);
        var (a, b) = (line.Points[i], line.Points[i + 1]);

        var travelled = Math.Clamp(part, 0, 1) * total;
        var km = line.Name switch
        {
            "Guadalupe" => travelled,
            "North Fork" or "South Fork" => travelled - total,
            // A creek reaches the river where it joins it: Ingram, Kerrville.
            "Johnson Creek" => 9 - (total - travelled),
            _ => 20 - (total - travelled)
        };
        return (a.Lat + (b.Lat - a.Lat) * t, a.Lng + (b.Lng - a.Lng) * t, km);
    }

    private static double Km((double Lat, double Lng) a, (double Lat, double Lng) b) =>
        111.2 * Math.Sqrt(Math.Pow(b.Lat - a.Lat, 2)
            + Math.Pow((b.Lng - a.Lng) * Math.Cos(a.Lat * Math.PI / 180), 2));
}
