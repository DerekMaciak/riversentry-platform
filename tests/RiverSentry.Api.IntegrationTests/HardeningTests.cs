using System.Net;
using Microsoft.AspNetCore.Hosting;

namespace RiverSentry.Api.IntegrationTests;

/// <summary>Response headers, limits and bounds on what anyone may ask for.</summary>
public sealed class HardeningTests
{
    private static string Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) ? string.Join(",", values) : "";

    [Theory]
    [InlineData("/api/devices")]
    [InlineData("/api/v1/me")]
    [InlineData("/no-such-route")]
    public async Task Every_answer_carries_the_security_headers(string route)
    {
        await using var host = new SignedInHost();

        var response = await host.Anonymous().GetAsync(route);

        Assert.Equal("nosniff", Header(response, "X-Content-Type-Options"));
        Assert.Equal("DENY", Header(response, "X-Frame-Options"));
        Assert.Equal("no-referrer", Header(response, "Referrer-Policy"));
    }

    [Fact]
    public async Task Https_answers_from_a_real_host_ask_for_https_from_then_on()
    {
        await using var host = new SignedInHost();
        var client = host.Factory.CreateClient(new() { BaseAddress = new Uri("https://api.example.test") });

        var response = await client.GetAsync("/api/devices");

        Assert.NotEqual("", Header(response, "Strict-Transport-Security"));
    }

    [Fact]
    public async Task Reading_maintenance_records_without_the_key_is_limited()
    {
        await using var host = new SignedInHost(b => b.UseSetting("RateLimits:AnonymousPerMinute", "3"));
        var client = host.Anonymous();

        var answers = new List<HttpStatusCode>();
        for (var i = 0; i < 5; i++) answers.Add((await client.GetAsync("/api/maintenance")).StatusCode);

        Assert.Equal(3, answers.Count(s => s == HttpStatusCode.Unauthorized));
        Assert.Equal(2, answers.Count(s => s == HttpStatusCode.TooManyRequests));
    }

    [Fact]
    public async Task The_public_monitor_is_flood_information_and_is_not_limited()
    {
        await using var host = new SignedInHost(b => b.UseSetting("RateLimits:AnonymousPerMinute", "3"));
        var client = host.Anonymous();

        for (var i = 0; i < 8; i++)
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/public/monitor")).StatusCode);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(int.MaxValue)]
    public async Task An_unreasonable_number_of_alerts_is_brought_into_range(int count)
    {
        await using var host = new SignedInHost();

        var response = await host.Anonymous().GetAsync($"/api/alerts?count={count}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
