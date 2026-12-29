using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace RiverSentry.E2E.Tests;

/// <summary>Section 2: the Blazor Server timeouts tuned for the store app's WebView.</summary>
public class CircuitSettingsTests
{
    [Fact]
    public void SignalR_timeouts_stay_tuned_for_mobile()
    {
        // Any type in the website's assembly selects it as the entry point.
        using var web = new WebApplicationFactory<RiverSentry.Web.Components.App>();

        var options = web.Services.GetRequiredService<IOptions<HubOptions>>().Value;

        Assert.Equal(TimeSpan.FromSeconds(30), options.KeepAliveInterval);
        Assert.Equal(TimeSpan.FromMinutes(2), options.ClientTimeoutInterval);
    }
}
