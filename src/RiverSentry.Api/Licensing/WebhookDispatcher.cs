using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using RiverSentry.Domain.Entities;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Api.Licensing;

/// <summary>Wakes the delivery loop when towers have uploaded something.</summary>
public sealed class WebhookSignal
{
    private readonly Channel<bool> _channel =
        Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

    public void Nudge() => _channel.Writer.TryWrite(true);

    public async Task WaitAsync(TimeSpan atMost, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(atMost);
        try
        {
            await _channel.Reader.ReadAsync(limit.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
        }
    }
}

/// <summary>
/// Queues each new event for each webhook that may see it, then sends what is due. A delivery that fails is
/// tried again later without holding back newer ones. Customers may receive an event twice, never a changed one.
/// </summary>
public sealed class WebhookDispatcher(
    IServiceScopeFactory scopes, IHttpClientFactory clients, IDataProtectionProvider protection,
    ILogger<WebhookDispatcher> logger)
{
    public const string ClientName = "webhooks";
    private const string Purpose = "RiverSentry.WebhookSecret";

    /// <summary>The wait after each failed attempt; after the last one the delivery is given up.</summary>
    public static readonly TimeSpan[] Backoff =
    [
        TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(10), TimeSpan.FromHours(1),
        TimeSpan.FromHours(6)
    ];

    /// <summary>Failed attempts in a row, over all its deliveries, that turn a webhook off.</summary>
    public const int DisableAfter = 15;

    /// <summary>An older alarm is not sent: it could be taken for one happening now. It can still be polled.</summary>
    public static readonly TimeSpan SendWithin = TimeSpan.FromHours(24);

    private static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(10);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>How often to look while a webhook is on: retries fall due, and slow saves finish.</summary>
    public static readonly TimeSpan Busy = TimeSpan.FromSeconds(10);

    /// <summary>
    /// With no webhook on, the database is left alone (a serverless one can then pause). An upload or a
    /// webhook change wakes the loop at once.
    /// </summary>
    public static readonly TimeSpan Idle = TimeSpan.FromHours(1);

    private readonly SemaphoreSlim _running = new(1, 1);

    /// <summary>How long the loop may sleep after the last pass.</summary>
    public TimeSpan NextWait { get; private set; } = Busy;

    public string Protect(string secret) => protection.CreateProtector(Purpose).Protect(secret);

    /// <summary>One pass: queue and send. Returns how many deliveries were attempted.</summary>
    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        await _running.WaitAsync(ct);
        try
        {
            await QueueAsync(ct);
            return await SendDueAsync(ct);
        }
        finally
        {
            _running.Release();
        }
    }

    private async Task QueueAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RiverSentryDbContext>();
        var views = scope.ServiceProvider.GetRequiredService<LicensedViews>();
        var now = DateTime.UtcNow;

        var ids = await db.Webhooks.AsNoTracking()
            .Where(w => w.Enabled && w.DeletedAt == null && w.Client.RevokedAt == null && w.Client.ExpiresAt > now)
            .Select(w => w.Id).ToListAsync(ct);
        NextWait = ids.Count == 0 ? Idle : Busy;
        if (ids.Count == 0) return;

