namespace RiverSentry.Api.Demo;

/// <summary>
/// Whether demo data may be used at all. Two things are needed: the setting "Demo:Enabled" (off unless someone
/// turns it on), and a place that is development. On Azure that is an App Service whose name ends in "-dev";
/// the production apps are not named so, so a copied setting does nothing there. Elsewhere it is the
/// Development or Testing environment.
/// </summary>
public sealed class DemoGate(IConfiguration configuration, IHostEnvironment environment)
{
    public const string Setting = "Demo:Enabled";
    public const string Refusal = "Demo data is only for the development system, where it has to be switched on.";

    public bool Enabled =>
        string.Equals(configuration[Setting], "true", StringComparison.OrdinalIgnoreCase)
        && IsDevelopmentSystem(configuration["WEBSITE_SITE_NAME"], environment);

    public static bool IsDevelopmentSystem(string? siteName, IHostEnvironment environment) =>
        siteName is { Length: > 0 }
            ? siteName.EndsWith("-dev", StringComparison.OrdinalIgnoreCase)
            : environment.IsDevelopment() || environment.IsEnvironment("Testing");
}
