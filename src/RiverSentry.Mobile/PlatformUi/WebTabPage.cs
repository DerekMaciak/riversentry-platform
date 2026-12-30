using RiverSentry.Mobile.Controls;

namespace RiverSentry.Mobile.PlatformUi;

/// <summary>A tab showing a page of the website, with Android's back button going back through it.</summary>
public sealed class WebTabPage : ContentPage
{
    private readonly AppWebView _view = new();

    public WebTabPage(string path)
    {
        BackgroundColor = Color.FromArgb("#0d1117");
        Shell.SetNavBarIsVisible(this, false);
        Content = _view;
        Load(path);
    }

    public void Load(string path) => _view.LoadUrl($"{AppConfig.WebBaseUrl}/{path}");

    public bool TryGoBack() => _view.TryGoBack();
}
