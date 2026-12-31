using Android.App;
using Android.Content.Res;
using AndroidX.Core.View;
using RiverSentry.Mobile.Core;

namespace RiverSentry.Mobile;

/// <summary>The status and navigation bars in the device's light or dark setting.</summary>
internal static class SystemBars
{
    public static void Theme(Activity activity, Configuration? configuration)
    {
        if (activity.Window is not { } window || configuration is null) return;
        var light = (configuration.UiMode & UiMode.NightMask) != UiMode.NightYes;
        var colour = Android.Graphics.Color.ParseColor(light ? Palette.Bg.Light : Palette.Bg.Dark);
#pragma warning disable CA1422 // Ignored from Android 15, where the page's own colour shows behind the bars.
        window.SetStatusBarColor(colour);
        window.SetNavigationBarColor(colour);
#pragma warning restore CA1422
        var bars = WindowCompat.GetInsetsController(window, window.DecorView);
        if (bars is null) return;
        bars.AppearanceLightStatusBars = light;
        bars.AppearanceLightNavigationBars = light;
    }
}
