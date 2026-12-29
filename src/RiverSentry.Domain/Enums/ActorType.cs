namespace RiverSentry.Domain.Enums;

/// <summary>What kind of caller made a change. Stored in the audit log: never renumber.</summary>
public enum ActorType
{
    System = 0,
    Seed = 1,
    User = 2,
    Client = 3,
    Tower = 4,
    Anonymous = 5,
    MaintenanceKey = 6
}
