using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RiverSentry.Api.Security;
using RiverSentry.Application.Services;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Api.Controllers.V1.Admin;

/// <summary>The audit log as a paged list, and the history of one record. Read only.</summary>
[Route("api/v1/admin")]
public sealed class AdminAuditController(RiverSentryDbContext db, PermissionService permissions)
    : AdminController(db, permissions)
{
    [HttpGet("audit")]
    public async Task<ActionResult<PageDto<AdminAuditDto>>> List(
        int page, int pageSize, string? sort, bool desc, string? search, string? entityType, string? action,
        AuditOutcome? outcome, string? actorId, DateTime? from, DateTime? to, CancellationToken ct)
    {
        if (await RequireAdminAsync("AuditEntry", null) is { } refused) return refused;

        var entries = Db.AuditEntries.AsNoTracking();
        if (Blank(search) is { } text)
            entries = entries.Where(a => a.EntityKey!.Contains(text) || a.Source.Contains(text)
                || a.Reason!.Contains(text) || a.Action.Contains(text)
                || a.NewValues!.Contains(text) || a.OldValues!.Contains(text));
        if (Blank(entityType) is { } type) entries = entries.Where(a => a.EntityType == type);
        if (Blank(action) is { } what) entries = entries.Where(a => a.Action == what);
        if (outcome is not null) entries = entries.Where(a => a.Outcome == outcome);
        if (Blank(actorId) is { } actor) entries = entries.Where(a => a.ActorId == actor);
        if (from is not null) entries = entries.Where(a => a.OccurredAtUtc >= from.Value.ToUniversalTime());
        if (to is not null) entries = entries.Where(a => a.OccurredAtUtc <= to.Value.ToUniversalTime());

        // Newest first unless another order is asked for.
        var ordered = sort switch
        {
            "thing" => entries.By(a => a.EntityType, desc),
            "action" => entries.By(a => a.Action, desc),
            "result" => entries.By(a => a.Outcome, desc),
            "when" => entries.By(a => a.OccurredAtUtc, desc),
            _ => entries.OrderByDescending(a => a.OccurredAtUtc)
        };
        var total = await entries.CountAsync(ct);
        var rows = await ordered.ThenByDescending(a => a.OccurredAtUtc).ThenByDescending(a => a.Id)
            .Skip(Skip(page, pageSize)).Take(Size(pageSize)).ToListAsync(ct);
        return new PageDto<AdminAuditDto>(await ToDtosAsync(rows, ct), total);
    }

    /// <summary>
    /// Every recorded change and refused attempt on one record, newest first, with the rows that hang on it
    /// (access grants, area links, keys, webhooks). Removed rows are found through the temporal tables.
    /// </summary>
    [HttpGet("history/{entityType}/{key}")]
    public async Task<ActionResult<PageDto<AdminAuditDto>>> History(
        string entityType, string key, int page, int pageSize, bool peopleOnly, CancellationToken ct)
    {
        if (await RequireAdminAsync(entityType, key) is { } refused) return refused;

        var id = Guid.TryParse(key, out var parsed) ? parsed : Guid.Empty;
        // The record's own entries are filed under these keys; related rows are collected below.
        List<string> keys = [key];
        List<IQueryable<Guid>> related = [];
        string[] linked = [];
        switch (entityType)
        {
            case "Device":
                linked = ["TowerIdentityKey", "TowerKey"];
                related.Add(Db.TowerIdentityKeys.Where(k => k.DeviceId == id).Select(k => k.Id));
                related.Add(Db.TowerKeys.Where(k => k.DeviceId == id).Select(k => k.Id));
                break;
            case "Family":
                linked = ["AccessGrant", "AreaFamily"];
                related.Add(Db.AccessGrants.TemporalAll().Where(g => g.FamilyId == id).Select(g => g.Id));
                related.Add(Db.AreaFamilies.TemporalAll().Where(l => l.FamilyId == id).Select(l => l.Id));
                break;
            case "Area":
                linked = ["AccessGrant", "AreaFamily"];
                related.Add(Db.AccessGrants.TemporalAll().Where(g => g.AreaId == id).Select(g => g.Id));
                related.Add(Db.AreaFamilies.TemporalAll().Where(l => l.AreaId == id).Select(l => l.Id));
                break;
            case "AppUser":
                linked = ["AccessGrant"];
                related.Add(Db.AccessGrants.TemporalAll().Where(g => g.UserId == id).Select(g => g.Id));
                break;
            case "ApiClient":
                linked = ["ApiClientGrant", "ApiClientKey", "Webhook"];
                related.Add(Db.ApiClientGrants.TemporalAll().Where(g => g.ClientId == id).Select(g => g.Id));
                related.Add(Db.ApiClientKeys.Where(k => k.ClientId == id).Select(k => k.Id));
                related.Add(Db.Webhooks.Where(w => w.ClientId == id).Select(w => w.Id));
                break;
            case "ProductType":
                // Changes are filed under the code, refusals under the number.
                if (int.TryParse(key, out var number)
                    && await Db.ProductTypes.Where(t => t.Id == number).Select(t => t.Code).SingleOrDefaultAsync(ct) is { } code)
                    keys.Add(code);
                break;
            default:
                return NotFound();
        }

        List<string> relatedKeys = [];
        foreach (var ids in related)
            relatedKeys.AddRange((await ids.Distinct().ToListAsync(ct)).Select(i => i.ToString()));

        var entries = Db.AuditEntries.AsNoTracking().Where(a =>
            a.EntityType == entityType && keys.Contains(a.EntityKey!)
            || linked.Contains(a.EntityType) && relatedKeys.Contains(a.EntityKey!));
        if (peopleOnly) entries = entries.Where(a => a.ActorType != ActorType.Tower);

        var total = await entries.CountAsync(ct);
        var rows = await entries.OrderByDescending(a => a.OccurredAtUtc).ThenByDescending(a => a.Id)
            .Skip(Skip(page, pageSize)).Take(Size(pageSize)).ToListAsync(ct);
        return new PageDto<AdminAuditDto>(await ToDtosAsync(rows, ct), total);
    }

    private async Task<IReadOnlyList<AdminAuditDto>> ToDtosAsync(List<AuditEntry> rows, CancellationToken ct)
    {
        var ids = rows.Where(r => r.ActorType == ActorType.User)
            .Select(r => Guid.TryParse(r.ActorId, out var id) ? id : Guid.Empty).Distinct().ToList();
        var people = (await Db.Users.AsNoTracking().Where(u => ids.Contains(u.Id))
                .Select(u => new { u.Id, u.DisplayName, u.Email }).ToListAsync(ct))
            .ToDictionary(u => u.Id.ToString(),
                u => u.DisplayName ?? SignedInUserMiddleware.RealEmail(u.Email) ?? "A removed or unnamed account",
                StringComparer.OrdinalIgnoreCase);

        string Who(AuditEntry a) => a.ActorType switch
        {
            ActorType.User => people.GetValueOrDefault(a.ActorId ?? "") ?? "A removed account",
            ActorType.Seed => "Startup data",
            ActorType.System => "The system",
            _ => a.ActorType.ToString()
        };

        return rows.Select(a => new AdminAuditDto(a.Id, DateTime.SpecifyKind(a.OccurredAtUtc, DateTimeKind.Utc),
            a.ActorType.ToString(), a.ActorId, Who(a), a.Action, a.Outcome.ToString(), a.EntityType, a.EntityKey,
            a.OldValues, a.NewValues, a.Source, a.Reason)).ToList();
    }
}
