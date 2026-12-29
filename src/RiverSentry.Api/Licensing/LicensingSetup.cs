using Microsoft.AspNetCore.DataProtection;

namespace RiverSentry.Api.Licensing;

public static class LicensingSetup
{
    /// <summary>"Webhooks:BackgroundDelivery": false only in tests, which run deliveries themselves.</summary>
    public const string BackgroundSetting = "Webhooks:BackgroundDelivery";

    public static void AddRiverSentryLicensing(this WebApplicationBuilder builder)
    {
        // The keys that encrypt webhook signing secrets. On App Service they are kept under /home,
        // which outlives restarts and deployments.
        builder.Services.AddDataProtection().SetApplicationName("RiverSentry.Api");
        builder.Services.AddScoped<LicensedViews>();
        builder.Services.AddSingleton<IHostResolver, DnsHostResolver>();
        builder.Services.AddSingleton<WebhookSignal>();
        builder.Services.AddSingleton<WebhookDispatcher>();
        builder.Services.AddHttpClient(WebhookDispatcher.ClientName)
            .ConfigurePrimaryHttpMessageHandler(services =>
                WebhookTransport.CreateHandler(services.GetRequiredService<IHostResolver>()))
            .RemoveAllLoggers(); // a customer's address may carry something private in its path
        if (builder.Configuration.GetValue(BackgroundSetting, true))
            builder.Services.AddHostedService<WebhookWorker>();
    }
}
