namespace RiverSentry.Mobile.Core;

/// <summary>One colour of the design in both themes.</summary>
public sealed record ThemeColour(string Light, string Dark);

/// <summary>
/// The website's colours (riversentry-shared.css), for the platform app's native screens.
/// PaletteTests checks the text pairs against WCAG 2.2 AA contrast.
/// </summary>
public static class Palette
{
    public static readonly ThemeColour Bg = new("#F3F5F8", "#0D1117");
    public static readonly ThemeColour Surface = new("#FFFFFF", "#161B22");
    public static readonly ThemeColour Surface2 = new("#EAEEF2", "#21262D");
    public static readonly ThemeColour Line = new("#D0D7DE", "#30363D");
    public static readonly ThemeColour Text = new("#1F2328", "#F0F6FC");
    public static readonly ThemeColour Text2 = new("#48515C", "#B6BFCA");
    public static readonly ThemeColour Accent = new("#0A53BE", "#79C0FF");
    public static readonly ThemeColour OnAccent = new("#FFFFFF", "#04121F");
    public static readonly ThemeColour Alarm = new("#A50E15", "#FF9A94");
    public static readonly ThemeColour AlarmFill = new("#B3141D", "#C4161C");
    public static readonly ThemeColour Fault = new("#744A00", "#F0C14B");
    public static readonly ThemeColour FaultTint = new("#FFF4D1", "#2E2410");
    public static readonly ThemeColour OnFill = new("#FFFFFF", "#FFFFFF");
}
