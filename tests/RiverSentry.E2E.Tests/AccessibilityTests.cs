using System.Reflection;
using System.Text;
using Deque.AxeCore.Commons;
using Deque.AxeCore.Playwright;
using Microsoft.AspNetCore.Components;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace RiverSentry.E2E.Tests;

/// <summary>
/// axe-core over every routed page of the website (WCAG 2.2 A and AA rules), dark and light, phone
/// and desktop, signed out and as administrator. axe finds only part of what WCAG asks for: passing
/// here is not conformance. See .claude/skills/accessibility and docs/accessibility-status.md.
/// Set RIVERSENTRY_A11Y_REPORT to a folder to keep the findings as text.
/// </summary>
[Collection(SiteCollection.Name)]
public class AccessibilityTests(SiteFixture site)
{
    /// <summary>
    /// How to open each @page route. A new page fails <see cref="Every_routed_page_is_checked"/>
    /// until it is listed here (and in docs/accessibility-status.md).
    /// </summary>
    internal static readonly Dictionary<string, string> Routes = new()
    {
        ["/"] = "/", ["/account"] = "/account", ["/admin"] = "/admin",
        ["/admin/api-clients"] = "/admin/api-clients", ["/admin/areas"] = "/admin/areas",
        ["/admin/audit"] = "/admin/audit", ["/admin/device-types"] = "/admin/device-types",
        ["/admin/families"] = "/admin/families", ["/admin/towers"] = "/admin/towers", ["/admin/users"] = "/admin/users",
        ["/alarms"] = "/alarms", ["/alerts"] = "/alerts",
        ["/api-clients"] = "/api-clients", ["/api-clients/{Id:guid}"] = "/api-clients/{none}",
        ["/areas"] = "/areas", ["/areas/{Id:guid}"] = "/areas/{area}", ["/audit"] = "/audit",
        ["/device-types"] = "/device-types", ["/device/{DeviceId:guid}"] = "/device/{tower}",
        ["/devices"] = "/devices", ["/Error"] = "/Error", ["/events"] = "/events", ["/families"] = "/families",
        ["/families/{Id:guid}"] = "/families/{family}", ["/families/{Id:guid}/follow"] = "/families/{family}/follow",
        ["/following"] = "/following", ["/help"] = "/help", ["/issues"] = "/issues", ["/issues/{Id:guid}"] = "/issues/{none}",
        ["/report"] = "/report", ["/locations"] = "/locations", ["/maintenance"] = "/maintenance",
        ["/map"] = "/map", ["/monitor"] = "/monitor", ["/more"] = "/more", ["/not-found"] = "/not-found",
        ["/notifications"] = "/notifications", ["/phone-credentials"] = "/phone-credentials",
        ["/remote"] = "/remote", ["/river-map"] = "/river-map", ["/tower-keys"] = "/tower-keys",
        ["/tower-keys/{Id:guid}"] = "/tower-keys/{tower}", ["/towers"] = "/towers",
        ["/towers/register"] = "/towers/register", ["/towers/{Id:guid}/edit"] = "/towers/{tower}/edit",
        ["/triggers"] = "/triggers", ["/users"] = "/users", ["/users/{Id:guid}"] = "/users/{me}"
    };

    [Fact]
    public void Every_routed_page_is_checked()
    {
        var web = Assembly.Load("RiverSentry.Web");
        var shared = Assembly.Load("RiverSentry.UI.Shared");
        var routed = web.GetTypes().Concat(shared.GetTypes())
            .SelectMany(t => t.GetCustomAttributes<RouteAttribute>())
            .Select(r => r.Template).Order().ToArray();

        Assert.Equal(routed, Routes.Keys.Order().ToArray());
    }

    [Theory]
    [InlineData(Role.Admin, "phone", "dark")]
    [InlineData(Role.Admin, "phone", "light")]
    [InlineData(Role.Admin, "desktop", "dark")]
    [InlineData(Role.Admin, "desktop", "light")]
    [InlineData(Role.SignedOut, "phone", "dark")]
    [InlineData(Role.SignedOut, "desktop", "light")]
    public async Task Pages_pass_axe(Role role, string viewport, string theme)
    {
        await using var browser = await site.OpenPageAsync(Viewport.Named(viewport), role);
        var page = browser.Page;
        await page.AddInitScriptAsync($"localStorage.setItem('rs-theme', '{theme}')");
        var me = role == Role.Admin
            ? await site.DbAsync(db => Task.FromResult(db.Users.Single(u => u.ExternalId == site.People[role].Id).Id))
            : Guid.Empty;

        var findings = new StringBuilder();
        foreach (var (route, template) in Routes.OrderBy(r => r.Key))
        {
            await page.GotoAsync(Url(template, me));
            await Settled(page);
            await Scan(page, route, findings);
        }
        Report($"{role}-{viewport}-{theme}", findings);
    }

