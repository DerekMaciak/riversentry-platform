namespace RiverSentry.Domain.Entities;

/// <summary>
/// A family/group of devices at a location or owned by a customer.
/// </summary>
public class Family
{
    public Guid Id { get; set; }

    /// <summary>Family name (e.g., "Camp Quillfeather")</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Description of the family/location</summary>
    public string? Description { get; set; }

    /// <summary>Primary contact email for this family</summary>
    public string? ContactEmail { get; set; }

    /// <summary>Primary contact phone</summary>
    public string? ContactPhone { get; set; }

    /// <summary>Physical address or location description</summary>
    public string? Address { get; set; }

    /// <summary>Website URL for this location</summary>
    public string? WebsiteUrl { get; set; }

    /// <summary>Logo image URL for this location</summary>
    public string? LogoUrl { get; set; }

    /// <summary>When this family was created</summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>Whether this family is active</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>
    /// Kept off anonymous routes while it has no devices. Set for families made by hand, which may turn out
    /// to be a residence; seeded families are listed as before.
    /// </summary>
    public bool HiddenWhileEmpty { get; set; }

    /// <summary>Set once a person has changed this record. Startup seeding then leaves it alone.</summary>
    public DateTime? ManuallyEditedAt { get; set; }

    // Navigation property
    public ICollection<Device> Devices { get; set; } = new List<Device>();
}
