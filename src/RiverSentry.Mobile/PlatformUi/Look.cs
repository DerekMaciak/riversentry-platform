using RiverSentry.Mobile.Core;

namespace RiverSentry.Mobile.PlatformUi;

/// <summary>
/// The platform app's native screens in the device's light or dark setting, in the website's colours.
/// The pages are written in the released app's dark colours; each is swapped for its pair here, so
/// the store build does not change.
/// </summary>
internal static class Look
{
    public static void Theme(Page page) => Walk((IVisualTreeElement)page, Palette.Bg);

    public static void Set(BindableObject element, BindableProperty property, ThemeColour colour) =>
        element.SetAppThemeColor(property, Color.FromArgb(colour.Light), Color.FromArgb(colour.Dark));

    public static void TabBar(Shell shell)
    {
        Set(shell, Shell.BackgroundColorProperty, Palette.Bg);
        Set(shell, Shell.TabBarBackgroundColorProperty, Palette.Bg);
        Set(shell, Shell.TabBarForegroundColorProperty, Palette.Accent);
        Set(shell, Shell.TabBarTitleColorProperty, Palette.Accent);
        Set(shell, Shell.TabBarUnselectedColorProperty, Palette.Text2);
    }

    /// <param name="behind">The colour this element is drawn on, for the white text on filled controls.</param>
    private static void Walk(IVisualTreeElement element, ThemeColour behind)
    {
        if (element is VisualElement visual && Fill(visual.BackgroundColor) is { } fill)
        {
            Set(visual, VisualElement.BackgroundColorProperty, fill);
            behind = fill;
        }

        switch (element)
        {
            case Label label:
                Text(label, Label.TextColorProperty, label.TextColor, behind);
                break;
            case Button button:
                Text(button, Button.TextColorProperty, button.TextColor, behind);
                if (Line(button.BorderColor) is { } edge) Set(button, Button.BorderColorProperty, edge);
                break;
            case Picker picker:
                Text(picker, Picker.TextColorProperty, picker.TextColor, behind);
                Text(picker, Picker.TitleColorProperty, picker.TitleColor, behind);
                break;
            case Border border when border.Stroke is SolidColorBrush stroke && Line(stroke.Color) is { } line:
                border.SetAppTheme<Brush>(Border.StrokeProperty,
                    new SolidColorBrush(Color.FromArgb(line.Light)), new SolidColorBrush(Color.FromArgb(line.Dark)));
                break;
            case BoxView box when Line(box.Color) is { } rule:
                Set(box, BoxView.ColorProperty, rule);
                break;
            case ActivityIndicator spinner:
                Set(spinner, ActivityIndicator.ColorProperty, Palette.Accent);
                break;
            case RefreshView refresh:
                Set(refresh, RefreshView.RefreshColorProperty, Palette.Accent);
                break;
        }

        foreach (var child in element.GetVisualChildren()) Walk(child, behind);
    }

    private static void Text(BindableObject element, BindableProperty property, Color? written, ThemeColour behind)
    {
        var colour = Hex(written) switch
        {
            "#FFF0F6FC" => Palette.Text,
            "#FF8B949E" or "#FF6E7681" or "#FFAACCEE" => behind == Palette.Accent ? Palette.OnAccent : Palette.Text2,
            "#FF58A6FF" => Palette.Accent,
            "#FFF0C14B" => Palette.Fault,
            "#FFFF4D4F" or "#FFFF6B6B" => Palette.Alarm,
            "#FFFFFFFF" when behind == Palette.Accent => Palette.OnAccent,
            _ => null
        };
        if (colour is not null) Set(element, property, colour);
    }

    private static ThemeColour? Fill(Color? written) => Hex(written) switch
    {
        "#FF0D1117" => Palette.Bg,
        "#FF161B22" => Palette.Surface,
        "#FF21262D" => Palette.Surface2,
        "#FF2E2410" => Palette.FaultTint,
        "#FF58A6FF" or "#CC4A90D9" => Palette.Accent,
        "#FFFF4D4F" => Palette.AlarmFill,
        _ => null
    };

    private static ThemeColour? Line(Color? written) => Hex(written) switch
    {
        "#FF30363D" => Palette.Line,
        "#FFFF4D4F" => Palette.AlarmFill,
        _ => null
    };

    private static string? Hex(Color? colour) => colour?.ToArgbHex(includeAlpha: true).ToUpperInvariant();
}
