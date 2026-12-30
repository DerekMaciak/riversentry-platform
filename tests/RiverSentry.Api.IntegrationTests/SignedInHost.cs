using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using RiverSentry.Domain.Entities;
using RiverSentry.Infrastructure.Data;
using RiverSentry.Testing;

namespace RiverSentry.Api.IntegrationTests;

/// <summary>The API on its own database with the Testing-only identity.</summary>
internal sealed class SignedInHost : IAsyncDisposable
{
    public const string FirstAdminEmail = "first.admin@example.test";

    private readonly TestDatabase _database = new();
    public WebApplicationFactory<Program> Factory { get; }

    public SignedInHost(Action<IWebHostBuilder>? configure = null)
    {
        Factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("ConnectionStrings:DefaultConnection", _database.ConnectionString);
            builder.UseSetting("Authentication:Test:Enabled", "true");
            // Tests run the notification evaluator themselves.
            builder.UseSetting("Notifications:Worker", "false");
            builder.UseSetting("Admin:FirstAdminEmail", FirstAdminEmail);
            builder.UseSetting("RateLimits:SignedInPerMinute", "100000");
            builder.UseSetting("RateLimits:AnonymousPerMinute", "100000");
            configure?.Invoke(builder);
        });
    }

    public HttpClient Anonymous() => Factory.CreateClient();

    public HttpClient As(AppUser user) => As(user.ExternalId);

    public HttpClient As(string externalId, string? email = null, bool verified = true)
    {
        var client = Factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-User", externalId);
        if (email is not null) client.DefaultRequestHeaders.Add("X-Test-Email", email);
        if (!verified) client.DefaultRequestHeaders.Add("X-Test-Email-Verified", "false");
        return client;
    }

    public async Task<T> DbAsync<T>(Func<RiverSentryDbContext, Task<T>> work)
    {
        using var scope = Factory.Services.CreateScope();
        return await work(scope.ServiceProvider.GetRequiredService<RiverSentryDbContext>());
    }

    public Task SaveAsync(params object[] entities) => DbAsync(db =>
    {
        db.AddRange(entities);
        return db.SaveChangesAsync();
    });

    public static async Task<JsonElement> JsonAsync(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    public async ValueTask DisposeAsync()
    {
        await Factory.DisposeAsync();
        await _database.DisposeAsync();
    }
}
