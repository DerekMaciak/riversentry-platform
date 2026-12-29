namespace RiverSentry.Domain.Enums;

/// <summary>Role held on an area or a family. A higher value includes the lower ones. Never renumber.</summary>
public enum AccessRole
{
    Viewer = 1,
    Administrator = 2,
    Owner = 3
}
