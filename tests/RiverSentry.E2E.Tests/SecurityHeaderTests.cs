namespace RiverSentry.E2E.Tests;

/// <summary>The website's answers may only be framed by itself, error pages included.</summary>
[Collection(SiteCollection.Name)]
public sealed class SecurityHeaderTests(SiteFixture site)
{
    [Theory]
    [InlineData("/")]
    [InlineData("/alerts?shell=mobile")]
    [InlineData("/no-such-page")]
    public async Task Pages_carry_the_security_headers(string path)
    {
        using var client = new HttpClient();

        var response = await client.GetAsync(site.WebUrl.TrimEnd('/') + path);

        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal("SAMEORIGIN", Assert.Single(response.Headers.GetValues("X-Frame-Options")));
        Assert.Equal("strict-origin-when-cross-origin", Assert.Single(response.Headers.GetValues("Referrer-Policy")));
    }
}
