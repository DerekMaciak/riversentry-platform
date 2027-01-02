using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.ResponseCompression;
using RiverSentry.Diagnostics;
using RiverSentry.UI.Admin;
using RiverSentry.UI.Shared.Services;
using RiverSentry.Web.Components;
using RiverSentry.Web.Services;
using RiverSentry.Web.Services.Auth;

var builder = WebApplication.CreateBuilder(args);

// A built (not published) site serves the shared library's files only when asked to; tests run as Testing.
if (builder.Environment.IsEnvironment("Testing")) builder.WebHost.UseStaticWebAssets();

// Self-reporting: errors go to the API's Issues list and telemetry to Application Insights (docs/self-reporting.md)
builder.AddRiverSentryDiagnostics("web");
builder.Services.AddSingleton<IErrorSink, ApiErrorSink>();
builder.Services.AddScoped<CircuitReference>();
builder.Services.AddScoped<CircuitHandler>(s => s.GetRequiredService<CircuitReference>());
builder.Services.AddScoped<LastFailure>();

// Entra sign-in (or the Testing-only identity), tokens and the sign-in routes.
builder.AddRiverSentrySignIn();
// Signs the platform app's web views in after it has signed in through the phone's browser.
builder.AddRiverSentryAppHandOff();

// Razor Components with tuned SignalR circuit settings for mobile stability
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents(options =>
    {
        // Keep disconnected circuits alive longer so mobile can reconnect after sleep/background
        options.DisconnectedCircuitRetentionPeriod = TimeSpan.FromMinutes(10);
        options.DisconnectedCircuitMaxRetained = 50;
    });

// Tune the underlying SignalR transport — longer keepalive reduces unnecessary reconnects
builder.Services.AddSignalR(options =>
{
    options.KeepAliveInterval = TimeSpan.FromSeconds(30);      // Default 15s — too aggressive for mobile
    options.ClientTimeoutInterval = TimeSpan.FromMinutes(2);   // Default 30s — way too short for mobile
    options.HandshakeTimeout = TimeSpan.FromSeconds(30);       // Default 15s
    options.MaximumParallelInvocationsPerClient = 2;
});

// API clients — the website reaches data only through the River Sentry API
var apiBaseUrl = new Uri(builder.Configuration["Api:BaseUrl"] ?? "http://localhost:5217");
// Parts of a page asking the same thing at the same moment share one request (ReadCache).
var reads = new ReadCache();
builder.Services.AddSingleton(reads);
builder.Services.AddHttpClient<IRiverSentryApiClient, RiverSentryApiClient>(client => client.BaseAddress = apiBaseUrl)
    .AddHttpMessageHandler(reads.Handler);
builder.Services.AddHttpClient(ApiErrorSink.ClientName, client =>
{
    client.BaseAddress = apiBaseUrl;
    client.Timeout = TimeSpan.FromSeconds(10);
});
builder.Services.AddHttpClient(PlatformApi.ClientName, client =>
{
    client.BaseAddress = apiBaseUrl;
    client.Timeout = TimeSpan.FromSeconds(30);
}).AddHttpMessageHandler(reads.Handler);

builder.Services.AddMemoryCache();
builder.Services.AddSingleton<LiveUpdates>();
builder.Services.AddHostedService(s => s.GetRequiredService<LiveUpdates>());
builder.Services.AddSingleton<PublicData>();
builder.Services.AddScoped<PlatformApi>();
// Pages whose browser has gone stop reading until it is back.
builder.Services.AddScoped<LiveCircuit>();
builder.Services.AddScoped<CircuitHandler>(s => s.GetRequiredService<LiveCircuit>());
builder.Services.AddScoped<Session>();
builder.Services.AddSingleton<RiverSentry.Help.HelpService>();
builder.Services.AddScoped<HelpPanelState>();
// The assistant is a separate service. Without Assistant:Url the site says it is not available.
builder.Services.AddHttpClient(AssistantClient.ClientName, client =>
{
    // Only a web address counts. On Linux "/" alone, which is what a blank setting becomes, is an absolute file
    // address, and calling it throws where an unreachable service would not.
    if (Uri.TryCreate(builder.Configuration["Assistant:Url"]?.TrimEnd('/') + "/", UriKind.Absolute, out var url)
        && (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps))
        client.BaseAddress = url;
    client.Timeout = TimeSpan.FromSeconds(100);
});
builder.Services.AddScoped<AssistantClient>();
builder.Services.AddScoped<TowerData>();
builder.Services.AddScoped<TowerBoard>();
builder.Services.AddScoped<ShellState>();
builder.Services.AddScoped<ClientClock>();
builder.Services.AddScoped<PageInfo>();
builder.Services.AddScoped<Toasts>();

// Data maintenance controls (MudBlazor), used by the /admin pages only
builder.Services.AddRsAdminUi();

// Audio service (web uses JS interop)
builder.Services.AddScoped<IAlarmAudioService, WebAlarmAudioService>();

// Health checks — used by Azure Always On and external monitors to keep the app warm
builder.Services.AddHealthChecks();

// Response compression — faster page loads on mobile networks
builder.Services.AddResponseCompression(options =>
{
    options.EnableForHttps = true;
    options.MimeTypes = ResponseCompressionDefaults.MimeTypes.Concat(["application/octet-stream"]);
});

var app = builder.Build();

// App Service ends TLS in front of the site; without this the sign-in return address would be http.
if (app.Configuration["WEBSITE_SITE_NAME"] is not null)
{
    var forwarded = new ForwardedHeadersOptions
    {
        ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
        ForwardLimit = 1
    };
    forwarded.KnownIPNetworks.Clear();
    forwarded.KnownProxies.Clear();
    app.UseForwardedHeaders(forwarded);
}

// Set as the answer starts, so that error pages rewritten further down carry them too.
app.Use((context, next) =>
{
    context.Response.OnStarting(() =>
    {
        var headers = context.Response.Headers;
        headers.XContentTypeOptions = "nosniff";
        headers.XFrameOptions = "SAMEORIGIN";
        headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
        return Task.CompletedTask;
    });
    return next(context);
});

// Every answer carries a reference; an unhandled exception is recorded and answered with a plain page.
app.UseRiverSentryRequestReporting(app.Environment.IsDevelopment() ? null : ErrorPage.WriteAsync);
if (!app.Environment.IsDevelopment()) app.UseHsts();

app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseHttpsRedirection();
app.UseResponseCompression();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.UseAntiforgery();

app.MapStaticAssets();
app.MapGet("/" + AdminUi.ScopedMudPath, (HttpContext context) =>
{
    context.Response.Headers.CacheControl = "public, max-age=3600";
    return Results.Text(ScopedStyles.MudCss, "text/css");
});
app.MapHealthChecks("/health");
app.MapRiverSentrySignIn();
app.MapRiverSentryAppHandOff();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
