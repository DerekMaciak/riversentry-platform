using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using RiverSentry.Domain.Entities;
using static Microsoft.Playwright.Assertions;

namespace RiverSentry.E2E.Tests;

/// <summary>What each person sees and can do, and what the site says when it does not know.</summary>
[Collection(SiteCollection.Name)]
public class RoleBehaviourTests(SiteFixture site)
{
    private static readonly Viewport Desktop = Viewport.Named("desktop");

    [Theory]
    [InlineData(Role.SignedOut)]
    [InlineData(Role.NoAccess)]
    public async Task A_private_tower_is_not_shown_without_access(Role role)
    {
        await using var browser = await site.OpenPageAsync(Desktop, role);
        var page = browser.Page;

        await page.GotoAsync($"/device/{site.PrivateDeviceId}");

        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Tower not found" })).ToBeVisibleAsync();
        await page.GotoAsync("/towers");
        await RoleScreenTests.Settled(page);
        await Expect(page.GetByText(SiteFixture.PrivateDeviceName)).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task A_viewer_sees_the_private_tower_and_cannot_change_it()
    {
        await using var browser = await site.OpenPageAsync(Desktop, Role.Viewer);
        var page = browser.Page;

        await page.GotoAsync($"/device/{site.PrivateDeviceId}");

        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = SiteFixture.PrivateDeviceName })).ToBeVisibleAsync();
        await Expect(page.GetByText("gate code is private")).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Link, new() { Name = "Edit tower" })).ToHaveCountAsync(0);
        // Viewers are not given the owner's contact details.
        await Expect(page.GetByText("555-0100")).ToHaveCountAsync(0);

        await page.GotoAsync($"/towers/{site.PrivateDeviceId}/edit");
        await Expect(page.GetByText(new Regex("do(es)? not have access", RegexOptions.IgnoreCase))).ToBeVisibleAsync();
    }

    [Theory]
    [InlineData(Role.SignedOut, false, false, false)]
    [InlineData(Role.Viewer, false, false, false)]
    [InlineData(Role.Owner, true, false, false)]
    [InlineData(Role.Admin, true, true, true)]
    public async Task Navigation_offers_what_the_role_may_do(Role role, bool users, bool types, bool audit)
    {
        await using var browser = await site.OpenPageAsync(Desktop, role);
        var page = browser.Page;
        await page.GotoAsync("/");
        await RoleScreenTests.Settled(page);
        var rail = page.Locator("nav.nav-rail");

        await Expect(rail.GetByRole(AriaRole.Link, new() { Name = "Users & access", IncludeHidden = true })).ToHaveCountAsync(users ? 1 : 0);
        await Expect(rail.GetByRole(AriaRole.Link, new() { Name = "Device types", IncludeHidden = true })).ToHaveCountAsync(types ? 1 : 0);
        await Expect(rail.GetByRole(AriaRole.Link, new() { Name = "Audit log", IncludeHidden = true })).ToHaveCountAsync(audit ? 1 : 0);
    }

    [Fact]
    public async Task An_old_alarm_is_still_shown_as_an_alarm_that_may_have_changed()
    {
        await using var browser = await site.OpenPageAsync(Viewport.Named("phone"));
        var page = browser.Page;

        await page.GotoAsync($"/device/{site.AlarmDeviceId}");

        await Expect(page.Locator(".alarm-banner")).ToContainTextAsync("FLOOD ALARM");
        await Expect(page.Locator(".alarm-banner")).ToContainTextAsync("Current state not known");
        await Expect(page.Locator(".status-badge")).ToHaveTextAsync("Flood alarm");
        await Expect(page.GetByText("Clear", new() { Exact = true })).ToHaveCountAsync(0);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/towers")]
    [InlineData("/map")]
    [InlineData("/alerts")]
    public async Task A_site_that_cannot_reach_its_data_never_looks_all_clear(string path)
    {
        using var web = await site.StartCutOffWebAsync();
        await using var browser = await site.OpenPageAsync(Viewport.Named("phone"), baseUrl: web.BaseUrl);
        var page = browser.Page;

        await page.GotoAsync(path);

        await Expect(page.Locator("main [role=alert]").First).ToBeVisibleAsync(new() { Timeout = 30_000 });
        await Expect(page.Locator("main")).Not.ToContainTextAsync(new Regex(@"all clear|\barmed\b|no alarm reported", RegexOptions.IgnoreCase));
    }

    [Fact]
    public async Task An_owner_gives_and_removes_access()
    {
        await using var browser = await site.OpenPageAsync(Desktop, Role.Owner);
        var page = browser.Page;
        var email = site.People[Role.NoAccess].Email;
        await page.GotoAsync($"/families/{site.FamilyId}");
        var access = page.Locator("#access");

        await access.GetByLabel("Email of an account that has signed in").FillAsync(email);
        await access.GetByLabel("Email of an account that has signed in").BlurAsync();
        await access.GetByRole(AriaRole.Button, new() { Name = "Give access" }).ClickAsync();
        await Expect(page.Locator(".toast").GetByText("Access given.")).ToBeVisibleAsync();

        var row = access.Locator("li.row", new() { HasText = email });
        await row.GetByRole(AriaRole.Button, new() { Name = "Remove" }).ClickAsync();
        await page.GetByRole(AriaRole.Alertdialog).GetByRole(AriaRole.Button, new() { Name = "Remove access" }).ClickAsync();
        await Expect(page.Locator(".toast").GetByText("Access removed.")).ToBeVisibleAsync();
        await Expect(row).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task An_administrator_records_maintenance_and_edits_a_tower()
    {
        await using var browser = await site.OpenPageAsync(Viewport.Named("phone"), Role.Administrator);
        var page = browser.Page;

        await page.GotoAsync($"/maintenance?device={site.PrivateDeviceId}");
        await page.GetByLabel("Done by").FillAsync("E2E technician");
        await page.GetByLabel("Done by").BlurAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Add record" }).ClickAsync();
        await Expect(page.GetByText("Record added.")).ToBeVisibleAsync();
        await Expect(page.Locator("li.row", new() { HasText = "E2E technician" })).ToBeVisibleAsync();

        await page.GotoAsync($"/towers/{site.PrivateDeviceId}/edit");
        await page.GetByLabel("Location description").FillAsync("By the E2E gate");
        await page.GetByLabel("Location description").BlurAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        await Expect(page.GetByText("Saved.")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task A_person_deletes_their_own_account()
    {
        var id = "e2e-leaver-" + Guid.NewGuid().ToString("N")[..8];
        var person = new SiteFixture.Person(id, $"{id}@example.test", "E2E Leaver");
        await using var browser = await site.OpenPageAsync(Viewport.Named("phone"));
        var page = browser.Page;
        await page.GotoAsync(SiteFixture.SignInPath(person));

        await page.GetByRole(AriaRole.Button, new() { Name = "Delete my account" }).ClickAsync();
        var dialog = page.GetByRole(AriaRole.Alertdialog);
        var confirm = dialog.GetByRole(AriaRole.Button, new() { Name = "Delete account" });
        await Expect(confirm).ToBeDisabledAsync();
        await dialog.GetByRole(AriaRole.Textbox).FillAsync("DELETE");
        await confirm.ClickAsync();

        // Exactly this sentence: the dialog's own warning also has "you are signed out" in it.
        await Expect(page.GetByText("You are signed out.", new() { Exact = true })).ToBeVisibleAsync();
        // The page offers it; so does the header.
        await Expect(page.GetByRole(AriaRole.Main).GetByRole(AriaRole.Link, new() { Name = "Sign in" })).ToBeVisibleAsync();
        Assert.False(await site.DbAsync(db => db.Users.AnyAsync(u => u.Email == person.Email)));
    }

    [Fact]
    public async Task Signing_out_ends_the_session()
    {
        await using var browser = await site.OpenPageAsync(Desktop, Role.Viewer);
        var page = browser.Page;
        await page.GotoAsync("/account");

        await page.GetByRole(AriaRole.Button, new() { Name = "Sign out" }).ClickAsync();

        await Expect(page.GetByText("You are signed out.")).ToBeVisibleAsync();
        await page.GotoAsync($"/device/{site.PrivateDeviceId}");
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Tower not found" })).ToBeVisibleAsync();
    }
}
