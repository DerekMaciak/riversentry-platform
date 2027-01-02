using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using RiverSentry.Api.IntegrationTests;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;
using RiverSentry.Infrastructure.Data;
using RiverSentry.Testing;

namespace RiverSentry.E2E.Tests;

/// <summary>
/// The real API and website on local ports, a throwaway database and one browser.
/// Uses the installed Edge; set RIVERSENTRY_E2E_BROWSER_CHANNEL to another channel
/// ("chrome"), or to "chromium" for the browser that Playwright installs.
/// </summary>
public class SiteFixture : IAsyncLifetime
{
    public const string ChannelVariable = "RIVERSENTRY_E2E_BROWSER_CHANNEL";

    /// <summary>A tower installed today, so the home page lists it, with a status report.</summary>
    public Guid DeviceId { get; } = Guid.NewGuid();
    public const string DeviceName = "E2E test tower";
    public const string DeviceLocation = "E2E test bridge";

    /// <summary>Stored as armed and online, but never heard from.</summary>
    public Guid SilentDeviceId { get; } = Guid.NewGuid();
    public const string SilentDeviceName = "E2E silent tower";

    private readonly TestDatabase _database = new();

    /// <summary>Keys for remote commands; the administrator is the named owner.</summary>
    internal RemoteKeys Remote { get; } = new();
    private AppProcess? _api;
    private AppProcess? _web;
    private IPlaywright? _playwright;
    private IBrowser? _browser;

    public string WebUrl => _web!.BaseUrl;
    public string ApiUrl => _api!.BaseUrl;
    public string FamilyName { get; } = SeedData.GetFamilies()[0].Name;

    /// <summary>More settings for the API, for a site of its own.</summary>
    protected virtual IEnumerable<KeyValuePair<string, string>> ApiSettings => [];

    /// <summary>More rows, for a site of its own.</summary>
    protected virtual Task AddMoreAsync() => Task.CompletedTask;

