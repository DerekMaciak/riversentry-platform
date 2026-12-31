using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RiverSentry.Api.Controllers.Licensed;
using RiverSentry.Api.Licensing;
using RiverSentry.Application.Services;
using RiverSentry.Contracts.DTOs.Licensed;
using RiverSentry.Domain;
using RiverSentry.Domain.Entities;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Api.Controllers.V1;

/// <summary>Licensed clients, their keys and webhooks: River Sentry administrators only.</summary>
[Route("api/v1/api-clients")]
public sealed class ApiClientsController(
    RiverSentryDbContext db, PermissionService permissions, IHostResolver resolver, WebhookDispatcher dispatcher,
    LicensedViews views, WebhookSignal signal)
    : V1Controller(db, permissions)
{
    private const int MaxLiveKeys = 2; // one in use and one being put in its place
    private const int MaxWebhooks = 5;


    private async Task<ActionResult?> GuardAsync(string entity, object? key) =>
        await RefuseAsync(PermissionService.Platform(await AccessAsync()), entity, key);

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<ApiClientDto>>> List(CancellationToken ct)
    {
        if (await GuardAsync(nameof(ApiClient), null) is { } refused) return refused;
        var clients = await ClientsAsync(Db.ApiClients, ct);
        return clients.Select(ToDto).ToList();
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<ApiClientDetailDto>> Get(Guid id, CancellationToken ct)
    {
        if (await GuardAsync(nameof(ApiClient), id) is { } refused) return refused;
        var client = (await ClientsAsync(Db.ApiClients.Where(c => c.Id == id), ct)).SingleOrDefault();
        if (client is null) return NotFound();
        var hooks = await Db.Webhooks.AsNoTracking().Where(w => w.ClientId == id && w.DeletedAt == null)
            .OrderBy(w => w.CreatedAt).ToListAsync(ct);
        return new ApiClientDetailDto(ToDto(client),
            client.Keys.OrderByDescending(k => k.CreatedAt).Select(k => new ApiClientKeyDto(k.Id,
                ReportedState.AsUtc(k.CreatedAt), Utc(k.RevokedAt), Utc(k.LastUsedAt))).ToList(),
            hooks.Select(w => new WebhookDto(w.Id, w.Url, ReportedState.AsUtc(w.CreatedAt), w.Enabled,
                Utc(w.DisabledAt), w.DisabledReason, w.ConsecutiveFailures)).ToList());
    }

    [HttpPost]
    public async Task<ActionResult<IssuedApiKeyDto>> Create(CreateApiClientRequest request, CancellationToken ct)
    {
        if (await GuardAsync(nameof(ApiClient), null) is { } refused) return refused;
        if (Blank(request.Name) is not { } name) return Invalid("A name is required.");

        var (scopes, areas, families, error) =
            await CoverageAsync(Db, request.Scopes, request.AreaIds, request.FamilyIds, ct);
        if (error is not null) return Invalid(error);

        var now = DateTime.UtcNow;
        var client = new ApiClient
        {
            Id = Guid.CreateVersion7(), Name = name, Scopes = scopes, RequestsPerMinute = request.RequestsPerMinute,
            CreatedAt = now, CreatedByUserId = UserId, ExpiresAt = now.AddDays(request.ExpiresInDays)
        };
        Db.ApiClients.Add(client);
        foreach (var area in areas)
            Db.ApiClientGrants.Add(new ApiClientGrant { Id = Guid.CreateVersion7(), ClientId = client.Id, AreaId = area });
        foreach (var family in families)
            Db.ApiClientGrants.Add(new ApiClientGrant { Id = Guid.CreateVersion7(), ClientId = client.Id, FamilyId = family });
        var issued = NewKey(client.Id);
        await Db.SaveChangesAsync(ct);
        Response.Headers.CacheControl = "no-store";
        return StatusCode(StatusCodes.Status201Created, issued);
    }

    /// <summary>What a client may read, checked the same way when it is made and when it is changed.</summary>
    internal static async Task<(LicenceScope Scopes, List<Guid> Areas, List<Guid> Families, string? Error)>
        CoverageAsync(RiverSentryDbContext db, IEnumerable<string>? words, IEnumerable<Guid>? areaIds,
            IEnumerable<Guid>? familyIds, CancellationToken ct)
    {
        var scopes = LicenceScope.None;
        var areas = (areaIds ?? []).Distinct().ToList();
        var families = (familyIds ?? []).Distinct().ToList();
        (LicenceScope, List<Guid>, List<Guid>, string?) Refuse(string why) => (scopes, areas, families, why);

        foreach (var word in words ?? [])
        {
            if (word is not ("status" or "health" or "alarms")) return Refuse("No such permission.");
            scopes |= Enum.Parse<LicenceScope>(word, ignoreCase: true);
        }
        if (scopes == LicenceScope.None) return Refuse("Choose at least one permission.");
        if (areas.Count + families.Count == 0) return Refuse("Choose at least one area or family.");
        if (await db.Areas.CountAsync(a => areas.Contains(a.Id), ct) != areas.Count) return Refuse("No such area.");
        if (await db.Families.CountAsync(f => families.Contains(f.Id), ct) != families.Count)
            return Refuse("No such family.");
        return (scopes, areas, families, null);
    }

    [HttpPost("{id:guid}/revoke")]
    public async Task<IActionResult> Revoke(Guid id, CancellationToken ct)
    {
        if (await GuardAsync(nameof(ApiClient), id) is { } refused) return refused;
        var client = await Db.ApiClients.SingleOrDefaultAsync(c => c.Id == id, ct);
        if (client is null) return NotFound();
        if (client.RevokedAt is null)
        {
            client.RevokedAt = DateTime.UtcNow;
            client.RevokedByUserId = UserId;
            foreach (var delivery in await Db.WebhookDeliveries
                         .Where(d => d.Webhook.ClientId == id && d.Status == DeliveryStatus.Pending).ToListAsync(ct))
                delivery.Status = DeliveryStatus.Cancelled;
            await Db.SaveChangesAsync(ct);
        }
        return NoContent();
    }

    [HttpPost("{id:guid}/keys")]
    public async Task<ActionResult<IssuedApiKeyDto>> IssueKey(Guid id, CancellationToken ct)
    {
        if (await GuardAsync(nameof(ApiClientKey), id) is { } refused) return refused;
        var client = await Db.ApiClients.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, ct);
        if (client is null) return NotFound();
        if (!client.IsActive(DateTime.UtcNow)) return Clash("This client is revoked or expired.");
        if (await Db.ApiClientKeys.CountAsync(k => k.ClientId == id && k.RevokedAt == null, ct) >= MaxLiveKeys)
            return Clash("This client already has two keys. Revoke one first.");
        var issued = NewKey(id);
        await Db.SaveChangesAsync(ct);
        Response.Headers.CacheControl = "no-store";
        return StatusCode(StatusCodes.Status201Created, issued);
    }

    [HttpDelete("{id:guid}/keys/{keyId:guid}")]
    public async Task<IActionResult> RevokeKey(Guid id, Guid keyId, CancellationToken ct)
    {
        if (await GuardAsync(nameof(ApiClientKey), keyId) is { } refused) return refused;
        var key = await Db.ApiClientKeys.SingleOrDefaultAsync(k => k.Id == keyId && k.ClientId == id, ct);
        if (key is null) return NotFound();
        if (key.RevokedAt is null)
        {
            key.RevokedAt = DateTime.UtcNow;
            await Db.SaveChangesAsync(ct);
        }
        return NoContent();
    }

    [HttpPost("{id:guid}/webhooks")]
    public async Task<ActionResult<IssuedWebhookDto>> AddWebhook(Guid id, CreateWebhookRequest request, CancellationToken ct)
    {
        if (await GuardAsync(nameof(Webhook), id) is { } refused) return refused;
        var client = await Db.ApiClients.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, ct);
        if (client is null) return NotFound();
        if (!client.IsActive(DateTime.UtcNow)) return Clash("This client is revoked or expired.");
        if (!client.Scopes.HasFlag(LicenceScope.Alarms))
            return Clash("A webhook sends alarms; this client does not have the alarms permission.");
        if (await Db.Webhooks.CountAsync(w => w.ClientId == id && w.DeletedAt == null, ct) >= MaxWebhooks)
            return Clash($"This client already has {MaxWebhooks} webhooks.");
        var url = request.Url?.Trim() ?? "";
        if (await WebhookAddress.RefusalAsync(url, resolver, ct) is { } error) return Invalid(error);

        var secret = "whsec_" + ApiKeyText.NewSecret();
        var hook = new Webhook
        {
            Id = Guid.CreateVersion7(), ClientId = id, Url = url, SecretProtected = dispatcher.Protect(secret),
            CreatedAt = DateTime.UtcNow, Enabled = true,
            // Only what happens from now on; earlier events can be polled.
            QueuedUpTo = await views.CommittedBoundAsync(ct) - 1
        };
        Db.Webhooks.Add(hook);
        await Db.SaveChangesAsync(ct);
        signal.Nudge();
        Response.Headers.CacheControl = "no-store";
        return StatusCode(StatusCodes.Status201Created, new IssuedWebhookDto(hook.Id, url, secret));
    }

    [HttpPost("{id:guid}/webhooks/{hookId:guid}/enable")]
    public async Task<IActionResult> Enable(Guid id, Guid hookId, CancellationToken ct)
    {
        if (await GuardAsync(nameof(Webhook), hookId) is { } refused) return refused;
        var hook = await FindAsync(id, hookId, ct);
        if (hook is null) return NotFound();
        if (await WebhookAddress.RefusalAsync(hook.Url, resolver, ct) is { } error) return Invalid(error);
        hook.Enabled = true;
        hook.DisabledAt = null;
        hook.DisabledReason = null;
        hook.ConsecutiveFailures = 0;
        await Db.SaveChangesAsync(ct);
        signal.Nudge();
        return NoContent();
    }

    [HttpDelete("{id:guid}/webhooks/{hookId:guid}")]
    public async Task<IActionResult> RemoveWebhook(Guid id, Guid hookId, CancellationToken ct)
    {
        if (await GuardAsync(nameof(Webhook), hookId) is { } refused) return refused;
        var hook = await FindAsync(id, hookId, ct);
        if (hook is null) return NotFound();
        hook.DeletedAt = DateTime.UtcNow;
        hook.Enabled = false;
        foreach (var delivery in await Db.WebhookDeliveries
                     .Where(d => d.WebhookId == hookId && d.Status == DeliveryStatus.Pending).ToListAsync(ct))
            delivery.Status = DeliveryStatus.Cancelled;
        await Db.SaveChangesAsync(ct);
        return NoContent();
    }

    /// <summary>The newest 100 deliveries of one webhook.</summary>
    [HttpGet("{id:guid}/webhooks/{hookId:guid}/deliveries")]
    public async Task<ActionResult<IReadOnlyList<WebhookDeliveryDto>>> Deliveries(Guid id, Guid hookId, CancellationToken ct)
    {
        if (await GuardAsync(nameof(Webhook), hookId) is { } refused) return refused;
        if (await FindAsync(id, hookId, ct) is null) return NotFound();
        var rows = await Db.WebhookDeliveries.AsNoTracking().Where(d => d.WebhookId == hookId)
            .OrderByDescending(d => d.CreatedAt).ThenByDescending(d => d.Id).Take(100)
            .Select(d => new { Delivery = d, d.Event.Type, Tower = d.Event.Device.Name })
            .ToListAsync(ct);
        return rows.Select(r => new WebhookDeliveryDto(r.Delivery.Id, r.Delivery.EventId,
            r.Type == LicensedEvent.Ended ? "alarm.ended" : "alarm.started", r.Tower,
            r.Delivery.Status.ToString(), r.Delivery.Attempts, ReportedState.AsUtc(r.Delivery.CreatedAt),
            Utc(r.Delivery.LastAttemptAt),
            r.Delivery.Status == DeliveryStatus.Pending ? Utc(r.Delivery.NextAttemptAt) : null,
            r.Delivery.LastStatusCode, r.Delivery.LastError)).ToList();
    }

    private Task<Webhook?> FindAsync(Guid clientId, Guid hookId, CancellationToken ct) =>
        Db.Webhooks.SingleOrDefaultAsync(w => w.Id == hookId && w.ClientId == clientId && w.DeletedAt == null, ct);

    private IssuedApiKeyDto NewKey(Guid clientId)
    {
        var keyId = Guid.NewGuid();
        var (text, hash) = ApiKeyText.Create(keyId);
        Db.ApiClientKeys.Add(new ApiClientKey
        {
            Id = keyId, ClientId = clientId, SecretHash = hash, CreatedAt = DateTime.UtcNow
        });
        return new IssuedApiKeyDto(clientId, keyId, text);
    }

    private static Task<List<ApiClient>> ClientsAsync(IQueryable<ApiClient> query, CancellationToken ct) =>
        query.AsNoTracking().AsSplitQuery()
            .Include(c => c.Keys)
            .Include(c => c.Grants).ThenInclude(g => g.Area)
            .Include(c => c.Grants).ThenInclude(g => g.Family)
            .OrderBy(c => c.Name).ThenBy(c => c.Id).ToListAsync(ct);

    private static ApiClientDto ToDto(ApiClient c) => new(
        c.Id, c.Name, LicensedController.ScopeNames(c.Scopes),
        c.Grants.Where(g => g.Area is not null).Select(g => new ApiScopeDto(g.AreaId!.Value, g.Area!.Name))
            .OrderBy(s => s.Name).ToList(),
        c.Grants.Where(g => g.Family is not null).Select(g => new ApiScopeDto(g.FamilyId!.Value, g.Family!.Name))
            .OrderBy(s => s.Name).ToList(),
        c.RequestsPerMinute, ReportedState.AsUtc(c.CreatedAt), ReportedState.AsUtc(c.ExpiresAt), Utc(c.RevokedAt),
        c.RevokedAt is not null ? "Revoked" : c.ExpiresAt <= DateTime.UtcNow ? "Expired" : "Active",
        Utc(c.Keys.Max(k => k.LastUsedAt)));

    private static DateTime? Utc(DateTime? at) => at is { } value ? ReportedState.AsUtc(value) : null;
}
