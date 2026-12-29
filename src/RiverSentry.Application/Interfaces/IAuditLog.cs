namespace RiverSentry.Application.Interfaces;

/// <summary>
/// Changes are audited automatically when saved. This records what is not a change: refused attempts.
/// There is deliberately no way to edit or remove entries.
/// </summary>
public interface IAuditLog
{
    Task RecordRefusedAsync(string action, string entityType, string? entityKey, string reason,
        CancellationToken ct = default);
}
