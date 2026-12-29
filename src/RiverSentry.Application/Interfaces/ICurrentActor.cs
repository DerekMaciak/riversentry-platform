using RiverSentry.Domain.Enums;

namespace RiverSentry.Application.Interfaces;

/// <summary>Who is making changes right now, for the audit log.</summary>
public sealed record Actor(ActorType Type, string? Id, string Source);

public interface ICurrentActor
{
    Actor Current { get; }
}

/// <summary>Used where nothing else is registered: the program acting on its own.</summary>
public sealed class SystemActor : ICurrentActor
{
    public Actor Current { get; } = new(ActorType.System, null, "system");
}
