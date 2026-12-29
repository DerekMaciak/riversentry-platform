namespace RiverSentry.Domain.Entities;

/// <summary>
/// The seed-managed values of one record as startup seeding last left them. If the record no longer
/// matches (or is gone), someone else changed it and seeding must not put it back.
/// </summary>
public class SeedBaseline
{
    public Guid Id { get; set; }
    public string EntityType { get; set; } = string.Empty;
    public string EntityKey { get; set; } = string.Empty;

    /// <summary>JSON object of property name to value.</summary>
    public string Values { get; set; } = string.Empty;
    public DateTime UpdatedAt { get; set; }
}
