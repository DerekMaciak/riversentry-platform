using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Components.Authorization;
using RiverSentry.Diagnostics;
using RiverSentry.Web.Services.Auth;

namespace RiverSentry.Web.Services;

/// <summary>A request the API did not carry out; <see cref="Exception.Message"/> may be shown to the person.</summary>
public sealed class ApiProblem(HttpStatusCode status, string message, string? reference = null)
    : Exception(reference is null ? message : $"{message} Reference {reference}.")
{
    public HttpStatusCode Status { get; } = status;

    /// <summary>The message without its reference.</summary>
    public string Detail { get; } = message;

    public string? Reference { get; } = reference;
}

/// <summary>/api/v1 as the signed-in user. The website has no other way to the data.</summary>
public sealed class PlatformApi(
    IHttpClientFactory clients, AuthenticationStateProvider authentication, TokenStore tokens, SignInMode mode,
    ILogger<PlatformApi> logger)
{
    public const string ClientName = "platform";

    public async Task<T> GetAsync<T>(string path) => (await GetOrNothingAsync<T>(path))
        ?? throw new ApiProblem(HttpStatusCode.NotFound, "Not found.");

    /// <summary>Null when the API answers that there is nothing (204).</summary>
    public async Task<T?> GetOrNothingAsync<T>(string path)
    {
        using var response = await SendRawAsync(HttpMethod.Get, path, null);
        return response.StatusCode == HttpStatusCode.NoContent ? default : await response.Content.ReadFromJsonAsync<T>();
    }

    /// <summary>
    /// Asks the API now, past what <see cref="ReadCache"/> holds: for when something is missing from a held list,
    /// which may only be because it was added a moment ago from somewhere else.
    /// </summary>
    public async Task<T> GetFreshAsync<T>(string path)
    {
        using var response = await SendRawAsync(HttpMethod.Get, path, null, fresh: true);
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    /// <summary>For a change that may answer with nothing (204) or with something to follow.</summary>
    public async Task<T?> SendForOptionalAsync<T>(HttpMethod method, string path)
    {
        using var response = await SendRawAsync(method, path, null);
        return response.StatusCode == HttpStatusCode.NoContent ? default : await response.Content.ReadFromJsonAsync<T>();
    }

    public async Task<string> GetTextAsync(string path)
    {
        using var response = await SendRawAsync(HttpMethod.Get, path, null);
        return await response.Content.ReadAsStringAsync();
    }

    public async Task<T> SendAsync<T>(HttpMethod method, string path, object? body)
    {
        using var response = await SendRawAsync(method, path, body);
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    public async Task<T> PostForAsync<T>(string path)
    {
        using var response = await SendRawAsync(HttpMethod.Post, path, null);
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    public async Task SendAsync(HttpMethod method, string path, object? body = null)
    {
        using var response = await SendRawAsync(method, path, body);
    }

    private async Task<HttpResponseMessage> SendRawAsync(
        HttpMethod method, string path, object? body, bool fresh = false)
    {
        using var request = new HttpRequestMessage(method, path);
        if (fresh) request.Options.Set(ReadCache.Fresh, true);
        if (body is not null) request.Content = JsonContent.Create(body, body.GetType());
        await AuthorizeAsync(request);

        HttpResponseMessage response;
        try
        {
            response = await clients.CreateClient(ClientName).SendAsync(request);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            var reference = ErrorReference.New();
            logger.LogError(ex, "The service could not be reached. Reference {Reference}", reference);
            throw new ApiProblem(HttpStatusCode.ServiceUnavailable,
                "The service could not be reached. Nothing was confirmed.", reference);
        }

        if (response.IsSuccessStatusCode) return response;

        using (response)
        {
            var reference = response.Headers.TryGetValues(ErrorReference.Header, out var values)
                ? ErrorReference.Clean(values.FirstOrDefault()) : null;
            throw new ApiProblem(response.StatusCode, await DescribeAsync(response), reference);
        }
    }

    /// <summary>Puts the signed-in user's own credential on a request, for the API or the assistant service.</summary>
    public async Task AuthorizeAsync(HttpRequestMessage request)
    {
        var user = (await authentication.GetAuthenticationStateAsync()).User;
        if (user.Identity?.IsAuthenticated != true) throw SignInNeeded();

        if (mode.Test)
        {
            Header(request, "X-Test-User", user.FindFirstValue("oid"));
            Header(request, "X-Test-Email", user.FindFirstValue("email"));
            Header(request, "X-Test-Name", user.FindFirstValue("name"));
        }
        else
        {
            var session = user.FindFirstValue(WebSignIn.SessionClaim);
            var held = session is null ? null : await tokens.GetAsync(session);
            if (held is null) throw SignInNeeded();
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", held.AccessToken);
        }
    }

    private static ApiProblem SignInNeeded() => new(HttpStatusCode.Unauthorized, "Your sign-in has ended. Sign in again.");

    private static void Header(HttpRequestMessage request, string name, string? value)
    {
        if (value is not null) request.Headers.Add(name, value);
    }

    private static async Task<string> DescribeAsync(HttpResponseMessage response)
    {
        try
        {
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            if (json.RootElement.TryGetProperty("error", out var error) && error.GetString() is { } text) return text;
        }
        catch (JsonException)
        {
        }

        return response.StatusCode switch
        {
            HttpStatusCode.Unauthorized => "Your sign-in has ended. Sign in again.",
            HttpStatusCode.Forbidden or HttpStatusCode.NotFound => "You do not have access to this.",
            HttpStatusCode.TooManyRequests => "Too many requests. Wait a minute and try again.",
            HttpStatusCode.BadRequest => "Some of the values were not accepted.",
            _ => "That did not work. Nothing was confirmed."
        };
    }
}
