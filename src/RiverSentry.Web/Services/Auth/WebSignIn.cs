using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace RiverSentry.Web.Services.Auth;

/// <summary>"Authentication:Entra": the website's app registration and the API it calls for the signed-in user.</summary>
public sealed class WebEntraOptions
{
    public const string Section = "Authentication:Entra";

    public string? TenantId { get; set; }
    public string? ClientId { get; set; }
    public string? ClientSecret { get; set; }
    public string? ApiClientId { get; set; }
    public string? Authority { get; set; }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(TenantId) && !string.IsNullOrWhiteSpace(ClientId)
        && !string.IsNullOrWhiteSpace(ClientSecret) && !string.IsNullOrWhiteSpace(ApiClientId);

    public string EffectiveAuthority => !string.IsNullOrWhiteSpace(Authority)
        ? Authority
        : $"https://{TenantId}.ciamlogin.com/{TenantId}/v2.0";

    public string ApiScope => $"api://{ApiClientId}/access_as_user";
}

/// <param name="Configured">Entra sign-in is set up here.</param>
/// <param name="Test">The made-up identity of the Testing environment is in use instead.</param>
public sealed record SignInMode(bool Configured, bool Test)
{
    public bool Available => Configured || Test;
}

public static class WebSignIn
{
    public const string EntraScheme = "Entra";
    public const string SessionClaim = "rs_sid";
    private const string TestSetting = "Authentication:Test:Enabled";

    public static void AddRiverSentrySignIn(this WebApplicationBuilder builder)
    {
        var test = builder.Configuration.GetValue<bool>(TestSetting);
        // A made-up identity anywhere but in tests would let anyone be anyone.
        if (test && !builder.Environment.IsEnvironment("Testing"))
            throw new InvalidOperationException($"{TestSetting} is only allowed in the Testing environment.");

        var entra = builder.Configuration.GetSection(WebEntraOptions.Section).Get<WebEntraOptions>() ?? new WebEntraOptions();
        var mode = new SignInMode(entra.IsConfigured && !test, test);
        builder.Services.AddSingleton(mode);
        builder.Services.AddSingleton(entra);
        builder.Services.AddSingleton<TokenStore>();
        builder.Services.AddHttpClient(TokenStore.HttpClientName);

        var authentication = builder.Services
            .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(options =>
            {
                options.Cookie.Name = "RiverSentry.SignIn";
                options.Cookie.HttpOnly = true;
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.Cookie.SecurePolicy = test ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
                options.ExpireTimeSpan = TimeSpan.FromDays(7);
                options.SlidingExpiration = true;
                options.LoginPath = "/account";
                options.Events.OnValidatePrincipal = ValidateAsync;
            });

        if (mode.Configured)
        {
            authentication.AddOpenIdConnect(EntraScheme, options =>
            {
                options.Authority = entra.EffectiveAuthority;
                options.ClientId = entra.ClientId;
                options.ClientSecret = entra.ClientSecret;
                options.ResponseType = OpenIdConnectResponseType.Code;
                options.UsePkce = true;
                options.SaveTokens = true;
                options.MapInboundClaims = false;
                options.TokenValidationParameters.NameClaimType = "name";
                options.Scope.Clear();
                foreach (var scope in new[] { "openid", "profile", "email", "offline_access", entra.ApiScope })
                    options.Scope.Add(scope);

                options.Events.OnRedirectToIdentityProvider = context =>
                {
                    if (context.Properties.Items.TryGetValue("prompt", out var prompt))
                        context.ProtocolMessage.Prompt = prompt;
                    return Task.CompletedTask;
                };
                options.Events.OnTokenValidated = context =>
                {
                    // Only what the site shows or needs goes in the cookie.
                    var claims = context.Principal!.Claims.Where(c => c.Type is "sub" or "oid" or "name").ToList();
                    claims.Add(new Claim(SessionClaim, Guid.NewGuid().ToString("N")));
                    context.Principal = new ClaimsPrincipal(
                        new ClaimsIdentity(claims, context.Scheme.Name, "name", ClaimTypes.Role));
                    return Task.CompletedTask;
                };
                // Cancelled, or refused by the sign-in service: say so instead of an error page.
                options.Events.OnRemoteFailure = context =>
                {
                    var logger = context.HttpContext.RequestServices.GetRequiredService<ILogger<TokenStore>>();
                    // Cancelling is the person's choice; anything else is sign-in failing.
                    if (context.Failure?.Message.Contains("access_denied", StringComparison.Ordinal) == true)
                        logger.LogWarning("Sign-in was not finished.");
                    else
                        logger.LogError("Sign-in failed: {Type}", context.Failure?.GetType().Name);
                    context.Response.Redirect("/account?notice=failed");
                    context.HandleResponse();
                    return Task.CompletedTask;
                };
            });
        }

        builder.Services.AddAuthorization();
        builder.Services.AddCascadingAuthenticationState();
    }

