using Microsoft.Extensions.DependencyInjection;
using RiverSentry.Application.Interfaces;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;

namespace RiverSentry.Infrastructure.Data;

internal sealed class AuditLog(IServiceScopeFactory scopes, ICurrentActor actor) : IAuditLog
{
    public async Task RecordRefusedAsync(
        string action, string entityType, string? entityKey, string reason, CancellationToken ct = default)
    {
        // A context of its own: a refusal must never save the refused caller's pending changes.
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RiverSentryDbContext>();
        var who = actor.Current;

        db.AuditEntries.Add(new AuditEntry
        {
            Id = Guid.CreateVersion7(),
            OccurredAtUtc = DateTime.UtcNow,
            ActorType = who.Type,
            ActorId = who.Id,
            Source = who.Source,
            Action = action,
            Outcome = AuditOutcome.Refused,
            EntityType = entityType,
            EntityKey = entityKey,
            Reason = reason
        });
        await db.SaveChangesAsync(ct);
    }
}
