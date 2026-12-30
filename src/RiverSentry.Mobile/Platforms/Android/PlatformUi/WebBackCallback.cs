using AndroidX.Activity;
using RiverSentry.Mobile.PlatformUi;

namespace RiverSentry.Mobile;

/// <summary>
/// Android's back button goes back through the web pages of a tab before it leaves the app.
/// (A tab's root page is not asked through OnBackButtonPressed.)
/// </summary>
internal sealed class WebBackCallback(ComponentActivity activity) : OnBackPressedCallback(true)
{
    public override void HandleOnBackPressed()
    {
        if (Shell.Current?.CurrentPage is WebTabPage page && page.TryGoBack()) return;

        // Not ours: let whatever handled back before do it.
        Enabled = false;
        activity.OnBackPressedDispatcher.OnBackPressed();
        Enabled = true;
    }
}
