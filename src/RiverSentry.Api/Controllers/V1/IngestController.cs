using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using RiverSentry.Api.Hubs;
using RiverSentry.Api.Security;
using RiverSentry.Contracts.Ingest;
using RiverSentry.Domain.Entities;
using RiverSentry.Infrastructure.Data;
using RiverSentry.Infrastructure.Ingest;

namespace RiverSentry.Api.Controllers.V1;

/// <summary>
/// Towers upload here, with their own key instead of a person's sign-in. docs/tower-ingest-api.md.
/// </summary>
[ApiController]
[Route("api/v1/ingest")]
[AllowAnonymous] // the key is checked here
public sealed class IngestController(
    RiverSentryDbContext db, TowerIngestService ingest, IHubContext<AlertHub> hub, IMemoryCache cache,
    ILogger<IngestController> logger, Licensing.WebhookSignal webhooks,
    Notifications.NotificationSignal notifications)
    : ControllerBase
{
    public const string Scheme = "Tower ";

    /// <summary>Sent to every screen after an upload changed something. It carries no data.</summary>
    public const string ChangedMessage = "TowersChanged";

    [HttpPost]
    [RequestSizeLimit(IngestRequest.MaxBytes)]
    public async Task<IActionResult> Upload(CancellationToken ct)
    {
        var header = Request.Headers.Authorization.ToString();
        var parsed = header.StartsWith(Scheme, StringComparison.Ordinal)
            ? TowerKeyText.Parse(header[Scheme.Length..].Trim())
            : null;
        if (parsed is not { } presented) return await RefuseAsync(401, null, "No tower key");

        var key = await db.TowerKeys.Include(k => k.Device).SingleOrDefaultAsync(k => k.Id == presented.KeyId, ct);
        var matches = key is not null && CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(TowerKeyText.Hash(presented.Secret)), Encoding.ASCII.GetBytes(key.SecretHash));
        if (!matches) return await RefuseAsync(401, presented.KeyId.ToString(), "Wrong tower key");
        if (key!.RevokedAt is not null) return await RefuseAsync(401, key.Id.ToString(), "Revoked tower key");

        var gateway = key.Device;
        HttpContext.Items[HttpCurrentActor.TowerItem] = gateway.Id;

        using var body = new MemoryStream();
        try
        {
            await Request.Body.CopyToAsync(body, ct);
        }
        catch (BadHttpRequestException)
        {
            return StatusCode(StatusCodes.Status413PayloadTooLarge);
        }
        if (body.Length > IngestRequest.MaxBytes) return StatusCode(StatusCodes.Status413PayloadTooLarge);
        if (IngestRequest.Decode(body.ToArray()) is not { } request)
            return BadRequest(new { error = "Not a well-formed upload. Nothing was saved." });

        // A key taken from one tower cannot be used under another tower's number.
        if (request.GatewayNodeId != TowerNodeId.FromMac(gateway.MacAddress))
            return await RefuseAsync(403, key.Id.ToString(), "The key is another tower's");

        if (key.LastUsedAt is not { } used || DateTime.UtcNow - used > TimeSpan.FromMinutes(5))
        {
            key.LastUsedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
        }

        var outcome = await ingest.IngestAsync(gateway, request, ct);
        foreach (var tower in outcome.BadSignatures)
        {
            // Once a day for each tower: a tower repeats what was not accepted.
            var seen = $"bad-signature:{tower}:{DateTime.UtcNow:yyyyMMdd}";
            if (cache.TryGetValue(seen, out _)) continue;
            cache.Set(seen, true, TimeSpan.FromDays(1));
            await Refusals.RecordAsync(HttpContext, "Device", tower.ToString(), "Bad tower signature");
        }
        if (outcome.Changed)
        {
            cache.Remove(LiveController.PublicKey);
            webhooks.Nudge();
            cache.Remove(Monitoring.MonitorController.PublicKey);
            notifications.Nudge();
            try
            {
                await hub.Clients.All.SendAsync(ChangedMessage, CancellationToken.None);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Screens could not be told of an upload; they will refresh by themselves.");
            }
        }
        return File(outcome.Response.Encode(), "application/octet-stream");
    }

    private async Task<IActionResult> RefuseAsync(int status, string? key, string reason)
    {
        await Refusals.RecordAsync(HttpContext, nameof(TowerKey), key, reason);
        return StatusCode(status);
    }
}
