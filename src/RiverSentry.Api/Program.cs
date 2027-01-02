using Microsoft.AspNetCore.Authorization;
using System.IO.Compression;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.EntityFrameworkCore;
using RiverSentry.Api.Demo;
using RiverSentry.Api.Hubs;
using RiverSentry.Api.Issues;
using RiverSentry.Api.Licensing;
using RiverSentry.Api.Monitoring;
using RiverSentry.Api.Notifications;
using RiverSentry.Api.Security;
using RiverSentry.Api.Services;
using RiverSentry.Application.Interfaces;
using RiverSentry.Diagnostics;
using RiverSentry.Infrastructure;
using RiverSentry.Infrastructure.Data;

var builder = WebApplication.CreateBuilder(args);

// Infrastructure (EF Core, repositories, application services)
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? "Server=(localdb)\\mssqllocaldb;Database=RiverSentry;Trusted_Connection=True;";
builder.Services.AddInfrastructure(connectionString);

// Self-reporting: errors become issues, and telemetry goes to Application Insights (docs/self-reporting.md)
builder.AddRiverSentryDiagnostics("api");
builder.Services.AddScoped<IssueStore>();
builder.Services.AddSingleton<IErrorSink, DatabaseErrorSink>();

// Who made a change, for the audit log
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentActor, HttpCurrentActor>();
builder.Services.AddSingleton<RiverSentry.Help.HelpService>();

// Sign-in (Entra External ID), permissions and limits
builder.AddRiverSentryAuthentication();
builder.Services.AddSingleton<IAuthorizationMiddlewareResultHandler, AuditingAuthorizationResultHandler>();
builder.Services.AddRiverSentryRateLimits();

// SignalR
builder.Services.AddSignalR();
builder.Services.AddScoped<IAlertBroadcaster, SignalRAlertBroadcaster>();
builder.Services.AddSingleton(services => RiverSentry.Api.Security.MfaPolicy.From(
    services.GetRequiredService<IConfiguration>(), services.GetRequiredService<IHostEnvironment>()));
builder.Services.AddSingleton(services => new RiverSentry.Domain.PublicListing(
    services.GetRequiredService<IConfiguration>().GetValue<DateTime?>(RiverSentry.Domain.PublicListing.CutoffSetting)
        ?.ToUniversalTime()));
builder.Services.AddScoped<LiveViews>();

// Central monitor, event history, following and notifications
builder.Services.AddScoped<MonitorViews>();
builder.Services.AddScoped<EventViews>();
builder.Services.AddScoped<NotificationEvaluator>();
builder.Services.AddScoped<NotificationFeed>();
builder.Services.AddSingleton<NotificationSignal>();
builder.Services.AddSingleton<FollowEntitlements>();
builder.Services.AddHostedService<NotificationWorker>();
builder.Services.AddMemoryCache();

// Remote tower commands (docs/remote-commands.md)
builder.Services.AddSingleton<RiverSentry.Api.Remote.RemoteSigner>();
builder.Services.AddSingleton<RiverSentry.Api.Remote.RemoteOwner>();
builder.Services.AddSingleton(services => RiverSentry.Api.Remote.RemoteMfaPolicy.From(
    services.GetRequiredService<IConfiguration>(), services.GetRequiredService<IHostEnvironment>()));
builder.Services.AddScoped<RiverSentry.Api.Remote.RemoteJournal>();
builder.Services.AddScoped<RiverSentry.Api.Remote.RemoteCommandService>();
builder.Services.AddScoped<RiverSentry.Api.Remote.RemoteDelivery>();
// Which towers of other families a family follows (docs/follow-lists.md)
builder.Services.AddScoped<RiverSentry.Api.FollowLists.FollowListService>();
builder.Services.AddScoped<RiverSentry.Api.FollowLists.FollowDelivery>();

// Demo data for showing the platform: only on the development system, and only when switched on
builder.Services.AddSingleton<RiverSentry.Api.Demo.DemoGate>();
builder.Services.AddSingleton<RiverSentry.Api.Demo.DemoFlood>();
builder.Services.AddSingleton<RiverSentry.Api.Demo.DemoJobs>();
builder.Services.AddScoped<RiverSentry.Api.Demo.DemoService>();