    public async Task InitializeAsync()
    {
        try
        {
            _api = await AppProcess.StartAsync("RiverSentry.Api", new Dictionary<string, string>(ApiSettings)
            {
                ["ASPNETCORE_ENVIRONMENT"] = "Testing",
                ["ConnectionStrings__DefaultConnection"] = _database.ConnectionString,
                ["Authentication__Test__Enabled"] = "true",
                ["RateLimits__SignedInPerMinute"] = "100000",
                ["RateLimits__AnonymousPerMinute"] = "100000",
                ["RemoteCommands__CommandKey"] = Remote.CommandKey,
                ["RemoteCommands__CommandCertificate"] = Convert.ToHexString(Remote.CommandCertificate),
                ["RemoteCommands__Owner"] = People[Role.Admin].Email,
                // A throwaway issuer key for phone certificates, new every run.
                ["PhoneCredentials__IssuerKey"] = PhoneIssuerKey()
            });
            await AddTestTowerAsync();
            await AddPeopleAsync();
            await AddMoreAsync();

            _web = await StartWebAsync(_api.BaseUrl);

            // A busy build machine draws a page slowly; five seconds then fails a page that is only late.
            Microsoft.Playwright.Assertions.SetDefaultExpectTimeout(30_000);

            _playwright = await Playwright.CreateAsync();
            var channel = Environment.GetEnvironmentVariable(ChannelVariable);
            if (string.IsNullOrWhiteSpace(channel)) channel = "msedge";
            _browser = await _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
            {
                Channel = channel == "chromium" ? null : channel
            });
        }
        catch
        {
            await DisposeAsync();
            throw;
        }
    }
    private static string PhoneIssuerKey()
    {
        using var key = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
        return Convert.ToBase64String(key.ExportPkcs8PrivateKey());
    }

    private static Task<AppProcess> StartWebAsync(string apiBaseUrl, string assistantUrl = "") =>
        AppProcess.StartAsync("RiverSentry.Web", new Dictionary<string, string>
        {
            ["ASPNETCORE_ENVIRONMENT"] = "Testing",
            ["Authentication__Test__Enabled"] = "true",
            ["Api__BaseUrl"] = apiBaseUrl,
            ["Assistant__Url"] = assistantUrl
        });

    /// <summary>A second website that has an assistant service, answering with the stand-in that is not an AI.</summary>
    public async Task<(AppProcess Web, AppProcess Assistant)> StartWithAssistantAsync(string store)
    {
        var assistant = await AppProcess.StartAsync("RiverSentry.Assistant", new Dictionary<string, string>
        {
            ["ASPNETCORE_ENVIRONMENT"] = "Testing",
            ["Assistant__PlatformUrl"] = _api!.BaseUrl,
            ["Assistant__Provider"] = "StandIn",
            ["Assistant__DatabasePath"] = store,
            ["Assistant__PerMinute"] = "1000"
        });
        return (await StartWebAsync(_api.BaseUrl, assistant.BaseUrl), assistant);
    }

    /// <summary>A second website whose API cannot be reached.</summary>
    public Task<AppProcess> StartCutOffWebAsync() => StartWebAsync("http://127.0.0.1:9");


    private async Task AddTestTowerAsync()
    {
        var options = new DbContextOptionsBuilder<RiverSentryDbContext>()
            .UseSqlServer(_database.ConnectionString).Options;
        await using var db = new RiverSentryDbContext(options);
        var now = DateTime.UtcNow;

        db.Devices.Add(new Device
        {
            Id = DeviceId, Name = DeviceName, MacAddress = "E2E000000001", ProductTypeId = 2, GrandfatheredAt = now,
            FamilyId = SeedData.GetFamilies()[0].Id, Latitude = 30.05, Longitude = -99.35,
            LocationDescription = DeviceLocation, State = DeviceState.Armed, IsOnline = true,
            InstalledAt = now, CreatedAt = now, LastStatusAt = now, Notes = "private e2e note"
        });
        db.Devices.Add(new Device
        {
            Id = SilentDeviceId, Name = SilentDeviceName, MacAddress = "E2E000000002", ProductTypeId = 2, GrandfatheredAt = now,
            Latitude = 30.06, Longitude = -99.36, State = DeviceState.Armed, IsOnline = true, CreatedAt = now
        });
        db.DeviceStatuses.Add(new DeviceStatus
        {
            Id = Guid.NewGuid(), DeviceId = DeviceId, State = DeviceState.Armed,
            MainVolts = 12.6, BatteryVolts = 12.3, ReceivedAt = now
        });
        await db.SaveChangesAsync();
    }

    public sealed record Person(string Id, string Email, string Name);

    public Dictionary<Role, Person> People { get; } = Enum.GetValues<Role>().Where(r => r != Role.SignedOut)
        .ToDictionary(r => r, r => new Person($"e2e-{r}".ToLowerInvariant(),
            $"{r}@example.test".ToLowerInvariant(), $"E2E {r}"));

    public static string SignInPath(Person person, string returnUrl = "/account") =>
        $"/test/sign-in?user={person.Id}&email={person.Email}&name={Uri.EscapeDataString(person.Name)}&returnUrl={Uri.EscapeDataString(returnUrl)}";

    public Guid AreaId { get; } = Guid.NewGuid();
    public Guid FamilyId { get; } = SeedData.GetFamilies()[0].Id;

    /// <summary>A residential unit the public must never see.</summary>
    public Guid PrivateDeviceId { get; } = Guid.NewGuid();
    public const string PrivateDeviceName = "E2E private house";

    /// <summary>In a water alarm, last heard yesterday.</summary>
    public Guid AlarmDeviceId { get; } = Guid.NewGuid();
    public const string AlarmDeviceName = "E2E alarm tower";

    public async Task<T> DbAsync<T>(Func<RiverSentryDbContext, Task<T>> work)
    {
        var options = new DbContextOptionsBuilder<RiverSentryDbContext>()
            .UseSqlServer(_database.ConnectionString).Options;
        await using var db = new RiverSentryDbContext(options);
        return await work(db);
    }

    private Task AddPeopleAsync() => DbAsync(async db =>
    {
        var area = new Area { Id = AreaId, Name = "E2E county" };
        db.Add(area);
        db.Add(new AreaFamily { Id = Guid.NewGuid(), AreaId = AreaId, FamilyId = FamilyId });
        foreach (var (role, person) in People)
        {
            var user = new AppUser
            {
                Id = Guid.NewGuid(), ExternalId = person.Id, Email = person.Email, DisplayName = person.Name,
                IsPlatformAdmin = role == Role.Admin
            };
            db.Add(user);
            AccessRole? family = role switch
            {
                Role.Viewer => AccessRole.Viewer,
                Role.Administrator => AccessRole.Administrator,
                Role.Owner => AccessRole.Owner,
                _ => null
            };
            if (family is { } held)
                db.Add(new AccessGrant { Id = Guid.NewGuid(), UserId = user.Id, Role = held, FamilyId = FamilyId });
            if (role == Role.AreaViewer)
                db.Add(new AccessGrant { Id = Guid.NewGuid(), UserId = user.Id, Role = AccessRole.Viewer, AreaId = AreaId });
        }

        var now = DateTime.UtcNow;
        db.Devices.Add(new Device
        {
            Id = PrivateDeviceId, Name = PrivateDeviceName, MacAddress = "E2E000000003", ProductTypeId = 2,
            FamilyId = FamilyId, Latitude = 30.052, Longitude = -99.352, PublicVisibility = false,
            Notes = "gate code is private", OwnerName = "E2E Owner", OwnerPhone = "555-0100", CreatedAt = now
        });
        db.Devices.Add(new Device
        {
            Id = AlarmDeviceId, Name = AlarmDeviceName, MacAddress = "E2E000000004", ProductTypeId = 2, GrandfatheredAt = DateTime.UtcNow,
            FamilyId = FamilyId, Latitude = 30.055, Longitude = -99.345, State = DeviceState.AlarmWater,
            LastStatusAt = now.AddDays(-1), CreatedAt = now
        });
        return await db.SaveChangesAsync();
    });

    public async Task<SitePage> OpenPageAsync(Viewport viewport, Role role = Role.SignedOut, string? baseUrl = null,
        ColorScheme scheme = ColorScheme.Dark)
    {
        var context = await _browser!.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = baseUrl ?? WebUrl,
            ViewportSize = new ViewportSize { Width = viewport.Width, Height = viewport.Height },
            HasTouch = viewport.Touch,
            IsMobile = viewport.Touch,
            ColorScheme = scheme
        });
        context.SetDefaultTimeout(30_000);

        // No outside requests (map tiles, icon CDN): the tests must not depend on the internet.
        await context.RouteAsync(url => !new Uri(url).IsLoopback, route => route.AbortAsync());

        // Record app:// bridge navigations, and cancel them as the native WebView does.
        await context.AddInitScriptAsync("""
            window.__appUrls = [];
            navigation.addEventListener('navigate', e => {
                if (e.destination.url.startsWith('app:')) {
                    window.__appUrls.push(e.destination.url);
                    e.preventDefault();
                }
            });
            window.__audioCreated = 0;
            window.Audio = class extends window.Audio {
                constructor(...args) { super(...args); window.__audioCreated++; }
            };
            """);

        var page = await context.NewPageAsync();
        if (role != Role.SignedOut)
            await page.GotoAsync(SignInPath(People[role]));
        return new SitePage(context, page);
    }

    /// <summary>A page wearing one of Playwright's device descriptions (size, density, touch, browser name).</summary>
    public async Task<SitePage> OpenDeviceAsync(string device)
    {
        var options = new BrowserNewContextOptions(_playwright!.Devices[device]) { BaseURL = WebUrl };
        var context = await _browser!.NewContextAsync(options);
        context.SetDefaultTimeout(30_000);
        await context.RouteAsync(url => !new Uri(url).IsLoopback, route => route.AbortAsync());
        return new SitePage(context, await context.NewPageAsync());
    }

    public async Task DisposeAsync()
    {
        try
        {
            if (_browser is not null) await _browser.DisposeAsync();
            _playwright?.Dispose();
        }
        finally
        {
            _web?.Dispose();
            _api?.Dispose();
            await _database.DisposeAsync();
        }
    }
}

