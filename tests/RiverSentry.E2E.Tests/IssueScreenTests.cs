using System.Text;
using Microsoft.Playwright;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;
using static Microsoft.Playwright.Assertions;

namespace RiverSentry.E2E.Tests;

/// <summary>Sending a report, answering it, and the administrators' Issues page.</summary>
[Collection(SiteCollection.Name)]
public class IssueScreenTests(SiteFixture site)
{
    private const string Text = "<img src=x onerror=window.__hit=1> the map is empty";

    [Theory]
    [InlineData("phone")]
    [InlineData("desktop")]
    public async Task A_report_is_sent_answered_and_read(string size)
    {
        await site.DbAsync(db => { db.UserReports.RemoveRange(db.UserReports); return db.SaveChangesAsync(); });

        await using var owner = await site.OpenPageAsync(Viewport.Named(size), Role.Owner);
        var page = owner.Page;
        await page.GotoAsync("/report?kind=problem&from=%2Fmap&ref=abc123abc123");
        await Expect(page.GetByText("Not for emergencies.")).ToBeVisibleAsync();
        await Expect(page.GetByText("Error reference abc123abc123.")).ToBeVisibleAsync();
        await page.GetByLabel("What happened, and what did you expect?").FillAsync(Text);
        await page.GetByRole(AriaRole.Button, new() { Name = "Send" }).ClickAsync();
        await Expect(page.GetByText("Sent. You can follow it below.")).ToBeVisibleAsync();

        await using var admin = await site.OpenPageAsync(Viewport.Named(size), Role.Admin);
        var issues = admin.Page;
        await issues.GotoAsync("/issues");
        await issues.GetByRole(AriaRole.Button, new() { Name = "From users" }).ClickAsync();
        // Written by a person, shown as text: never run.
        await Expect(issues.GetByText(Text)).ToBeVisibleAsync();
        await issues.GetByLabel("Reply (the sender reads this)").FillAsync("Looking at it.");
        await issues.Locator("form select").SelectOptionAsync("Planned");
        await issues.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        await Expect(issues.GetByText("Saved. The sender sees it.")).ToBeVisibleAsync();

        await page.ReloadAsync();
        await Expect(page.GetByText("Looking at it.")).ToBeVisibleAsync();
        await Expect(page.GetByText("Planned", new() { Exact = true })).ToBeVisibleAsync();
        Assert.False(await page.EvaluateAsync<bool>("window.__hit === 1"));
        await owner.AssertHealthyAsync();
        await admin.AssertHealthyAsync();
    }

    [Fact]
    public async Task An_issue_opens_and_passes_axe_and_others_are_refused()
    {
        var id = Guid.NewGuid();
        await site.DbAsync(db =>
        {
            db.Issues.Add(new Issue
            {
                Id = id, Fingerprint = id.ToString("N"), App = "api", Severity = IssueSeverity.High,
                ExceptionType = "InvalidOperationException", Message = "E2E made-up fault", Operation = "GET api/v1/x",
                Stack = "   at RiverSentry.Api.X.Y()", Count = 3, FirstSeenAt = DateTime.UtcNow,
                LastSeenAt = DateTime.UtcNow, FirstVersion = "1", LastVersion = "1"
            });
            return db.SaveChangesAsync();
        });

        await using var admin = await site.OpenPageAsync(Viewport.Phone, Role.Admin);
        var page = admin.Page;
        await page.GotoAsync($"/issues/{id}");
        await Expect(page.GetByText("E2E made-up fault")).ToBeVisibleAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Copy for Claude" }).ClickAsync();
        await Expect(page.GetByLabel("Copied text")).ToHaveValueAsync(new System.Text.RegularExpressions.Regex("GET api/v1/x"));
        var findings = new StringBuilder();
        await AccessibilityTests.Scan(page, "issue", findings);
        Assert.Equal("", findings.ToString());
        await admin.AssertHealthyAsync();

        await using var owner = await site.OpenPageAsync(Viewport.Phone, Role.Owner);
        await owner.Page.GotoAsync("/issues");
        await Expect(owner.Page.GetByText("You do not have access to this.")).ToBeVisibleAsync();
    }
}
