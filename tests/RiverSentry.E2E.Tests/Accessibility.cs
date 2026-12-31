using Deque.AxeCore.Commons;
using Deque.AxeCore.Playwright;
using Microsoft.Playwright;

namespace RiverSentry.E2E.Tests;

internal static class Accessibility
{
    /// <summary>The automatic WCAG 2.2 A and AA checks, contrast included. It does not replace checking by hand.</summary>
    public static async Task AssertAsync(IPage page, string where, string? within = null)
    {
        var found = await ViolationsAsync(page, within);
        Assert.True(found.Count == 0, $"{where}\n{string.Join("\n", found)}");
    }

    public static async Task<IReadOnlyList<string>> ViolationsAsync(IPage page, string? within = null)
    {
        var options = new AxeRunOptions
        {
            RunOnly = new RunOnlyOptions { Type = "tag", Values = ["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"] }
        };
        var result = within is null
            ? await page.RunAxe(options)
            : await page.Locator(within).RunAxe(options);
        // A map pin's place is what it means, so its size is excepted (WCAG 2.5.8, "essential"); each map's towers
        // can also be chosen from a list.
        var violations = result.Violations.Where(v =>
            v.Id != "target-size" || !v.Nodes.All(n => n.Html.Contains("leaflet-marker-icon")));
        return violations.Select(v =>
            $"{v.Id}: {v.Help} [{string.Join(" | ", v.Nodes.Take(4).Select(n => n.Html.Length > 140 ? n.Html[..140] : n.Html))}]").ToList();
    }
}
