using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RiverSentry.Api.Controllers.Licensed;
using RiverSentry.Api.Licensing;
using RiverSentry.Api.Security;
using RiverSentry.Application.Services;
using RiverSentry.Contracts.DTOs.Licensed;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Domain;
using RiverSentry.Domain.Entities;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Api.Controllers.V1.Admin;

/// <summary>
/// Changing a licensed client without giving it a new key. Keys, webhooks and revoking stay under
/// /api/v1/api-clients.
/// </summary>
[Route("api/v1/admin/api-clients")]
public sealed class AdminApiClientsController(
    RiverSentryDbContext db, PermissionService permissions, LicensedViews views)
    : AdminController(db, permissions)
{
    public const int MaxDaysAhead = 730; // as when a client is made

    [HttpGet]
    public async Task<ActionResult<PageDto<AdminApiClientDto>>> List(
        int page, int pageSize, string? sort, bool desc, string? search, string? state, Guid? id,
        CancellationToken ct)
    {
        if (await RequireAdminAsync(nameof(ApiClient), null) is { } refused) return refused;

        var now = DateTime.UtcNow;
        var clients = Db.ApiClients.AsNoTracking();
        if (id is not null) clients = clients.Where(c => c.Id == id);
        if (Blank(search) is { } text) clients = clients.Where(c => c.Name.Contains(text));
        if (state == "active") clients = clients.Where(c => c.RevokedAt == null && c.ExpiresAt > now);
        else if (state == "expired") clients = clients.Where(c => c.RevokedAt == null && c.ExpiresAt <= now);
        else if (state == "revoked") clients = clients.Where(c => c.RevokedAt != null);

        var ordered = sort switch
        {
            "expires" => clients.By(c => c.ExpiresAt, desc),
            "rate" => clients.By(c => c.RequestsPerMinute, desc),
            "created" => clients.By(c => c.CreatedAt, desc),
            "used" => clients.By(c => c.Keys.Max(k => k.LastUsedAt), desc),
            _ => clients.By(c => c.Name, desc)
        };
        var total = await clients.CountAsync(ct);
        var ids = await ordered.ThenBy(c => c.Id).Skip(Skip(page, pageSize)).Take(Size(pageSize))
            .Select(c => c.Id).ToListAsync(ct);
        var loaded = await Load().AsNoTracking().Where(c => ids.Contains(c.Id)).ToListAsync(ct);
        return new PageDto<AdminApiClientDto>(
            ids.Select(i => ToDto(loaded.Single(c => c.Id == i))).ToList(), total);
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<AdminApiClientDto>> Get(Guid id, CancellationToken ct)
    {
        if (await RequireAdminAsync(nameof(ApiClient), id) is { } refused) return refused;
        var client = await Load().AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, ct);
        return client is null ? NotFound() : ToDto(client);
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<AdminApiClientDto>> Update(
        Guid id, AdminApiClientRequest request, CancellationToken ct)
    {
        if (await RequireAdminAsync(nameof(ApiClient), id) is { } refused) return refused;
        if (Blank(request.Name) is not { } name) return Invalid("A name is required.");

        return await InTransactionAsync<ActionResult<AdminApiClientDto>>(async () =>
        {
            await Db.Database
                .SqlQuery<Guid>($"SELECT Id AS Value FROM ApiClients WITH (UPDLOCK, HOLDLOCK) WHERE Id = {id}")
                .ToListAsync(ct);
            var client = await Load().SingleOrDefaultAsync(c => c.Id == id, ct);
            if (client is null) return NotFound();
            if (client.RevokedAt is not null)
            {
                await Refusals.RecordAsync(HttpContext, nameof(ApiClient), id.ToString(), "The client is revoked");
                return Clash("This client is revoked. It cannot be changed.");
            }
            if (ToDto(client).Version != request.Version) return Stale();

            var (scopes, areas, families, error) = await ApiClientsController.CoverageAsync(
                Db, request.Scopes, request.AreaIds, request.FamilyIds, ct);
            if (error is not null) return Invalid(error);

            var now = DateTime.UtcNow;
            var expires = request.ExpiresAt!.Value.ToUniversalTime();
            // An expiry left as it was is not judged again, so an expired client's name can still be corrected.
            if (expires != ReportedState.AsUtc(client.ExpiresAt))
            {
                if (expires <= now)
                    return Invalid("The expiry date must be in the future. To stop a client now, revoke it.");
                if (expires > now.AddDays(MaxDaysAhead))
                    return Invalid($"The expiry date may be at most {MaxDaysAhead} days ahead.");
                client.ExpiresAt = expires;
            }
            client.Name = name;
            client.Scopes = scopes;
            client.RequestsPerMinute = request.RequestsPerMinute!.Value;

            foreach (var grant in client.Grants.ToList())
                if (grant.AreaId is { } area ? !areas.Contains(area) : !families.Contains(grant.FamilyId!.Value))
                {
                    client.Grants.Remove(grant);
                    Db.ApiClientGrants.Remove(grant);
                }
            foreach (var area in areas.Where(a => client.Grants.All(g => g.AreaId != a)).ToList())
                Db.ApiClientGrants.Add(new ApiClientGrant { Id = Guid.CreateVersion7(), ClientId = id, AreaId = area });
            foreach (var family in families.Where(f => client.Grants.All(g => g.FamilyId != f)).ToList())
                Db.ApiClientGrants.Add(new ApiClientGrant { Id = Guid.CreateVersion7(), ClientId = id, FamilyId = family });
            await Db.SaveChangesAsync(ct);

            await CancelWhatIsNoLongerCoveredAsync(client, ct);

            Db.ChangeTracker.Clear();
            return ToDto(await Load().AsNoTracking().SingleAsync(c => c.Id == id, ct));
        }, ct);
    }

    /// <summary>
    /// The sender checks again before each attempt; cancelling here as well means a later widening does not
    /// bring back what was taken away while it waited.
    /// </summary>
    private async Task CancelWhatIsNoLongerCoveredAsync(ApiClient client, CancellationToken ct)
    {
        var waiting = await Db.WebhookDeliveries
            .Where(d => d.Webhook.ClientId == client.Id && d.Status == DeliveryStatus.Pending).ToListAsync(ct);
        var seen = new Dictionary<Guid, bool>();
        foreach (var delivery in waiting)
        {
            if (!seen.TryGetValue(delivery.EventId, out var allowed))
                seen[delivery.EventId] = allowed = client.Scopes.HasFlag(LicenceScope.Alarms)
                    && await views.MayStillSeeAsync(client.Id, delivery.EventId, ct);
            if (allowed) continue;
            delivery.Status = DeliveryStatus.Cancelled;
            delivery.LastError = "No longer within what the client may see";
        }
        await Db.SaveChangesAsync(ct);
    }

    private IQueryable<ApiClient> Load() => Db.ApiClients.AsSplitQuery()
        .Include(c => c.Keys)
        .Include(c => c.Grants).ThenInclude(g => g.Area)
        .Include(c => c.Grants).ThenInclude(g => g.Family);

    private static AdminApiClientDto ToDto(ApiClient c)
    {
        var scopes = LicensedController.ScopeNames(c.Scopes);
        var areas = c.Grants.Where(g => g.AreaId != null).OrderBy(g => g.Area?.Name).ThenBy(g => g.AreaId)
            .Select(g => new ApiScopeDto(g.AreaId!.Value, g.Area?.Name ?? "")).ToList();
        var families = c.Grants.Where(g => g.FamilyId != null).OrderBy(g => g.Family?.Name).ThenBy(g => g.FamilyId)
            .Select(g => new ApiScopeDto(g.FamilyId!.Value, g.Family?.Name ?? "")).ToList();
        DateTime? Utc(DateTime? at) => at is { } value ? ReportedState.AsUtc(value) : null;
        return new AdminApiClientDto(c.Id, c.Name, scopes, areas, families, c.RequestsPerMinute,
            ReportedState.AsUtc(c.CreatedAt), ReportedState.AsUtc(c.ExpiresAt), Utc(c.RevokedAt),
            c.RevokedAt is not null ? "Revoked" : c.ExpiresAt <= DateTime.UtcNow ? "Expired" : "Active",
            Utc(c.Keys.Max(k => k.LastUsedAt)),
            VersionOf(c.Name, scopes, c.RequestsPerMinute, c.ExpiresAt.Ticks,
                areas.Select(a => a.Id).Order(), families.Select(f => f.Id).Order()));
    }
}