public enum Role
{
    SignedOut,
    NoAccess,
    Viewer,
    Administrator,
    Owner,
    AreaViewer,
    Admin
}

public sealed record Viewport(string Name, int Width, int Height, bool Touch)
{
    public static readonly Viewport Phone = new("phone", 390, 844, true);
    public static readonly Viewport Tablet = new("tablet", 820, 1180, true);
    public static readonly Viewport Desktop = new("desktop", 1440, 900, false);

    public static Viewport Named(string name) =>
        new[] { Phone, Tablet, Desktop }.Single(v => v.Name == name);
}

public sealed class SitePage : IAsyncDisposable
{
    private readonly IBrowserContext _context;
    private readonly List<string> _scriptErrors = [];

    public IPage Page { get; }

    public SitePage(IBrowserContext context, IPage page)
    {
        _context = context;
        Page = page;
        page.PageError += (_, error) => _scriptErrors.Add(error);
    }

    /// <summary>Waits for the next app:// URL the page tries to open, and removes it from the list.</summary>
    public async Task<string> NextAppUrlAsync()
    {
        await Page.WaitForFunctionAsync("() => window.__appUrls.length > 0");
        return await Page.EvaluateAsync<string>("() => window.__appUrls.shift()");
    }

    public async Task AssertHealthyAsync()
    {
        Assert.False(await Page.Locator("#blazor-error-ui").IsVisibleAsync(), "Blazor reported an unhandled error.");
        Assert.Empty(_scriptErrors);
    }

    public async ValueTask DisposeAsync() => await _context.DisposeAsync();
}

[CollectionDefinition(Name)]
public sealed class SiteCollection : ICollectionFixture<SiteFixture>
{
    public const string Name = "site";
}
