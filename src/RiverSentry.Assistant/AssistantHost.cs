using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RiverSentry.Contracts.DTOs.Assistant;

namespace RiverSentry.Assistant;

public static class AssistantHost
{
    // An explicit Main keeps a second global "Program" out of the projects that reference this one.
    public static void Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Services.AddSingleton(services =>
            services.GetRequiredService<IConfiguration>().GetSection(AssistantOptions.Section).Get<AssistantOptions>()
            ?? new AssistantOptions());
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddHttpClient(Platform.ClientName, (services, client) =>
            {
                var url = services.GetRequiredService<AssistantOptions>().PlatformUrl;
                if (Uri.TryCreate(url.TrimEnd('/') + "/", UriKind.Absolute, out var address)) client.BaseAddress = address;
                client.Timeout = TimeSpan.FromSeconds(30);
            })
            // A redirect must not carry the user's token somewhere else.
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        builder.Services.AddDbContext<AssistantStore>((services, store) =>
            store.UseSqlite($"Data Source={DatabasePath(services)}"));
        builder.Services.AddSingleton<IModelClients, ConfiguredModel>();
        builder.Services.AddScoped<Platform>();
        builder.Services.AddScoped<Operations>();
        builder.Services.AddScoped<ActionService>();
        builder.Services.AddScoped<ChatService>();
        builder.Services.AddHealthChecks();

        var app = builder.Build();
        using (var scope = app.Services.CreateScope())
            scope.ServiceProvider.GetRequiredService<AssistantStore>().Database.EnsureCreated();

        if (!app.Environment.IsDevelopment() && !app.Environment.IsEnvironment("Testing"))
        {
            app.UseHsts();
            app.UseHttpsRedirection();
        }
        app.MapHealthChecks("/health");
        Map(app.MapGroup("/v1"));
        app.Run();
    }

    private static string DatabasePath(IServiceProvider services)
    {
        var path = services.GetRequiredService<AssistantOptions>().DatabasePath;
        if (path.Length == 0)
        {
            // On App Service, HOME is the storage that survives a restart.
            var home = Environment.GetEnvironmentVariable("HOME");
            var folder = Environment.GetEnvironmentVariable("WEBSITE_SITE_NAME") is not null && home is not null
                ? Path.Combine(home, "data")
                : Path.Combine(AppContext.BaseDirectory, "data");
            path = Path.Combine(folder, "assistant.db");
        }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        return path;
    }

    private static void Map(RouteGroupBuilder v1)
    {
        v1.MapGet("status", (AssistantOptions options, IHostEnvironment environment) =>
            new AssistantStatusDto(options.Available(environment), options.UsesStandIn, options.RetentionDays));

        v1.MapPost("messages", async (AssistantMessageRequest request, HttpContext context, AssistantOptions options,
            IHostEnvironment environment, Platform platform, ChatService chat, CancellationToken ct) =>
        {
            var (user, refused) = await UserAsync(context, options, environment, platform, ct);
            if (user is null) return refused!;
            if (string.IsNullOrWhiteSpace(request.Message) || request.Message.Length > ChatService.MaxMessage)
                return Problem(400, $"Ask a question of at most {ChatService.MaxMessage} characters.");
            if (await chat.LimitAsync(user.Value, ct) is { } limit) return Problem(429, limit);

            context.Response.ContentType = "text/event-stream";
            context.Response.Headers.CacheControl = "no-store";
            await foreach (var item in chat.AskAsync(user.Value, request, ct))
            {
                await context.Response.WriteAsync($"data: {JsonSerializer.Serialize(item, JsonSerializerOptions.Web)}\n\n", ct);
                await context.Response.Body.FlushAsync(ct);
            }
            return Results.Empty;
        });

        v1.MapGet("actions/{id:guid}", (Guid id, HttpContext context, AssistantOptions options, IHostEnvironment environment,
                Platform platform, ActionService actions, CancellationToken ct) =>
            ForActionAsync(context, options, environment, platform, user => actions.GetAsync(user, id, ct), ct));
        v1.MapPost("actions/{id:guid}/confirm", (Guid id, AssistantConfirmRequest request, HttpContext context,
                AssistantOptions options, IHostEnvironment environment, Platform platform, ActionService actions, CancellationToken ct) =>
            ForActionAsync(context, options, environment, platform, user => actions.ConfirmAsync(user, id, request.Typed, ct), ct));
        v1.MapPost("actions/{id:guid}/cancel", (Guid id, HttpContext context, AssistantOptions options, IHostEnvironment environment,
                Platform platform, ActionService actions, CancellationToken ct) =>
            ForActionAsync(context, options, environment, platform, user => actions.CancelAsync(user, id, ct), ct));

        // A person's own record, removed at once (account deletion does this).
        v1.MapDelete("history", async (HttpContext context, Platform platform, AssistantStore store, CancellationToken ct) =>
        {
            if (!Platform.HasCredential(context.Request)) return Problem(401, "Sign in to use the assistant.");
            var (user, status) = await platform.WhoAsync(ct);
            if (user is null) return Problem((int)status, "Sign in to use the assistant.");
            await store.ForgetAsync(user.Value, ct);
            return Results.NoContent();
        });
    }

    private static async Task<IResult> ForActionAsync(
        HttpContext context, AssistantOptions options, IHostEnvironment environment, Platform platform,
        Func<Guid, Task<AssistantActionDto?>> act, CancellationToken ct)
    {
        var (user, refused) = await UserAsync(context, options, environment, platform, ct);
        if (user is null) return refused!;
        return await act(user.Value) is { } card ? Results.Ok(card) : Problem(404, "There is no such action.");
    }

    /// <summary>Signed in, as far as the platform says, and the assistant switched on.</summary>
    private static async Task<(Guid? User, IResult? Refused)> UserAsync(
        HttpContext context, AssistantOptions options, IHostEnvironment environment, Platform platform, CancellationToken ct)
    {
        if (!Platform.HasCredential(context.Request)) return (null, Problem(401, "Sign in to use the assistant."));
        if (!options.Available(environment)) return (null, Problem(503, "The assistant is not available."));
        try
        {
            var (user, status) = await platform.WhoAsync(ct);
            if (user is not null) return (user, null);
            return (null, status is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden
                ? Problem((int)status, "Sign in to use the assistant.")
                : Problem(503, "The assistant is not available."));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return (null, Problem(503, "The assistant is not available."));
        }
    }

    private static IResult Problem(int status, string error) => Results.Json(new { error }, statusCode: status);
}
