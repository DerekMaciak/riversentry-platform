using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;

namespace RiverSentry.Api.Security;

/// <summary>"Authentication:Entra": the tenant and API app whose tokens are accepted.</summary>
public sealed class EntraOptions
{
    public const string Section = "Authentication:Entra";
    public const string RequiredScope = "access_as_user";

    public string? TenantId { get; set; }
    public string? ClientId { get; set; }

    /// <summary>Defaults to the External ID (ciamlogin.com) address of the tenant.</summary>
    public string? Authority { get; set; }

    /// <summary>
    /// True when the only way to get a local account in this tenant is a sign-up that proves the email
    /// address (External ID's email sign-up does). Tokens from other identity providers must say so.
    /// </summary>
    public bool TrustLocalAccountEmail { get; set; }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(TenantId) && !string.IsNullOrWhiteSpace(ClientId);

    public string EffectiveAuthority => !string.IsNullOrWhiteSpace(Authority)
        ? Authority
        : $"https://{TenantId}.ciamlogin.com/{TenantId}/v2.0";
}

public static class AuthenticationSetup
{
    public const string TestEnabledSetting = "Authentication:Test:Enabled";
    public const string TestEnvironment = "Testing";

    public static void AddRiverSentryAuthentication(this WebApplicationBuilder builder)
    {
        var testIdentity = builder.Configuration.GetValue<bool>(TestEnabledSetting);
        EnsureTestIdentityAllowed(testIdentity, builder.Environment.EnvironmentName);

        builder.Services.Configure<EntraOptions>(builder.Configuration.GetSection(EntraOptions.Section));
        var entra = builder.Configuration.GetSection(EntraOptions.Section).Get<EntraOptions>() ?? new EntraOptions();

        if (testIdentity)
        {
            builder.Services.AddAuthentication(TestIdentityHandler.Scheme)
                .AddScheme<AuthenticationSchemeOptions, TestIdentityHandler>(TestIdentityHandler.Scheme, null);
        }
        else if (entra.IsConfigured)
        {
            builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
                .AddJwtBearer(options => ConfigureJwt(options, entra));
        }
        else
        {
            // Sign-in is not set up: nobody is signed in, and protected routes refuse.
            builder.Services.AddAuthentication(UnconfiguredHandler.Scheme)
                .AddScheme<AuthenticationSchemeOptions, UnconfiguredHandler>(UnconfiguredHandler.Scheme, null);
        }

        builder.Services.AddAuthorization();
    }

    /// <summary>A made-up identity anywhere but in tests would let anyone be anyone.</summary>
    public static void EnsureTestIdentityAllowed(bool enabled, string environment)
    {
        if (enabled && !string.Equals(environment, TestEnvironment, StringComparison.Ordinal))
            throw new InvalidOperationException(
                $"{TestEnabledSetting} is only allowed in the {TestEnvironment} environment, not in {environment}.");
    }

    private static void ConfigureJwt(JwtBearerOptions options, EntraOptions entra)
    {
        options.Authority = entra.EffectiveAuthority;
        options.MapInboundClaims = false;
        options.TokenValidationParameters.ValidAudience = entra.ClientId; // v2 tokens: the client id
        options.TokenValidationParameters.ValidateIssuer = true;
        options.TokenValidationParameters.ValidateLifetime = true;
        options.TokenValidationParameters.RequireSignedTokens = true;
        options.TokenValidationParameters.NameClaimType = "name";
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = context =>
            {
                var user = context.Principal!;
                var scopes = user.FindFirst("scp")?.Value.Split(' ') ?? [];
                if (user.FindFirst("tid")?.Value != entra.TenantId)
                    context.Fail("Wrong tenant.");
                else if (!scopes.Contains(EntraOptions.RequiredScope))
                    context.Fail("The token does not carry the required scope.");
                else if (user.FindFirst("oid") is null)
                    context.Fail("The token does not identify a user.");
                return Task.CompletedTask;
            }
        };
    }

    /// <summary>The email address in the token, only if something vouches for it.</summary>
    public static string? VerifiedEmail(ClaimsPrincipal user, EntraOptions entra)
    {
        var email = user.FindFirst("email")?.Value.Trim();
        if (string.IsNullOrEmpty(email) || email.Length > 256) return null;

        bool Says(string claim) => user.FindFirst(claim)?.Value is { } v
            && (v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase));

        if (Says("email_verified") || Says("xms_edov")) return email;

        // No "idp", or the tenant itself: an account in our own tenant rather than a social provider.
        var idp = user.FindFirst("idp")?.Value;
        var local = idp is null
            || (!string.IsNullOrEmpty(entra.TenantId) && idp.Contains(entra.TenantId, StringComparison.OrdinalIgnoreCase));

        return entra.TrustLocalAccountEmail && local ? email : null;
    }
}

internal sealed class UnconfiguredHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public new const string Scheme = "SignInNotConfigured";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync() =>
        Task.FromResult(AuthenticateResult.NoResult());
}

/// <summary>Tests only: the caller says who they are in headers.</summary>
internal sealed class TestIdentityHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public new const string Scheme = "Test";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var user = Request.Headers["X-Test-User"].ToString();
        if (user.Length == 0) return Task.FromResult(AuthenticateResult.NoResult());

        var claims = new List<Claim> { new("oid", user) };
        var email = Request.Headers["X-Test-Email"].ToString();
        if (email.Length > 0)
        {
            claims.Add(new Claim("email", email));
            if (Request.Headers["X-Test-Email-Verified"] != "false") claims.Add(new Claim("email_verified", "true"));
        }

        var name = Request.Headers["X-Test-Name"].ToString();
        if (name.Length > 0) claims.Add(new Claim("name", name));

        // As Entra lists the steps of a sign-in: one claim each.
        foreach (var method in Request.Headers["X-Test-Amr"].ToString().Split(',', StringSplitOptions.RemoveEmptyEntries))
            claims.Add(new Claim("amr", method.Trim()));

        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme)));
    }
}
