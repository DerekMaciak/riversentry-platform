using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace RiverSentry.Assistant;

public sealed record PlatformAnswer(HttpStatusCode Status, JsonElement Body, string? Error)
{
    public bool Ok => (int)Status is >= 200 and < 300;
}

/// <summary>
/// The platform API as the person who is asking: their own Authorization header (or, in tests, their test
/// headers) and nothing else. This service holds no credential of its own for the platform, so it can never
/// read or change more than they can.
/// </summary>
public sealed class Platform(IHttpClientFactory clients, IHttpContextAccessor http)
{
    public const string ClientName = "platform";
    /// <summary>Only a label: the platform writes "via assistant" beside these requests in its audit log.</summary>
    public const string ViaHeader = "X-RiverSentry-Via";

    public static bool HasCredential(HttpRequest request) =>
        request.Headers.Authorization.Count > 0 || request.Headers.ContainsKey("X-Test-User");

    public async Task<PlatformAnswer> SendAsync(
        HttpMethod method, string path, object? body = null, CancellationToken ct = default)
    {
        var incoming = http.HttpContext!.Request;
        using var request = new HttpRequestMessage(method, path);
        if (incoming.Headers.Authorization.ToString() is { Length: > 0 } authorization)
            request.Headers.TryAddWithoutValidation("Authorization", authorization);
        foreach (var header in incoming.Headers.Where(h => h.Key.StartsWith("X-Test-", StringComparison.OrdinalIgnoreCase)))
            request.Headers.TryAddWithoutValidation(header.Key, (string?)header.Value);
        request.Headers.TryAddWithoutValidation(ViaHeader, "assistant");
        if (body is not null) request.Content = JsonContent.Create(body, body.GetType());

        using var response = await clients.CreateClient(ClientName).SendAsync(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        JsonElement json = default;
        if (text.Length > 0)
        {
            try
            {
                using var document = JsonDocument.Parse(text);
                json = document.RootElement.Clone();
            }
            catch (JsonException)
            {
            }
        }

        string? error = null;
        if (!response.IsSuccessStatusCode)
            error = json.ValueKind == JsonValueKind.Object && json.TryGetProperty("error", out var e)
                && e.GetString() is { } said
                    ? said
                    : response.StatusCode switch
                    {
                        HttpStatusCode.Unauthorized => "Your sign-in has ended. Sign in again.",
                        HttpStatusCode.Forbidden => "Your role does not allow this.",
                        HttpStatusCode.NotFound => "Not found, or you have no access to it.",
                        HttpStatusCode.TooManyRequests => "Too many requests. Wait a minute.",
                        _ => "The platform could not do it."
                    };
        return new(response.StatusCode, json, error);
    }

    public Task<PlatformAnswer> GetAsync(string path, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Get, path, null, ct);

    /// <summary>The user's platform id: the platform has checked their token by answering.</summary>
    public async Task<(Guid? User, HttpStatusCode Status)> WhoAsync(CancellationToken ct)
    {
        var me = await GetAsync("api/v1/me", ct);
        return me.Ok && me.Body.TryGetProperty("id", out var id) ? (id.GetGuid(), me.Status) : (null, me.Status);
    }
}
