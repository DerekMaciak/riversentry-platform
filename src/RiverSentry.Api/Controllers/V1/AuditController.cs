using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RiverSentry.Application.Services;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Domain.Enums;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Api.Controllers.V1;

/// <summary>The audit log, read only, for River Sentry administrators.</summary>
[Route("api/v1/audit")]
public sealed class AuditController(RiverSentryDbContext db, PermissionService permissions)
    : V1Controller(db, permissions)
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<AuditEntryDto>>> List(
        string? entityType, string? entityKey, string? actorId, AuditOutcome? outcome,
        DateTime? from, DateTime? to, string? action, int skip, int take = 50, CancellationToken ct = default)
    {
        if (await RefuseAsync(PermissionService.Platform(await AccessAsync()), "AuditEntry", null) is { } refused)
            return refused;

        var entries = Db.AuditEntries.AsNoTracking().AsQueryable();
        if (entityType is not null) entries = entries.Where(a => a.EntityType == entityType);
        if (entityKey is not null) entries = entries.Where(a => a.EntityKey == entityKey);
        if (actorId is not null) entries = entries.Where(a => a.ActorId == actorId);
        if (action is not null) entries = entries.Where(a => a.Action == action);
        if (outcome is not null) entries = entries.Where(a => a.Outcome == outcome);
        if (from is not null) entries = entries.Where(a => a.OccurredAtUtc >= from.Value.ToUniversalTime());
        if (to is not null) entries = entries.Where(a => a.OccurredAtUtc <= to.Value.ToUniversalTime());

        var rows = await entries.OrderByDescending(a => a.OccurredAtUtc).ThenByDescending(a => a.Id)
            .Skip(Math.Max(skip, 0)).Take(Math.Clamp(take, 1, 200)).ToListAsync(ct);

        return rows.Select(a => new AuditEntryDto(a.Id, DateTime.SpecifyKind(a.OccurredAtUtc, DateTimeKind.Utc),
            a.ActorType.ToString(), a.ActorId, a.Action, a.Outcome.ToString(), a.EntityType, a.EntityKey,
            a.OldValues, a.NewValues, a.Source, a.Reason)).ToList();
    }
}
