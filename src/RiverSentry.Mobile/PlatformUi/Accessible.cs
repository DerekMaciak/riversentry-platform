namespace RiverSentry.Mobile.PlatformUi;

/// <summary>
/// What a screen reader and a large text size need from the native screens, added to each page as it
/// appears so that the store build's pages stay as released (docs/accessibility-status.md).
/// </summary>
internal static class Accessible
{
    private const double Target = 48;

    public static void Apply(Page page)
    {
        // Large text must be able to scroll, or the warning's button can be pushed off the screen.
        if (page is Pages.StartupWarningPage { Content: Grid content } warning)
            warning.Content = new ScrollView { Content = content };

        Walk((IVisualTreeElement)page);
    }

    private static void Walk(IVisualTreeElement element)
    {
        switch (element)
        {
            // Round "buttons" drawn as a border with a sign in it.
            case Border { Content: Label { Text: "‹" or "⊙" } sign } border when border.GestureRecognizers.Count > 0:
                Describe(border, sign.Text == "‹" ? "Back" : "Centre the map on the towers");
                border.WidthRequest = border.HeightRequest = Target;
                AutomationProperties.SetExcludedWithChildren(sign, true);
                break;
            case Button { Text: "✕" } close:
                Describe(close, "Close");
                close.WidthRequest = close.HeightRequest = Target;
                break;
            case Button button:
                button.MinimumHeightRequest = Target;
                break;
            case Label label when label.GestureRecognizers.Count > 0:
                SemanticProperties.SetHint(label, "Opens outside the app");
                label.MinimumHeightRequest = Target;
                label.VerticalTextAlignment = TextAlignment.Center;
                break;
            case Label { Text: "WARNING" or "Sales" or "Support & Warranty" } heading:
                SemanticProperties.SetHeadingLevel(heading, SemanticHeadingLevel.Level1);
                break;
            case Image image when image.Source is FileImageSource { File: "logotransparent.png" }:
                Describe(image, "River Sentry");
                break;
            case Picker picker:
                SemanticProperties.SetDescription(picker, "Family shown on the map");
                picker.MinimumHeightRequest = Target;
                break;
        }

        foreach (var child in element.GetVisualChildren()) Walk(child);
    }

    private static void Describe(BindableObject element, string description) =>
        SemanticProperties.SetDescription(element, description);
}
