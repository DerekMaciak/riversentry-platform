using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using RiverSentry.Infrastructure.Data;
using RiverSentry.Testing;

namespace RiverSentry.Api.IntegrationTests;

/// <summary>
/// Real token validation, with a signing key made here in place of the one Entra publishes.
/// </summary>
public sealed class TokenTests : IAsyncLifetime
{
    private const string Tenant = "11111111-2222-3333-4444-555555555555";
    private const string Client = "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee";
    private const string Issuer = $"https://{Tenant}.ciamlogin.com/{Tenant}/v2.0";
    private const string AdminEmail = "admin@example.test";

    private readonly TestDatabase _database = new();
    private readonly RsaSecurityKey _key = new(RSA.Create(2048)) { KeyId = "test" };
    private WebApplicationFactory<Program> _factory = null!;

    public Task InitializeAsync()
    {
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("ConnectionStrings:DefaultConnection", _database.ConnectionString);
            builder.UseSetting("Authentication:Entra:TenantId", Tenant);
            builder.UseSetting("Authentication:Entra:ClientId", Client);
            builder.UseSetting("Authentication:Entra:TrustLocalAccountEmail", "true");
            builder.UseSetting("Admin:FirstAdminEmail", AdminEmail);
            builder.ConfigureTestServices(services => services.PostConfigure<JwtBearerOptions>(
                JwtBearerDefaults.AuthenticationScheme, options =>
                {
                    var published = new OpenIdConnectConfiguration { Issuer = Issuer };
                    published.SigningKeys.Add(_key);
                    options.Configuration = published;
                    options.ConfigurationManager = new Microsoft.IdentityModel.Protocols.StaticConfigurationManager<OpenIdConnectConfiguration>(published);
                }));
        });
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _database.DisposeAsync();
    }

    private string Token(Action<Dictionary<string, object>>? change = null, SecurityKey? key = null,
        string issuer = Issuer, string audience = Client, DateTime? expires = null)
    {
        var claims = new Dictionary<string, object>
        {
            ["oid"] = Guid.NewGuid().ToString(), ["tid"] = Tenant, ["scp"] = "access_as_user", ["name"] = "A person"
        };
        change?.Invoke(claims);
        var until = expires ?? DateTime.UtcNow.AddHours(1);

        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer, Audience = audience, Claims = claims,
            NotBefore = until.AddHours(-2), IssuedAt = until.AddHours(-2), Expires = until,
            SigningCredentials = new SigningCredentials(key ?? _key, SecurityAlgorithms.RsaSha256)
        });
    }

    private async Task<HttpStatusCode> MeAsync(string token)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return (await client.GetAsync("/api/v1/me")).StatusCode;
    }

    [Fact]
    public async Task A_good_token_is_accepted() => Assert.Equal(HttpStatusCode.OK, await MeAsync(Token()));

    [Fact]
    public async Task Bad_tokens_are_refused()
    {
        var cases = new Dictionary<string, string>
        {
            ["other audience"] = Token(audience: "someone-else"),
            ["other issuer"] = Token(issuer: "https://elsewhere.example/v2.0"),
            ["expired"] = Token(expires: DateTime.UtcNow.AddHours(-1)),
            ["other key"] = Token(key: new RsaSecurityKey(RSA.Create(2048)) { KeyId = "test" }),
            ["no scope"] = Token(c => c.Remove("scp")),
            ["other scope"] = Token(c => c["scp"] = "User.Read"),
            ["other tenant"] = Token(c => c["tid"] = "99999999-0000-0000-0000-000000000000"),
            ["no user"] = Token(c => c.Remove("oid")),
            ["not a token"] = "nonsense",
            ["unsigned"] = string.Join('.', Token().Split('.')[..2]) + "."
        };

        foreach (var (name, token) in cases)
            Assert.True(await MeAsync(token) == HttpStatusCode.Unauthorized, name);
    }

    [Theory]
    [InlineData(null, null, true)]             // a local account
    [InlineData("google.com", null, false)]    // another provider vouching for nothing
    [InlineData("google.com", "xms_edov", true)]
    [InlineData("google.com", "email_verified", true)]
    public async Task The_administrator_address_must_be_vouched_for(string? provider, string? vouch, bool admin)
    {
        var status = await MeAsync(Token(claims =>
        {
            claims["email"] = AdminEmail;
            if (provider is not null) claims["idp"] = provider;
            if (vouch is not null) claims[vouch] = true;
        }));

        Assert.Equal(HttpStatusCode.OK, status);
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RiverSentryDbContext>();
        Assert.Equal(admin, await db.Users.AnyAsync(u => u.IsPlatformAdmin));
    }

    [Fact]
    public async Task The_test_headers_mean_nothing_when_tokens_are_used()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-User", "me");

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/me")).StatusCode);
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Development")]
    public void The_test_identity_stops_the_API_from_starting_outside_tests(string environment)
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            builder.UseSetting("Authentication:Test:Enabled", "true");
            builder.UseSetting("ConnectionStrings:DefaultConnection", _database.ConnectionString);
        });

        var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        Assert.Contains("only allowed in the Testing environment", error.ToString());
    }
}
