using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.RateLimiting;
using RiverSentry.Contracts.DTOs.V1;

namespace RiverSentry.Web.Services.Auth;

/// <summary>A sign-in waiting to be picked up by the app's web view.</summary>
public sealed record PendingSignIn(IReadOnlyList<Claim> Claims, string? AccessToken, DateTimeOffset Ends);

/// <summary>Codes that work once, for a minute. Held in memory only and never logged.</summary>
public sealed class HandOffCodes(TimeProvider time)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(1);
    public const int MostWaiting = 2000;

    private readonly ConcurrentDictionary<string, (PendingSignIn SignIn, DateTimeOffset Expires)> _codes = new();

    /// <summary>Null when too many are waiting, which only happens if something is wrong.</summary>
    public string? Issue(PendingSignIn signIn)
    {
        var now = time.GetUtcNow();
        foreach (var (key, held) in _codes)
            if (held.Expires <= now) _codes.TryRemove(key, out _);
        if (_codes.Count >= MostWaiting) return null;

        var code = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        _codes[code] = (signIn, now + Lifetime);
        return code;
    }

    public PendingSignIn? Redeem(string? code) =>
        code is not null && _codes.TryRemove(code, out var held) && held.Expires > time.GetUtcNow()
            ? held.SignIn : null;
}

/// <summary>
/// The platform app signs in through the phone's browser and then asks here for its web views to be signed
/// in too. The app proves who it is with its access token, which the API checks. The code and the token
/// travel in headers only, so no link can sign somebody in as somebody else.
/// </summary>
public static class AppHandOff
{
    public const string CodeHeader = "X-RiverSentry-App-Code";
    public const string AppSessionClaim = "rs_app";
    private const string Policy = "app-hand-off";

    public static void AddRiverSentryAppHandOff(this WebApplicationBuilder builder)
    {
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<HandOffCodes>();
        builder.Services.AddRateLimiter(options =>
        {
            options.OnRejected = async (context, ct) =>
            {
                context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                await context.HttpContext.Response.WriteAsJsonAsync(new { error = "Too many attempts." }, ct);
            };
            options.AddPolicy(Policy, context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1) }));
        });
    }

    public static void MapRiverSentryAppHandOff(this WebApplication app)
    {
        var mode = app.Services.GetRequiredService<SignInMode>();
        if (!mode.Available) return;

        app.MapPost("/auth/app/code", async (
            HttpContext context, IHttpClientFactory clients, HandOffCodes codes, TimeProvider time) =>
        {
            context.Response.Headers.CacheControl = "no-store";

            using var me = new HttpRequestMessage(HttpMethod.Get, "api/v1/me");
            string? token = null;
            if (mode.Test)
            {
                foreach (var name in new[] { "X-Test-User", "X-Test-Email", "X-Test-Name" })
                    if (context.Request.Headers[name] is [{ Length: > 0 } value]) me.Headers.Add(name, value);
                if (!me.Headers.Contains("X-Test-User")) return Refused();
            }
            else
            {
                if (!AuthenticationHeaderValue.TryParse(context.Request.Headers.Authorization, out var header)
                    || header.Scheme != "Bearer" || string.IsNullOrEmpty(header.Parameter))
                    return Refused();
                me.Headers.Authorization = header;
                token = header.Parameter;
            }

            MeDto? person;
            try
            {
                using var response = await clients.CreateClient(PlatformApi.ClientName).SendAsync(me, context.RequestAborted);
                if (response.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden)
                    return Refused();
                if (!response.IsSuccessStatusCode) return Unreachable();
                person = await response.Content.ReadFromJsonAsync<MeDto>(context.RequestAborted);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
            {
                return Unreachable();
            }
            if (person is null) return Unreachable();

            var claims = new List<Claim>
            {
                new(AppSessionClaim, "1"), new(WebSignIn.SessionClaim, Guid.NewGuid().ToString("N"))
            };
            if (person.DisplayName is { } display) claims.Add(new Claim("name", display));

            // The API accepted the token, so what it says about itself can be read.
            var ends = token is null ? time.GetUtcNow().AddHours(1) : ExpiryOf(token);
            if (ends is null || ends <= time.GetUtcNow()) return Refused();

            if (mode.Test)
            {
                claims.Add(new Claim("oid", context.Request.Headers["X-Test-User"].ToString()));
                if (context.Request.Headers["X-Test-Email"] is [{ Length: > 0 } email]) claims.Add(new Claim("email", email));
            }

            var code = codes.Issue(new PendingSignIn(claims, token, ends.Value));
            return code is null ? Unreachable() : Results.Json(new { code, sessionEnds = ends.Value });
        }).RequireRateLimiting(Policy).DisableAntiforgery();

        app.MapGet("/auth/app/open", async (HttpContext context, HandOffCodes codes, string? returnUrl) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            if (codes.Redeem(context.Request.Headers[CodeHeader]) is not { } signIn)
                return Results.Redirect("/account?notice=failed&shell=mobile&appv=2");

            var properties = new AuthenticationProperties
            {
                // The web session ends with the token: the app keeps the means to renew, the website does not.
                IsPersistent = true,
                ExpiresUtc = signIn.Ends,
                AllowRefresh = false
            };
            if (signIn.AccessToken is { } access)
                properties.StoreTokens(
                [
                    new AuthenticationToken { Name = "access_token", Value = access },
                    new AuthenticationToken
                    {
                        Name = "expires_at",
                        Value = signIn.Ends.ToString("o", System.Globalization.CultureInfo.InvariantCulture)
                    }
                ]);

            await context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,
                new ClaimsPrincipal(new ClaimsIdentity(signIn.Claims, "App", "name", ClaimTypes.Role)), properties);
            return Results.Redirect(WebSignIn.Local(returnUrl));
        });

        static IResult Refused() => Results.Json(new { error = "Sign-in was not accepted." }, statusCode: 401);
        static IResult Unreachable() => Results.Json(new { error = "The service could not be reached." }, statusCode: 503);
    }

    /// <summary>The "exp" of a JWT, or null when it has none.</summary>
    public static DateTimeOffset? ExpiryOf(string jwt)
    {
        var parts = jwt.Split('.');
        if (parts.Length != 3) return null;
        try
        {
            using var json = JsonDocument.Parse(Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlDecode(parts[1]));
            return json.RootElement.TryGetProperty("exp", out var exp) && exp.TryGetInt64(out var seconds)
                ? DateTimeOffset.FromUnixTimeSeconds(seconds) : null;
        }
        catch (Exception ex) when (ex is FormatException or JsonException or ArgumentException)
        {
            return null;
        }
    }
}