    /// <summary>SC 1.4.10: at 320 CSS pixels (400% zoom of a desktop) nothing scrolls sideways.</summary>
    [Fact]
    public async Task Pages_reflow_at_320_pixels()
    {
        await using var browser = await site.OpenPageAsync(new Viewport("reflow", 320, 640, true), Role.Admin);
        var page = browser.Page;
        var me = await site.DbAsync(db => Task.FromResult(db.Users.Single(u => u.ExternalId == site.People[Role.Admin].Id).Id));

        var findings = new StringBuilder();
        foreach (var (route, template) in Routes.OrderBy(r => r.Key))
        {
            await page.GotoAsync(Url(template, me));
            await Settled(page);
            var wide = await page.EvaluateAsync<int>("document.documentElement.scrollWidth - document.documentElement.clientWidth");
            if (wide > 1) findings.AppendLine($"{route} | scrolls sideways by {wide}px");
        }
        Report("reflow-320", findings);
    }

    /// <summary>Dialogs are not there until opened, so the page sweep does not see them.</summary>
    [Fact]
    public async Task Confirm_dialog_takes_the_keyboard_and_lets_it_go_with_escape()
    {
        await using var browser = await site.OpenPageAsync(Viewport.Desktop, Role.Admin);
        var page = browser.Page;
        await page.GotoAsync("/account");
        await Settled(page);

        await page.GetByRole(AriaRole.Button, new() { Name = "Delete my account" }).ClickAsync();
        var dialog = page.GetByRole(AriaRole.Alertdialog);
        await Expect(dialog.GetByRole(AriaRole.Button, new() { Name = "Cancel" })).ToBeFocusedAsync();
        var findings = new StringBuilder();
        await Scan(page, "confirm dialog", findings);
        Report("confirm-dialog", findings);

        await page.Keyboard.PressAsync("Escape");
        await Expect(dialog).ToHaveCountAsync(0);
    }

    /// <summary>Revoking a tower's upload key asks first, and saying no leaves the key working.</summary>
    [Fact]
    public async Task Revoking_an_upload_key_asks_first()
    {
        await using var browser = await site.OpenPageAsync(Viewport.Phone, Role.Admin);
        var page = browser.Page;
        await page.GotoAsync($"/device/{site.SilentDeviceId}");
        await Settled(page);
        var panel = page.Locator(".tower-keys");
        await panel.GetByRole(AriaRole.Button, new() { Name = "Issue a key" }).ClickAsync();
        await panel.GetByRole(AriaRole.Button, new() { Name = "Revoke", Exact = true }).ClickAsync();

        var dialog = page.GetByRole(AriaRole.Alertdialog);
        await Expect(dialog.GetByRole(AriaRole.Button, new() { Name = "Cancel" })).ToBeFocusedAsync();
        var findings = new StringBuilder();
        await Scan(page, "revoke key dialog", findings);
        Report("revoke-key-dialog", findings);

        await page.Keyboard.PressAsync("Escape");
        await Expect(dialog).ToHaveCountAsync(0);
        Assert.Equal(1, await site.DbAsync(db => Task.FromResult(
            db.TowerKeys.Count(k => k.DeviceId == site.SilentDeviceId && k.RevokedAt == null))));

        await panel.GetByRole(AriaRole.Button, new() { Name = "Revoke", Exact = true }).ClickAsync();
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Revoke key" }).ClickAsync();
        await Expect(panel.GetByText("Key revoked.")).ToBeVisibleAsync();
        Assert.Equal(0, await site.DbAsync(db => Task.FromResult(
            db.TowerKeys.Count(k => k.DeviceId == site.SilentDeviceId && k.RevokedAt == null))));
    }

    private string Url(string template, Guid me) => template
        .Replace("{tower}", site.DeviceId.ToString()).Replace("{area}", site.AreaId.ToString())
        .Replace("{family}", site.FamilyId.ToString()).Replace("{me}", me.ToString())
        .Replace("{none}", Guid.Empty.ToString());

    private static async Task Settled(IPage page)
    {
        // Longer than the usual five seconds: this walks every page, on a machine that may be busy.
        var slow = new LocatorAssertionsToHaveCountOptions { Timeout = 30_000 };
        await Expect(page.Locator("main h1").First).ToBeVisibleAsync(new() { Timeout = 30_000 });
        await Expect(page.Locator("main .statebox[role=status]")).ToHaveCountAsync(0, slow);
        await Expect(page.Locator("main p[role=status]", new() { HasText = "Loading" })).ToHaveCountAsync(0, slow);
        // A map is drawn after the data; scanned too early, its controls are not seen.
        await page.WaitForFunctionAsync(
            "() => [...document.querySelectorAll('.map-canvas')].every(m => m.classList.contains('leaflet-container'))");
        await page.WaitForTimeoutAsync(400);
    }

    internal static async Task Scan(IPage page, string name, StringBuilder findings)
    {
        var result = await page.RunAxe(new AxeRunOptions
        {
            RunOnly = RunOnlyOptions.Tags("wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa")
        });
        foreach (var violation in result.Violations)
            foreach (var node in violation.Nodes)
                findings.AppendLine($"{name} | {violation.Id} ({violation.Impact}) | {node.Target} | {violation.Help}");
    }

    private static void Report(string name, StringBuilder findings)
    {
        var folder = Environment.GetEnvironmentVariable("RIVERSENTRY_A11Y_REPORT");
        if (!string.IsNullOrWhiteSpace(folder))
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, name + ".txt"), findings.ToString());
        }
        Assert.True(findings.Length == 0, findings.ToString());
    }
}
