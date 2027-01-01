using RiverSentry.Domain;

namespace RiverSentry.Api.Demo;

/// <summary>
/// What the demo data is: invented families of towers along the Guadalupe downstream of Comfort, Texas. The river
/// and its creeks are real; every site, family and tower name is made up. The same every time it is loaded.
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

    private sealed record Line(string Name, double FromKm, double ToKm, (double Lat, double Lng)[] Points);

    // Approximate courses, downstream of Comfort. The km are those of the flood's story, not surveyed distances.
    private static readonly Line Block = new("Block Creek", -16.4, 0,
        [(30.0852, -98.8693), (30.0796, -98.8595), (30.0779, -98.8511), (30.0744, -98.8412), (30.0656, -98.8341), (30.0552, -98.8314),
         (30.0487, -98.8364), (30.0398, -98.8359), (30.0304, -98.8324), (30.0211, -98.8317), (30.0098, -98.8339), (29.9988, -98.8358),
         (29.9907, -98.8417), (29.9818, -98.8413)]);

    private static readonly Line Upper = new("Upper Guadalupe", -21.25, 0,
        [(29.9365, -98.9677), (29.9374, -98.9527), (29.9407, -98.9399), (29.9511, -98.9309), (29.9478, -98.9201), (29.9554, -98.9129),
         (29.9577, -98.8986), (29.9674, -98.8948), (29.9652, -98.8838), (29.9575, -98.8749), (29.9672, -98.8678), (29.9644, -98.8563),
         (29.9706, -98.8479), (29.9818, -98.8413)]);

    private static readonly Line Main = new("Guadalupe", 0, 48.21,
        [(29.9818, -98.8413), (29.9802, -98.8303), (29.9663, -98.8343), (29.9670, -98.8218), (29.9612, -98.8147), (29.9530, -98.8071),
         (29.9603, -98.7922), (29.9646, -98.7770), (29.9507, -98.7740), (29.9487, -98.7597), (29.9601, -98.7568), (29.9533, -98.7429),
         (29.9497, -98.7292), (29.9570, -98.7169), (29.9568, -98.7037), (29.9676, -98.6971), (29.9622, -98.6849), (29.9561, -98.6709),
         (29.9533, -98.6841), (29.9425, -98.6877), (29.9310, -98.6792), (29.9346, -98.6647), (29.9217, -98.6667), (29.9079, -98.6715),
         (29.8952, -98.6727), (29.8925, -98.6590), (29.8997, -98.6522), (29.8975, -98.6359), (29.8979, -98.6237), (29.9115, -98.6223),
         (29.9221, -98.6140), (29.9312, -98.6061), (29.9250, -98.5920), (29.9127, -98.5875), (29.9016, -98.5984), (29.8884, -98.6051),
         (29.8807, -98.5917), (29.8783, -98.5752), (29.8881, -98.5637), (29.8993, -98.5543), (29.9063, -98.5451), (29.8985, -98.5333),
         (29.8846, -98.5324), (29.8825, -98.5240), (29.8776, -98.5113), (29.8752, -98.4975), (29.8755, -98.4847), (29.8672, -98.4755)]);

    // Side creeks, ending where they join the river.
    private static readonly Line Joshua = new("Joshua Creek", -1.17, 9,
        [(29.9252, -98.7897), (29.9272, -98.7835), (29.9324, -98.7818), (29.9377, -98.7790), (29.9416, -98.7806), (29.9436, -98.7748),
         (29.9479, -98.7740), (29.9464, -98.7683)]);

    private static readonly Line Wasp = new("Wasp Creek", 7.7, 20,
        [(29.8872, -98.7431), (29.8985, -98.7407), (29.9037, -98.7298), (29.9089, -98.7178), (29.9061, -98.7056), (29.9158, -98.6996),
         (29.9222, -98.6956), (29.9158, -98.6855), (29.9160, -98.6762), (29.9107, -98.6693)]);

    /// <summary>How far down the river the flood starts and ends, in km from where the two heads meet.</summary>
    public const double FirstKm = -22, LastKm = 50;

    // Name, towers, line, and the part of it (0 to 1) the family stands along.
    private static readonly (string Name, int Size, Line Line, double From, double To)[] Sites =
    [
        ("Amber Heron", 20, Block, 0.00, 0.25), ("Blue Lantern", 5, Block, 0.35, 0.40),
        ("Copper Mule", 60, Block, 0.50, 0.95), ("Dusty Comet", 20, Upper, 0.05, 0.30),
        ("Elder Finch", 5, Upper, 0.45, 0.50), ("Fable Rock", 20, Upper, 0.60, 0.90),
        ("Glass Otter", 5, Joshua, 0.10, 0.20), ("Hollow Drum", 20, Joshua, 0.45, 0.90),
        ("Indigo Kite", 5, Wasp, 0.10, 0.20), ("Jolly Badger", 20, Wasp, 0.45, 0.80),
        ("Kettle Moon", 60, Main, 0.10, 0.17), ("Lark Anvil", 5, Main, 0.19, 0.20),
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
        new(DemoData.Id(5, 2), "Demo Comfort to Waring", [7, 8, 11, 12, 13]),
        new(DemoData.Id(5, 3), "Demo Waring to Bergheim", [9, 10, 14, 15, 16]),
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

        var km = line.FromKm + Math.Clamp(part, 0, 1) * (line.ToKm - line.FromKm);
        return (a.Lat + (b.Lat - a.Lat) * t, a.Lng + (b.Lng - a.Lng) * t, km);
    }

    private static double Km((double Lat, double Lng) a, (double Lat, double Lng) b) =>
        111.2 * Math.Sqrt(Math.Pow(b.Lat - a.Lat, 2)
            + Math.Pow((b.Lng - a.Lng) * Math.Cos(a.Lat * Math.PI / 180), 2));
}
