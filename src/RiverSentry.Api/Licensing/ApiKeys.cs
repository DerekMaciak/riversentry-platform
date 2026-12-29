using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using RiverSentry.Domain.Entities;
using RiverSentry.Infrastructure.Data;

namespace RiverSentry.Api.Licensing;

/// <summary>"rsk_{key id}_{secret}". The secret is 256 random bits; only its SHA-256 is stored.</summary>
public static class ApiKeyText
{
    public static string NewSecret() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
        .TrimEnd('=').Replace('+', '-').Replace('/', '.');

    public static (string Text, string SecretHash) Create(Guid keyId)
    {
        var secret = NewSecret();
        return ($"rsk_{keyId:N}_{secret}", Hash(secret));
    }

    public static string Hash(string secret) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));

    public static (Guid KeyId, string Secret)? Parse(string? text)
    {
        var parts = text?.Split('_');
        return parts is ["rsk", { Length: 32 } id, { Length: >= 20 and <= 100 } secret]
            && Guid.TryParseExact(id, "N", out var keyId)
                ? (keyId, secret)
                : null;
    }
}

/// <summary>The client whose key was checked for this request.</summary>
public sealed record LicensedCaller(Guid ClientId, LicenceScope Scopes, int RequestsPerMinute);

/// <summary>Why a presented key was not accepted; recorded in the audit log, never told to the caller.</summary>
public sealed record KeyRefusal(string? KeyId, string Reason);

/// <summary>
/// Checks "Authorization: ApiKey rsk_..." on /api/licensed, before the rate limits so that each client has
/// its own. It only identifies; the controller refuses.
/// </summary>
public sealed class ApiKeyMiddleware(RequestDelegate next)
{
    public const string Scheme = "ApiKey ";
    public const string CallerItem = "RiverSentry.LicensedCaller";
    public const string RefusalItem = "RiverSentry.KeyRefusal";

    public async Task InvokeAsync(HttpContext context, RiverSentryDbContext db)
    {
        if (context.Request.Path.StartsWithSegments("/api/licensed"))
        {
            var header = context.Request.Headers.Authorization.ToString();
            if (header.Length > 0) await IdentifyAsync(context, db, header);
        }
        await next(context);
    }

    private static async Task IdentifyAsync(HttpContext context, RiverSentryDbContext db, string header)
    {
        var presented = header.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase)
            ? ApiKeyText.Parse(header[Scheme.Length..].Trim())
            : null;
        if (presented is not { } key)
        {
            context.Items[RefusalItem] = new KeyRefusal(null, "Not an API key");
            return;
        }

        var row = await db.ApiClientKeys.Include(k => k.Client)
            .SingleOrDefaultAsync(k => k.Id == key.KeyId, context.RequestAborted);
        var now = DateTime.UtcNow;
        var reason = row is null || !CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(ApiKeyText.Hash(key.Secret)), Encoding.ASCII.GetBytes(row.SecretHash))
            ? "Wrong API key"
            : row.RevokedAt is not null ? "Revoked API key"
            : row.Client.RevokedAt is not null ? "Revoked client"
            : row.Client.ExpiresAt <= now ? "Expired client"
            : null;
        if (reason is not null)
        {
            context.Items[RefusalItem] = new KeyRefusal(key.KeyId.ToString(), reason);
            return;
        }

        context.Items[CallerItem] = new LicensedCaller(row!.ClientId, row.Client.Scopes, row.Client.RequestsPerMinute);
        if (row.LastUsedAt is not { } used || now - used > TimeSpan.FromMinutes(5))
        {
            row.LastUsedAt = now;
            await db.SaveChangesAsync(context.RequestAborted);
        }
        db.ChangeTracker.Clear();
    }
}
