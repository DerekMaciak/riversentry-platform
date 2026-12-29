using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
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
public sealed class SiteFixture : IAsyncLifetime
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
    private AppProcess? _api;
    private AppProcess? _web;
    private IPlaywright? _playwright;
    private IBrowser? _browser;

    public string WebUrl => _web!.BaseUrl;
    public string FamilyName { get; } = SeedData.GetFamilies()[0].Name;

    public async Task InitializeAsync()
    {
        try
        {
            _api = await AppProcess.StartAsync("RiverSentry.Api", new Dictionary<string, string>
            {
                ["ASPNETCORE_ENVIRONMENT"] = "Testing",
                ["ConnectionStrings__DefaultConnection"] = _database.ConnectionString
            });
            await AddTestTowerAsync();

            // Development, because only then does a built (unpublished) site serve the shared library's files.
            _web = await AppProcess.StartAsync("RiverSentry.Web", new Dictionary<string, string>
            {
                ["ASPNETCORE_ENVIRONMENT"] = "Development",
                ["Api__BaseUrl"] = _api.BaseUrl
            });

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

    private async Task AddTestTowerAsync()
    {
        var options = new DbContextOptionsBuilder<RiverSentryDbContext>()
            .UseSqlServer(_database.ConnectionString).Options;
        await using var db = new RiverSentryDbContext(options);
        var now = DateTime.UtcNow;

        db.Devices.Add(new Device
        {
            Id = DeviceId, Name = DeviceName, MacAddress = "E2E000000001", ProductTypeId = 1,
            FamilyId = SeedData.GetFamilies()[0].Id, Latitude = 30.05, Longitude = -99.35,
            LocationDescription = DeviceLocation, State = DeviceState.Armed, IsOnline = true,
            InstalledAt = now, CreatedAt = now, LastStatusAt = now, Notes = "private e2e note"
        });
        db.Devices.Add(new Device
        {
            Id = SilentDeviceId, Name = SilentDeviceName, MacAddress = "E2E000000002", ProductTypeId = 1,
            Latitude = 30.06, Longitude = -99.36, State = DeviceState.Armed, IsOnline = true, CreatedAt = now
        });
        db.DeviceStatuses.Add(new DeviceStatus
        {
            Id = Guid.NewGuid(), DeviceId = DeviceId, State = DeviceState.Armed,
            MainVolts = 12.6, BatteryVolts = 12.3, ReceivedAt = now
        });
        await db.SaveChangesAsync();
    }

    public async Task<SitePage> OpenPageAsync(Viewport viewport)
    {
        var context = await _browser!.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = WebUrl,
            ViewportSize = new ViewportSize { Width = viewport.Width, Height = viewport.Height },
            HasTouch = viewport.Touch,
            IsMobile = viewport.Touch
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
