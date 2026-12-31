namespace RiverSentry.Domain;

/// <summary>
/// Demo data for showing the platform to people, never in production. A demo record is told by its id, which
/// begins "de300000-": no server-made id does. The same label is what "Remove demo data" removes by.
/// </summary>
public static class DemoData
{
    public const string IdPrefix = "de300000-";

    /// <summary>The device type shown as planned: its software does not exist yet.</summary>
    public const string RiverGuardType = "RG-1A";

    /// <summary>Begins the name of every demo tower, family and area.</summary>
    public const string NamePrefix = "Demo ";

    /// <summary>Begins the title of every demo alarm, wherever it is read.</summary>
    public const string SimulationPrefix = "SIMULATION: ";

    public static Guid Id(int kind, int number) => Guid.Parse($"{IdPrefix}{kind:x4}-4000-8000-{number:x12}");

    public static bool IsDemo(Guid id) => id.ToString().StartsWith(IdPrefix, StringComparison.Ordinal);

    public static bool IsDemo(Guid? id) => id is { } value && IsDemo(value);
}
