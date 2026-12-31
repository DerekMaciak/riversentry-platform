using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace RiverSentry.E2E.Tests;

/// <summary>Its own site and database, so that what other tests add cannot change what is compared.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ReleasedShellCollection : ICollectionFixture<SiteFixture>
{
    public const string Name = "released shell";
}

/// <summary>
/// The released store app (?shell=mobile, no appv) must look as it did when the baseline was taken: every
/// kind of element on its pages, with its classes and computed look, and the colour tokens. Text, times and
/// the number of rows are not compared. Baselines/released-shell.txt changes only when the store app is meant
/// to change: set RIVERSENTRY_UPDATE_SHELL_BASELINE=1 to write it again, and review the difference.
/// </summary>
[Collection(ReleasedShellCollection.Name)]
public class ReleasedShellTests(SiteFixture site)
{
    private const string Snapshot = """
        () => {
            const properties = ['display', 'position', 'color', 'background-color', 'background-image', 'font-family',
                'font-size', 'font-weight', 'line-height', 'text-transform', 'letter-spacing', 'text-align',
                'text-decoration-line', 'margin-top', 'margin-right', 'margin-bottom', 'margin-left', 'padding-top',
                'padding-right', 'padding-bottom', 'padding-left', 'border-top', 'border-right', 'border-bottom',
                'border-left', 'border-radius', 'box-shadow', 'outline-style', 'opacity', 'min-height', 'gap',
                'flex-direction', 'align-items', 'justify-content', 'grid-template-areas', 'z-index'];
            const name = e => e.tagName.toLowerCase() + [...e.classList].filter(c => !c.startsWith('leaflet-'))
                .sort().map(c => '.' + c).join('');
            const lines = new Set();
            const tokens = getComputedStyle(document.documentElement);
            for (const t of ['--bg', '--surface', '--surface2', '--line', '--control', '--text', '--text2', '--accent',
                    '--on-accent', '--alarm', '--alarm-fill', '--alarm-tint', '--drill', '--drill-tint', '--ok',
                    '--ok-tint', '--fault', '--fault-tint', '--unknown', '--unknown-tint', 'color-scheme'])
                lines.add(`root ${t}: ${tokens.getPropertyValue(t).trim()}`);
            const all = [document.body, ...document.body.querySelectorAll('*')];
            for (const e of all) {
                if (e.closest('script, style, svg *, .leaflet-container *, #components-reconnect-modal, #blazor-error-ui')) continue;
                const style = getComputedStyle(e);
                const parent = e.parentElement === document.documentElement ? '' : name(e.parentElement) + ' > ';
                lines.add(parent + name(e) + ' { ' + properties.map(p => p + ':' + style.getPropertyValue(p)).join('; ') + ' }');
            }
            return [...lines].sort();
        }
        """;

    private static string BaselinePath => Path.Combine(AppProcess.RepositoryRoot(),
        "tests", "RiverSentry.E2E.Tests", "Baselines", "released-shell.txt");

    [Fact]
    public async Task The_released_app_looks_as_before()
    {
        (string Path, string Ready)[] pages =
        [
            ("/", ".dashboard-grid .install-item"), ("/map", ".map-canvas .device-marker"),
            ("/devices", ".device-grid .device-card"), ($"/device/{site.DeviceId}", ".section-title:text-is('Sensors')"),
            ($"/device/{site.AlarmDeviceId}", ".section-title:text-is('Sensors')"), ("/alerts", ".alarm-player .alarm-btn"),
            ("/locations", ".locations-grid .location-card"), ("/account", "main h1")
        ];

        var lines = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var viewport in new[] { Viewport.Phone, Viewport.Tablet })
        {
            // A light device: the released app stays dark.
            await using var browser = await site.OpenPageAsync(viewport, scheme: ColorScheme.Light);
            var page = browser.Page;
            foreach (var (path, ready) in pages)
            {
                await page.GotoAsync(path + "?shell=mobile");
                await Expect(page.Locator(ready).First).ToBeVisibleAsync();
                await RoleScreenTests.Settled(page);
                await page.WaitForTimeoutAsync(1500);
                var name = path.StartsWith("/device/") ? "/device/{id}" : path;
                foreach (var line in await page.EvaluateAsync<string[]>(Snapshot))
                    lines.Add($"{viewport.Name} {name} | {line}");
                await browser.AssertHealthyAsync();
            }
        }

        if (Environment.GetEnvironmentVariable("RIVERSENTRY_UPDATE_SHELL_BASELINE") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(BaselinePath)!);
            await File.WriteAllTextAsync(BaselinePath, string.Join("\n", lines) + "\n");
            return;
        }

        var before = (await File.ReadAllLinesAsync(BaselinePath)).ToHashSet(StringComparer.Ordinal);
        var added = lines.Where(l => !before.Contains(l)).ToList();
        var gone = before.Where(l => !lines.Contains(l)).Order(StringComparer.Ordinal).ToList();
        Assert.True(added.Count == 0 && gone.Count == 0,
            $"The released app's pages changed.\nNew ({added.Count}):\n{string.Join("\n", added.Take(15))}"
            + $"\nGone ({gone.Count}):\n{string.Join("\n", gone.Take(15))}");
    }
}
