using System.Net.Http.Json;
using System.Security.Cryptography;
using Microsoft.Playwright;
using RiverSentry.Contracts.Identity;
using static Microsoft.Playwright.Assertions;

namespace RiverSentry.E2E.Tests;

/// <summary>An owner's phone asks, an administrator approves and later revokes it, also on a narrow phone.</summary>
[Collection(SiteCollection.Name)]
public class PhoneCredentialScreenTests(SiteFixture site)
{
    private static readonly Viewport Narrow = new("narrow", 360, 740, true);

    [Theory]
    [InlineData("narrow")]
    [InlineData("desktop")]
    public async Task An_administrator_approves_and_revokes_a_phone(string size)
    {
        var name = $"E2E {size} phone with a rather long device name";
        using var everyday = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var guarded = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var message = PhoneCertificates.EnrolMessage(Public(everyday), Public(guarded));
        using var api = new HttpClient { BaseAddress = new Uri(site.ApiUrl) };
        api.DefaultRequestHeaders.Add("X-Test-User", site.People[Role.Viewer].Id);
        var enrolled = await api.PostAsJsonAsync("api/v1/phone-credentials", new
        {
            kind = "owner", deviceName = name, platform = "ios",
            publicKey = Hex(Public(everyday)), guardedPublicKey = Hex(Public(guarded)),
            enrolSignature = Sign(everyday, message), guardedEnrolSignature = Sign(guarded, message)
        });
        Assert.True(enrolled.IsSuccessStatusCode, await enrolled.Content.ReadAsStringAsync());

        var viewport = size == "narrow" ? Narrow : Viewport.Named(size);
        await using var browser = await site.OpenPageAsync(viewport, Role.Admin);
        var page = browser.Page;
        await page.GotoAsync("/phone-credentials");
        await RoleScreenTests.Settled(page);

        var request = page.GetByTestId("pending-phone").Filter(new() { HasText = name });
        await request.GetByLabel("Tower family number").FillAsync("7");
        await request.GetByLabel("Owner role").SelectOptionAsync("admin");
        await FitsAsync(browser);
        await request.GetByRole(AriaRole.Button, new() { Name = "Approve" }).ClickAsync();
        await Expect(page.GetByText("Approved. The phone can now fetch its certificate.")).ToBeVisibleAsync();

        var approved = page.GetByTestId("approved-phone").Filter(new() { HasText = name });
        await Expect(approved).ToContainTextAsync("family 7");
        await approved.GetByRole(AriaRole.Button, new() { Name = "Revoke" }).ClickAsync();
        await FitsAsync(browser);
        await page.GetByRole(AriaRole.Alertdialog).GetByRole(AriaRole.Button, new() { Name = "Revoke" }).ClickAsync();
        await Expect(page.GetByText("Revoked.", new() { Exact = true })).ToBeVisibleAsync();
        await Expect(approved).ToHaveCountAsync(0);
        await FitsAsync(browser);
    }

    private static byte[] Public(ECDsa key)
    {
        var p = key.ExportParameters(false);
        return [.. p.Q.X!, .. p.Q.Y!];
    }

    private static string Hex(byte[] bytes) => Convert.ToHexStringLower(bytes);

    private static string Sign(ECDsa key, byte[] message) =>
        Hex(key.SignData(message, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));

    private static async Task FitsAsync(SitePage browser)
    {
        await browser.AssertHealthyAsync();
        var layout = await browser.Page.EvaluateAsync<System.Text.Json.JsonElement>(RoleScreenTests.Measure);
        Assert.True(layout.GetProperty("wide").GetInt32() <= 1, "The page scrolls sideways.");
        Assert.Empty(layout.GetProperty("small").EnumerateArray().Select(s => s.GetString()));
    }
}
