using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Caching.Memory;
using RiverSentry.Api.Hubs;
using RiverSentry.Api.Remote;
using RiverSentry.Api.Security;
using RiverSentry.Contracts.Remote;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Api.Controllers.V1;

/// <summary>
/// Towers with Wi-Fi ask here for remote commands, with the same key as /api/v1/ingest
/// (firmware docs/remote-commands-tower-contract.md).
/// </summary>
[ApiController]
[Route("api/v1/tower-commands")]
[AllowAnonymous] // the key is checked here
public sealed class TowerCommandsController(
    RiverSentryDbContext db, RemoteDelivery delivery, RiverSentry.Api.FollowLists.FollowDelivery follows, IHubContext<AlertHub> hub, IMemoryCache cache,
    ILogger<TowerCommandsController> logger)
    : ControllerBase
{
    [HttpPost]
    [RequestSizeLimit(RemoteDelivery.MaxRequest)]
    public async Task<IActionResult> Poll(CancellationToken ct)
    {
        if (await TowerAuth.KeyAsync(HttpContext, db, ct) is not { } key) return StatusCode(401);

        using var body = new MemoryStream();
        try
        {
            await Request.Body.CopyToAsync(body, ct);
        }
        catch (BadHttpRequestException)
        {
            return StatusCode(StatusCodes.Status413PayloadTooLarge);
        }
        if (body.Length > RemoteDelivery.MaxRequest) return StatusCode(StatusCodes.Status413PayloadTooLarge);
        if (RemoteWire.DecodeRecords(body.ToArray()) is not { } frames)
            return BadRequest(new { error = "Not well-formed records. Nothing was saved." });

        var outcome = await delivery.PollAsync(key.Device, frames, ct);
        // Follow lists ride the same poll, in whatever room the commands leave.
        var (lists, taken) = await follows.PollAsync(
            key.Device, frames, RemoteDelivery.MaxReply - (outcome.Reply?.Length ?? 0), ct);
        if (outcome.Unverified + taken.Unverified > 0)
        {
            // Once a day for each tower: a tower repeats what was not accepted.
            var seen = $"bad-answer:{key.DeviceId}:{DateTime.UtcNow:yyyyMMdd}";
            if (!cache.TryGetValue(seen, out _))
            {
                cache.Set(seen, true, TimeSpan.FromDays(1));
                await Refusals.RecordAsync(HttpContext, "Device", key.DeviceId.ToString(),
                    outcome.Unverified > 0
                    ? "Unverified answer to a remote command" : "Unverified follow-list report");
            }
        }
        if (outcome.Reply is not { } reply) return StatusCode(StatusCodes.Status503ServiceUnavailable);

        if (outcome.Changed)
        {
            cache.Remove(LiveController.PublicKey);
            cache.Remove(Monitoring.MonitorController.PublicKey);
            try
            {
                await hub.Clients.All.SendAsync(IngestController.ChangedMessage, CancellationToken.None);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Screens could not be told of a remote command; they will refresh by themselves.");
            }
        }
        return File([.. reply, .. lists], "application/octet-stream");
    }
}
