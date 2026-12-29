using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Options;

namespace RiverSentry.Web.Services.Auth;

public sealed record TokenSet(string AccessToken, string? RefreshToken, DateTimeOffset ExpiresAt);

/// <summary>
/// The signed-in users' tokens, for the live page connection which cannot read the cookie later.
/// Filled from the cookie on each page load, so a restart signs nobody out. Never logged.
/// </summary>
public sealed class TokenStore(
    IHttpClientFactory clients, IServiceProvider services, ILogger<TokenStore> logger)
{
    public const string HttpClientName = "tokens";
    private static readonly TimeSpan RefreshBefore = TimeSpan.FromMinutes(5);

    private sealed class Entry
    {
        public TokenSet? Tokens;
        public readonly SemaphoreSlim Refreshing = new(1, 1);
    }

    private readonly ConcurrentDictionary<string, Entry> _sessions = new();
    private readonly ConcurrentDictionary<string, DateTimeOffset> _signedOut = new();

    public void Seed(string session, TokenSet tokens)
    {
        var entry = _sessions.GetOrAdd(session, _ => new Entry());
        lock (entry)
        {
            if (entry.Tokens is null || tokens.ExpiresAt > entry.Tokens.ExpiresAt) entry.Tokens = tokens;
        }
    }

    public bool IsSignedOut(string session) => _signedOut.ContainsKey(session);

    public void SignOut(string session)
    {
        _signedOut[session] = DateTimeOffset.UtcNow;
        _sessions.TryRemove(session, out _);
    }

    /// <summary>Tokens that can still be used, refreshed when near their end. Null means sign in again.</summary>
    public async Task<TokenSet?> GetAsync(string session, CancellationToken ct = default)
    {
        if (!_sessions.TryGetValue(session, out var entry) || entry.Tokens is not { } tokens) return null;
        if (tokens.ExpiresAt - DateTimeOffset.UtcNow > RefreshBefore) return tokens;

        await entry.Refreshing.WaitAsync(ct);
        try
        {
            tokens = entry.Tokens!;
            if (tokens.ExpiresAt - DateTimeOffset.UtcNow > RefreshBefore) return tokens;

            if (await RefreshAsync(tokens, ct) is { } renewed)
            {
                lock (entry) entry.Tokens = renewed;
                return renewed;
            }
        }
        finally
        {
            entry.Refreshing.Release();
        }

        return tokens.ExpiresAt > DateTimeOffset.UtcNow ? tokens : null;
    }

    private async Task<TokenSet?> RefreshAsync(TokenSet tokens, CancellationToken ct)
    {
        if (tokens.RefreshToken is null) return null;

        try
        {
            var options = services.GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>().Get(WebSignIn.EntraScheme);
            var entra = services.GetRequiredService<WebEntraOptions>();
            var configuration = await options.ConfigurationManager!.GetConfigurationAsync(ct);

            using var client = clients.CreateClient(HttpClientName);
            using var response = await client.PostAsync(configuration.TokenEndpoint,
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "refresh_token",
                    ["client_id"] = entra.ClientId!,
                    ["client_secret"] = entra.ClientSecret!,
                    ["refresh_token"] = tokens.RefreshToken,
                    ["scope"] = $"openid profile offline_access {entra.ApiScope}"
                }), ct);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Token refresh was refused ({Status}).", (int)response.StatusCode);
                return null;
            }

            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            var root = json.RootElement;
            return new TokenSet(
                root.GetProperty("access_token").GetString()!,
                root.TryGetProperty("refresh_token", out var next) ? next.GetString() : tokens.RefreshToken,
                DateTimeOffset.UtcNow.AddSeconds(root.GetProperty("expires_in").GetInt32()));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning("Token refresh failed: {Type}", ex.GetType().Name);
            return null;
        }
    }
}