// Phone certificates (docs/phone-certificates.md)
builder.Services.AddSingleton<RiverSentry.Api.Credentials.PhoneIssuer>();
builder.Services.AddScoped<RiverSentry.Api.Credentials.PhoneCredentialService>();

// Licensed API and its webhooks
builder.AddRiverSentryLicensing();

// API
builder.Services.AddControllers();

// Tower lists are large and compress to a tenth. Only clients that ask for it get it compressed; the
// fastest level, because the processor is the scarce thing.
builder.Services.AddResponseCompression(options => options.EnableForHttps = true);
builder.Services.Configure<BrotliCompressionProviderOptions>(o => o.Level = CompressionLevel.Fastest);
builder.Services.Configure<GzipCompressionProviderOptions>(o => o.Level = CompressionLevel.Fastest);
builder.Services.AddOpenApi();

// Health checks — used by Azure Always On and external monitors to keep the app warm
builder.Services.AddHealthChecks();

// CORS — allow web and mobile clients
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowClients", policy =>
    {
        policy.WithOrigins(
                builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? ["http://localhost:5002", "http://localhost:5210"])
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials();
    });
});

var app = builder.Build();

// Ensure database is created and seeded. A fresh scope per attempt, so a failed
// attempt leaves no half-tracked changes behind.
await StartupRetry.RunAsync(async () =>
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<RiverSentryDbContext>();
    await db.Database.MigrateAsync();
    await DatabaseSeeder.SeedAsync(db, app.Logger, developmentSystem:
        DemoGate.IsDevelopmentSystem(app.Configuration["WEBSITE_SITE_NAME"], app.Environment));
    await SimulatedTowers.ApplyAsync(db, app.Configuration[SimulatedTowers.Setting], app.Logger);
}, StartupRetry.DefaultDelays, app.Logger);

// The first query on a cold database can take longer than a request may: make it here.
await StartupWarmUp.RunAsync(app.Services, app.Logger);

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

// Outermost: every answer carries a reference, and an unhandled exception is recorded and answered plainly.
app.UseRiverSentryRequestReporting((context, reference) => context.Response.WriteAsJsonAsync(
    new { error = "Something went wrong. Nothing was confirmed." }));

// App Service puts the caller's address in X-Forwarded-For; rate limits need it. Elsewhere the header
// is whatever the caller says it is, so it is ignored.
if (app.Configuration["WEBSITE_SITE_NAME"] is not null)
{
    var forwarded = new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.XForwardedFor, ForwardLimit = 1 };
    forwarded.KnownIPNetworks.Clear();
    forwarded.KnownProxies.Clear();
    app.UseForwardedHeaders(forwarded);
}

// Answers are data, never pages: nothing may frame them or guess another type.
app.Use((context, next) =>
{
    var headers = context.Response.Headers;
    headers.XContentTypeOptions = "nosniff";
    headers.XFrameOptions = "DENY";
    headers["Referrer-Policy"] = "no-referrer";
    return next(context);
});
if (!app.Environment.IsDevelopment()) app.UseHsts();

app.UseHttpsRedirection();
app.UseResponseCompression();
app.UseRouting();
app.UseCors("AllowClients");
app.UseAuthentication();
app.UseMiddleware<SignedInUserMiddleware>();
app.UseMiddleware<ApiKeyMiddleware>();
app.UseRateLimiter();
app.UseAuthorization();
// Demo towers stay current while signed-in people are looking; a no-op where demo data is not allowed.
app.Use(async (context, next) =>
{
    await next(context);
    if (HttpMethods.IsGet(context.Request.Method) && context.User.Identity?.IsAuthenticated == true)
        await context.RequestServices.GetRequiredService<RiverSentry.Api.Demo.DemoFlood>().KeepCurrentAsync();
});

app.MapControllers();
app.MapHub<AlertHub>("/hubs/alerts");
app.MapHealthChecks("/health");

app.Run();
