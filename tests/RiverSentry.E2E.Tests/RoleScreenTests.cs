using System.Text.Json;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace RiverSentry.E2E.Tests;

/// <summary>
/// Every screen each role can reach, at every size, on the website and inside the app: it loads,
/// does not scroll sideways, its controls are large enough, and nothing fails in the browser.
/// Set RIVERSENTRY_E2E_SCREENSHOTS to a folder outside the repository to keep pictures.
/// </summary>
[Collection(SiteCollection.Name)]
public class RoleScreenTests(SiteFixture site)
{
    private IEnumerable<string> Paths(Role role)
    {
        string[] everyone = ["/", "/towers", "/map", "/alerts", "/locations", "/maintenance", "/account", "/more",
            "/monitor", "/monitor?view=wall", "/events", "/notifications", "/following",
            $"/device/{site.DeviceId}", $"/device/{site.AlarmDeviceId}", "/nowhere"];
        var family = $"/families/{site.FamilyId}";
        string[] data = ["/admin", "/admin/towers", "/admin/users", "/admin/families", "/admin/areas",
            "/admin/device-types", "/admin/api-clients", "/admin/audit"];
        return role switch
        {
            Role.SignedOut => [.. everyone, "/families", "/users", "/audit", "/api-clients", "/admin/towers"],
            Role.NoAccess => [.. everyone, "/families", "/users", "/api-clients", "/phone-credentials", "/admin/users"],
            Role.Viewer => [.. everyone, "/families", family, $"/device/{site.PrivateDeviceId}", "/audit"],
            Role.Administrator or Role.Owner =>
                [.. everyone, "/families", family, "/users", $"/towers/{site.PrivateDeviceId}/edit", "/admin/api-clients"],
            Role.AreaViewer => [.. everyone, "/areas", $"/areas/{site.AreaId}", "/families", family],
            _ =>
            [
                .. everyone, "/areas", $"/areas/{site.AreaId}", "/families", family, "/users", "/users/{me}",
                "/device-types", "/remote", "/audit", "/api-clients", "/phone-credentials", "/tower-keys", $"/towers/{site.PrivateDeviceId}/edit", $"/device/{site.PrivateDeviceId}", .. data
            ]
        };
    }

    public static TheoryData<Role, string, bool> Cases()
    {
        var data = new TheoryData<Role, string, bool>();
        foreach (var role in Enum.GetValues<Role>())
            foreach (var viewport in new[] { "phone", "tablet", "desktop" })
                foreach (var shell in new[] { false, true })
                    data.Add(role, viewport, shell);
        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Screens_fit_and_work(Role role, string viewport, bool shell)
    {
        await using var browser = await site.OpenPageAsync(Viewport.Named(viewport), role);
        var page = browser.Page;
        var problems = new List<string>();
        var shots = Environment.GetEnvironmentVariable("RIVERSENTRY_E2E_SCREENSHOTS");
        var me = role == Role.Admin
            ? await site.DbAsync(db => Task.FromResult(db.Users.Single(u => u.ExternalId == site.People[role].Id).Id))
            : Guid.Empty;

        foreach (var path in Paths(role))
        {
            var url = path.Replace("{me}", me.ToString());
            await page.GotoAsync(url + (shell ? $"{(url.Contains('?') ? '&' : '?')}shell=mobile" : ""));
            await Settled(page);
            await browser.AssertHealthyAsync();

            var layout = await page.EvaluateAsync<JsonElement>(Measure);
            if (layout.GetProperty("wide").GetInt32() > 1)
                problems.Add($"{path}: scrolls sideways by {layout.GetProperty("wide").GetInt32()}px");
            foreach (var small in layout.GetProperty("small").EnumerateArray())
                problems.Add($"{path}: small control {small.GetString()}");
            if (shell && await page.Locator("a[href*='/device/'], a[href^='device/']").CountAsync() > 0)
                problems.Add($"{path}: a link the app would take over");
            if (shell && await page.Locator("a[href*='auth/']").CountAsync() > 0)
                problems.Add($"{path}: offers a sign-in the app cannot do");

            if (!string.IsNullOrWhiteSpace(shots))
            {
                var name = path.Trim('/').Replace('/', '_').Replace('?', '_');
                foreach (var id in new[] { site.DeviceId, site.AlarmDeviceId, site.PrivateDeviceId, site.FamilyId, site.AreaId })
                    name = name.Replace(id.ToString(), id == site.DeviceId ? "armed" : id == site.AlarmDeviceId ? "alarm"
                        : id == site.PrivateDeviceId ? "private" : id == site.FamilyId ? "family" : "area");
                await page.ScreenshotAsync(new()
                {
                    Path = Path.Combine(shots, $"{role}-{viewport}{(shell ? "-shell" : "")}-{(name.Length == 0 ? "overview" : name)}.png"),
                    FullPage = true
                });
            }
        }

        Assert.True(problems.Count == 0, string.Join("\n", problems.Distinct()));
    }

    /// <summary>The map page on a narrow screen keeps its towers in a sheet at the bottom; opens it, if there.</summary>
    public static async Task OpenSheetAsync(Microsoft.Playwright.IPage page)
    {
        var grip = page.Locator(".rv-grip");
        if (await grip.IsVisibleAsync()) await grip.ClickAsync();
    }

    internal static async Task Settled(IPage page)
    {
        await Expect(page.Locator("main h1").First).ToBeVisibleAsync();
        await Expect(page.Locator("main .statebox[role=status]")).ToHaveCountAsync(0);
        await Expect(page.Locator("main p[role=status]", new() { HasText = "Loading" })).ToHaveCountAsync(0);
    }

    // Sideways overflow of the page, and controls under 44px high (the design asks for 48; inline text links are excluded).
    internal const string Measure = """
        () => {
            const wide = document.documentElement.scrollWidth - document.documentElement.clientWidth;
            const small = [];
            const controls = 'button, a.btn, a.row, a.chip, select, input:not([type=checkbox]):not([type=hidden]), textarea, nav a, summary';
            for (const el of document.querySelectorAll(controls)) {
                if (el.closest('.leaflet-container, #blazor-error-ui, #components-reconnect-modal')) continue;
                const box = el.getBoundingClientRect();
                if (box.width === 0 || box.height === 0) continue;
                // With a mouse the module list is compact; WCAG 2.2 asks for 24px.
                const least = el.closest('.app-pane') && matchMedia('(pointer: fine)').matches ? 24 : 44;
                if (box.height < least || box.width < least)
                    small.push(`${el.tagName.toLowerCase()}.${el.className} "${(el.textContent || '').trim().slice(0, 30)}" ${Math.round(box.width)}x${Math.round(box.height)}`);
            }
            for (const img of document.querySelectorAll('main img:not(.leaflet-tile)'))
                if (img.complete && img.naturalWidth === 0 && !img.closest('.leaflet-container')) small.push(`broken picture ${img.getAttribute('src')}`);
            return { wide, small };
        }
        """;
}
