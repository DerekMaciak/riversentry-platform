namespace RiverSentry.Domain.Entities;

/// <summary>A grouping of families, for example a county.</summary>
public class Area
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>An inactive area gives its grant holders nothing.</summary>
    public bool IsActive { get; set; } = true;

    public ICollection<AreaFamily> Families { get; set; } = new List<AreaFamily>();
}

/// <summary>Links a family to an area. A family can be in any number of areas.</summary>
public class AreaFamily
{
    public Guid Id { get; set; }
    public Guid AreaId { get; set; }
    public Guid FamilyId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public Area Area { get; set; } = null!;
    public Family Family { get; set; } = null!;
}