    /// <summary>Keeps the server's copy of the tokens and the one in the cookie in step.</summary>
    private static async Task ValidateAsync(CookieValidatePrincipalContext context)
    {
        var services = context.HttpContext.RequestServices;
        var session = context.Principal?.FindFirst(SessionClaim)?.Value;
        if (session is null) return;

        var store = services.GetRequiredService<TokenStore>();
        if (store.IsSignedOut(session))
        {
            context.RejectPrincipal();
            return;
        }

        if (!services.GetRequiredService<SignInMode>().Configured) return;

        var access = context.Properties.GetTokenValue("access_token");
        if (access is null) return;

        var expires = DateTimeOffset.TryParse(context.Properties.GetTokenValue("expires_at"),
            System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var at)
            ? at : DateTimeOffset.MinValue;
        store.Seed(session, new TokenSet(access, context.Properties.GetTokenValue("refresh_token"), expires));

        var current = await store.GetAsync(session, context.HttpContext.RequestAborted);
        if (current is null || current.AccessToken == access) return;

        context.Properties.UpdateTokenValue("access_token", current.AccessToken);
        if (current.RefreshToken is not null) context.Properties.UpdateTokenValue("refresh_token", current.RefreshToken);
        context.Properties.UpdateTokenValue("expires_at",
            current.ExpiresAt.ToString("o", System.Globalization.CultureInfo.InvariantCulture));
        context.ShouldRenew = true;
    }

    public static void MapRiverSentrySignIn(this WebApplication app)
    {
        var mode = app.Services.GetRequiredService<SignInMode>();

        IResult Challenge(string? returnUrl, string? prompt)
        {
            if (!mode.Configured) return Results.Redirect("/account?notice=unavailable");

            var properties = new AuthenticationProperties { RedirectUri = Local(returnUrl) };
            if (prompt is not null) properties.Items["prompt"] = prompt;
            return Results.Challenge(properties, [EntraScheme]);
        }

        app.MapGet("/auth/sign-in", (string? returnUrl) => Challenge(returnUrl, null));
        app.MapGet("/auth/sign-up", (string? returnUrl) => Challenge(returnUrl, "create"));
        // Resetting is a link on Microsoft's sign-in page; "login" makes sure that page is shown.
        app.MapGet("/auth/reset", () => Challenge("/account", "login"));

        app.MapPost("/auth/sign-out", async (HttpContext context, IAntiforgery antiforgery, TokenStore store) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest();

            if (context.User.FindFirst(SessionClaim)?.Value is { } session) store.SignOut(session);

            // A session the platform app made was never signed in at Microsoft in this web view; the app
            // forgets its own tokens when it sees the page it is sent back to.
            var fromApp = context.User.HasClaim(c => c.Type == AppHandOff.AppSessionClaim);
            var schemes = new List<string> { CookieAuthenticationDefaults.AuthenticationScheme };
            if (mode.Configured && !fromApp && context.User.Identity?.IsAuthenticated == true) schemes.Add(EntraScheme);
            var back = fromApp ? "/account?notice=signed-out&shell=mobile&appv=2" : "/account?notice=signed-out";
            return Results.SignOut(new AuthenticationProperties { RedirectUri = back }, schemes);
        }).DisableAntiforgery();

        if (!mode.Test) return;

        app.MapGet("/test/sign-in", async (HttpContext context, string user, string? email, string? name, string? returnUrl) =>
        {
            var claims = new List<Claim> { new("oid", user), new(SessionClaim, Guid.NewGuid().ToString("N")) };
            if (email is not null) claims.Add(new Claim("email", email));
            if (name is not null) claims.Add(new Claim("name", name));
            await context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,
                new ClaimsPrincipal(new ClaimsIdentity(claims, "Test", "name", ClaimTypes.Role)));
            return Results.Redirect(Local(returnUrl));
        });
    }

    /// <summary>Only a path on this site, so a sign-in link cannot send someone elsewhere.</summary>
    public static string Local(string? url) =>
        url is { Length: > 0 } && url[0] == '/' && !url.StartsWith("//") && !url.StartsWith("/\\")
        && !url.Any(char.IsControl)
            ? url : "/";
}