        foreach (var id in ids)
        {
            db.ChangeTracker.Clear();
            var hook = await db.Webhooks.Include(w => w.Client).SingleAsync(w => w.Id == id, ct);
            var bound = await views.CommittedBoundAsync(ct);
            if (hook.QueuedUpTo >= bound - 1) continue;

            const int Batch = 200;
            var events = hook.Client.Scopes.HasFlag(LicenceScope.Alarms)
                ? await views.EventsAsync(hook.ClientId, hook.QueuedUpTo, bound, Batch, ct)
                : [];
            foreach (var item in events)
                db.WebhookDeliveries.Add(new WebhookDelivery
                {
                    Id = Guid.CreateVersion7(), WebhookId = hook.Id, EventId = item.Id, CreatedAt = now,
                    NextAttemptAt = now
                });
            hook.QueuedUpTo = events.Count == Batch ? LicensedViews.Position(events[^1].Version) : bound - 1;
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex)
            {
                // Changed by an administrator, or queued by another instance: the next pass looks again.
                logger.LogInformation(ex, "Webhook {Webhook} was busy.", id);
            }
        }
    }

    private sealed record Job(Guid DeliveryId, string Url, string Secret, Guid EventId, string Body);

    private sealed record Result(Guid DeliveryId, bool Delivered, int? StatusCode, string? Error, DateTime At);

    private async Task<int> SendDueAsync(CancellationToken ct)
    {
        var jobs = await ClaimAsync(ct);
        if (jobs.Count == 0) return 0;

        var results = await Task.WhenAll(jobs.Select(job => SendAsync(job, ct)));

        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RiverSentryDbContext>();
        foreach (var result in results.OrderBy(r => r.At))
        {
            for (var attempt = 0; attempt < 3; attempt++)
            {
                db.ChangeTracker.Clear();
                try
                {
                    await RecordAsync(db, result, ct);
                    break;
                }
                catch (DbUpdateConcurrencyException ex)
                {
                    logger.LogInformation(ex, "A webhook changed while its result was saved; trying again.");
                }
            }
        }
        return jobs.Count;
    }

    /// <summary>Takes due deliveries, checking again that each may still be sent.</summary>
    private async Task<List<Job>> ClaimAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RiverSentryDbContext>();
        var views = scope.ServiceProvider.GetRequiredService<LicensedViews>();
        var now = DateTime.UtcNow;

        var due = (await db.WebhookDeliveries.Include(d => d.Webhook).ThenInclude(w => w.Client).Include(d => d.Event)
                .Where(d => d.Status == DeliveryStatus.Pending && d.NextAttemptAt <= now && d.Webhook.Enabled
                    && d.Webhook.DeletedAt == null)
                .OrderBy(d => d.NextAttemptAt).ThenBy(d => d.Id).Take(100).ToListAsync(ct))
            // So one webhook's backlog cannot crowd out the others.
            .GroupBy(d => d.WebhookId).SelectMany(g => g.Take(5)).ToList();

        var jobs = new List<Job>();
        foreach (var delivery in due)
        {
            var hook = delivery.Webhook;
            if (!hook.Client.IsActive(now) || !hook.Client.Scopes.HasFlag(LicenceScope.Alarms)
                || !await views.MayStillSeeAsync(hook.ClientId, delivery.EventId, ct))
            {
                delivery.Status = DeliveryStatus.Cancelled;
                delivery.LastError = "No longer within what the client may see";
                continue;
            }
            if (now - DateTime.SpecifyKind(delivery.Event.RecordedAt, DateTimeKind.Utc) > SendWithin)
            {
                delivery.Status = DeliveryStatus.Expired;
                delivery.LastError = "Too old to send; poll for it";
                continue;
            }

            string secret;
            try
            {
                secret = protection.CreateProtector(Purpose).Unprotect(hook.SecretProtected);
            }
            catch (CryptographicException ex)
            {
                logger.LogError(ex, "The signing secret of webhook {Webhook} cannot be read.", hook.Id);
                Disable(hook, "The signing secret can no longer be read. Delete this webhook and add it again.");
                continue;
            }

            var body = JsonSerializer.Serialize((await views.DescribeAsync([delivery.Event], ct))[0], Json);
            // A lease: if this process dies, it is tried again.
            delivery.NextAttemptAt = now.AddMinutes(2);
            jobs.Add(new Job(delivery.Id, hook.Url, secret, delivery.EventId, body));
        }
        if (db.ChangeTracker.HasChanges()) await db.SaveChangesAsync(ct);
        return jobs;
    }

    private async Task<Result> SendAsync(Job job, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(SendTimeout);
        try
        {
            // Stored addresses were checked when registered; the scheme is checked again in case.
            if (!job.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                return new Result(job.DeliveryId, false, null, "Not an https address", DateTime.UtcNow);

            using var request = new HttpRequestMessage(HttpMethod.Post, job.Url)
            {
                Content = new StringContent(job.Body, Encoding.UTF8, "application/json")
            };
            var time = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            request.Headers.Add(WebhookTransport.SignatureHeader,
                WebhookTransport.Signature(job.Secret, time, job.Body));
            request.Headers.Add("RiverSentry-Event-Id", job.EventId.ToString());
            request.Headers.Add("RiverSentry-Delivery-Id", job.DeliveryId.ToString());
            request.Headers.Add("User-Agent", "RiverSentry-Webhooks/1");

            // The answer's body is never read: only its status counts.
            using var response = await clients.CreateClient(ClientName)
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            var code = (int)response.StatusCode;
            var error = response.IsSuccessStatusCode ? null
                : code is >= 300 and < 400 ? "Redirects are not followed"
                : "Answered " + code.ToString(CultureInfo.InvariantCulture);
            return new Result(job.DeliveryId, response.IsSuccessStatusCode, code, error, DateTime.UtcNow);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            // Fixed words only: an exception message can carry what the other end sent.
            var error = ex is OperationCanceledException ? "No answer in time"
                : ex.Message.Contains(WebhookAddress.NotAllowed) || ex.InnerException?.Message.Contains(WebhookAddress.NotAllowed) == true
                    ? WebhookAddress.NotAllowed
                    : "Could not connect securely";
            return new Result(job.DeliveryId, false, null, error, DateTime.UtcNow);
        }
    }

    private static async Task RecordAsync(RiverSentryDbContext db, Result result, CancellationToken ct)
    {
        var delivery = await db.WebhookDeliveries.Include(d => d.Webhook)
            .SingleOrDefaultAsync(d => d.Id == result.DeliveryId, ct);
        if (delivery is null) return;
        var hook = delivery.Webhook;

        delivery.Attempts++;
        delivery.LastAttemptAt = result.At;
        delivery.LastStatusCode = result.StatusCode;
        delivery.LastError = result.Error;
        if (result.Delivered)
        {
            delivery.Status = DeliveryStatus.Delivered;
            delivery.DeliveredAt = result.At;
            hook.ConsecutiveFailures = 0;
        }
        else
        {
            if (delivery.Status == DeliveryStatus.Pending)
            {
                if (delivery.Attempts > Backoff.Length) delivery.Status = DeliveryStatus.Failed;
                else delivery.NextAttemptAt = result.At + Backoff[delivery.Attempts - 1];
            }
            hook.ConsecutiveFailures++;
            if (hook.Enabled && hook.ConsecutiveFailures >= DisableAfter)
                Disable(hook, $"Turned off after {DisableAfter} failed attempts in a row.");
        }
        await db.SaveChangesAsync(ct);
    }

    private static void Disable(Webhook hook, string reason)
    {
        hook.Enabled = false;
        hook.DisabledAt = DateTime.UtcNow;
        hook.DisabledReason = reason;
    }
}

public sealed class WebhookWorker(WebhookDispatcher dispatcher, WebhookSignal signal, ILogger<WebhookWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await dispatcher.RunOnceAsync(stoppingToken);
                await signal.WaitAsync(dispatcher.NextWait, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Webhook deliveries could not be run; trying again.");
                await Task.Delay(WebhookDispatcher.Busy, stoppingToken);
            }
        }
    }
}
