namespace RiverSentry.Domain.Entities;

/// <summary>
/// A River Sentry product type (e.g., RS-1A, RS-1B).
/// </summary>
public class ProductType
{
    public int Id { get; set; }

    /// <summary>Product code (e.g., "RS-1A", "RS-1B")</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>Display name (e.g., "River Sentry 1A")</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Product description</summary>
    public string? Description { get; set; }

    /// <summary>Whether this product type is currently active/sold</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>Display order for UI lists</summary>
    public int DisplayOrder { get; set; }

    // Capabilities: true fitted, false not fitted, null not yet defined for this type.
    // Every device has LoRa and Bluetooth, so those are not listed.
    public bool? HasWaterSensor { get; set; }
    public bool? HasLights { get; set; }
    public bool? HasSpeaker { get; set; }
    public bool? HasBattery { get; set; }
    public bool? HasCharger { get; set; }
    public bool? HasWifi { get; set; }
    public bool? HasCellular { get; set; }

    /// <summary>
    /// False for a model with no software (RS-1A): it is always shown Armed, is never stale, needs no registration
    /// and carries no verification label. Null means it reports, so an unstated type is never shown as Armed unheard.
    /// </summary>
    public bool? ReportsState { get; set; }

    /// <summary>Picture of this type, as a path or URL. Null until one is published.</summary>
    public string? ImageRef { get; set; }

    /// <summary>False for residential types: their devices are left out of anonymous routes.</summary>
    public bool IsPublicByDefault { get; set; } = true;

    /// <summary>Set once a person has changed this record. Startup seeding then leaves it alone.</summary>
    public DateTime? ManuallyEditedAt { get; set; }

    // Navigation property
    public ICollection<Device> Devices { get; set; } = new List<Device>();
}
