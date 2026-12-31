using System.Globalization;
using RiverSentry.Mobile.Core;

namespace RiverSentry.Mobile.Tests;

/// <summary>WCAG 2.2 SC 1.4.3: text is at least 4.5 to 1 against what it is drawn on, in both themes.</summary>
public class PaletteTests
{
    public static TheoryData<string, string> TextPairs()
    {
        var data = new TheoryData<string, string>();
        void Add(ThemeColour text, ThemeColour behind)
        {
            data.Add(text.Light, behind.Light);
            data.Add(text.Dark, behind.Dark);
        }

        foreach (var behind in new[] { Palette.Bg, Palette.Surface, Palette.Surface2 })
        {
            Add(Palette.Text, behind);
            Add(Palette.Text2, behind);
            Add(Palette.Accent, behind);
            Add(Palette.Alarm, behind);
        }
        Add(Palette.OnAccent, Palette.Accent);
        Add(Palette.OnFill, Palette.AlarmFill);
        Add(Palette.Fault, Palette.FaultTint);
        return data;
    }

    [Theory]
    [MemberData(nameof(TextPairs))]
    public void Text_has_enough_contrast(string text, string behind)
    {
        var (a, b) = (Luminance(text), Luminance(behind));
        var ratio = (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
        Assert.True(ratio >= 4.5, $"{text} on {behind} is {ratio:F2} to 1");
    }

    private static double Luminance(string hex)
    {
        double Channel(int at)
        {
            var value = int.Parse(hex.AsSpan(at, 2), NumberStyles.HexNumber) / 255.0;
            return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(1) + 0.7152 * Channel(3) + 0.0722 * Channel(5);
    }
}
