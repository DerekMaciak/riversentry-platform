using RiverSentry.Mobile.Core;
using RiverSentry.Mobile.PlatformUi;

namespace RiverSentry.Mobile.Controls;

/// <summary>
/// The platform app's web view: waits for a server that is starting, signs the page in from the app's
/// own sign-in, keeps sign-in pages and other websites out of the web view.
/// </summary>
public partial class AppWebView
{
    private static readonly HttpClient Probe = new() { Timeout = TimeSpan.FromSeconds(20) };

    private CancellationTokenSource? _starting;
    private DateTimeOffset? _handingOff;
    private bool _cancelled;
    private bool _wired;
    private int _sessionVersion;

    /// <summary>Back through the pages seen in this view; false when there is none.</summary>
    public bool TryGoBack()
    {
#if ANDROID
        // CanGoBack says no to pages the website added itself (history.pushState), so ask the list.
        if (webView.Handler?.PlatformView is not Android.Webkit.WebView view) return false;
        var history = view.CopyBackForwardList();
        var previous = history.CurrentIndex > 0 ? history.GetItemAtIndex(history.CurrentIndex - 1)?.Url : null;
        if (previous?.StartsWith("http", StringComparison.OrdinalIgnoreCase) != true) return false;
        view.GoBackOrForward(-1);
        return true;
#else
        if (!webView.CanGoBack) return false;
        webView.GoBack();
        return true;
#endif
    }

    private void PlatformLoad(string url)
    {
        var uri = new Uri(url);
        _sourceUrl = AppPages.Url(AppConfig.WebBaseUrl, uri.PathAndQuery + uri.Fragment);
        if (!_wired)
        {
            _wired = true;
#if RS_DEV
            devStrip.IsVisible = true;
#endif
            Loaded += (_, _) =>
            {
                AppSession.Current.Changed += OnSessionChanged;
                AppSession.Current.Resumed += OnResumed;
                if (Application.Current is { } app) app.RequestedThemeChanged += OnThemeChanged;
                if (_sessionVersion != AppSession.Current.Version) _ = StartAsync(_sourceUrl);
            };
            Unloaded += (_, _) =>
            {
                AppSession.Current.Changed -= OnSessionChanged;
                AppSession.Current.Resumed -= OnResumed;
                if (Application.Current is { } app) app.RequestedThemeChanged -= OnThemeChanged;
            };
        }

        _ = StartAsync(_sourceUrl);
    }

    private void OnThemeChanged(object? sender, AppThemeChangedEventArgs e) => _ = ThemePageAsync();

    // The website is always dark inside an app (the released app relies on that), so this app tells
    // its own pages to follow the device.
    private async Task ThemePageAsync()
    {
        var theme = Application.Current?.RequestedTheme == AppTheme.Light ? "light" : "dark";
        try
        {
            await webView.EvaluateJavaScriptAsync($"document.documentElement.dataset.theme='{theme}'");
        }
        catch (Exception)
        {
            // The page stays in the dark theme, which is readable.
        }
    }

    private void OnSessionChanged() => _ = StartAsync(_sourceUrl!);

    private async void OnResumed()
    {
        if (await AppSession.Current.NeedsHandOffAsync()) await StartAsync(_sourceUrl!);
    }

    private async Task StartAsync(string url)
    {
        _starting?.Cancel();
        var cancel = _starting = new CancellationTokenSource();
        var ct = cancel.Token;
        _sessionVersion = AppSession.Current.Version;
        _handingOff = null;

        loadingOverlay.IsVisible = true;
        errorOverlay.IsVisible = false;

        try
        {
            if (!await WaitForServerAsync(ct)) return;

            var code = await AppSession.Current.HandOffIfNeededAsync(ct);
            if (ct.IsCancellationRequested) return;

            loadingLabel.Text = "Loading…";
            if (code is not null && TryLoadWithHeader(HandOffClient.OpenUrl(AppConfig.WebBaseUrl, new Uri(url).PathAndQuery),
                    HandOffClient.CodeHeader, code.Code))
                _handingOff = code.SessionEnds;
            else
                webView.Source = new UrlWebViewSource { Url = url }; // a new object: loads even if unchanged
        }
        catch (OperationCanceledException)
        {
        }
    }

    // Loading is not shown as anything else: a dev server can take minutes to start.
    private async Task<bool> WaitForServerAsync(CancellationToken ct)
    {
        var began = DateTime.UtcNow;
        while (!ct.IsCancellationRequested)
        {
            var online = Connectivity.Current.NetworkAccess == NetworkAccess.Internet;
            loadingLabel.Text = ServerWait.Message(online, DateTime.UtcNow - began);
            if (online)
            {
                try
                {
                    var attempt = Probe.GetAsync($"{AppConfig.WebBaseUrl}/health", ct);
                    while (!attempt.IsCompleted)
                    {
                        await Task.WhenAny(attempt, Task.Delay(TimeSpan.FromSeconds(1), ct));
                        loadingLabel.Text = ServerWait.Message(true, DateTime.UtcNow - began);
                    }

                    using var response = await attempt;
                    if (response.IsSuccessStatusCode) return true;
                }
                // Any failure means "not yet": Android also throws WebException.
                catch (Exception) when (!ct.IsCancellationRequested)
                {
                }
            }

            await Task.Delay(ServerWait.RetryEvery, ct);
        }

        return false;
    }

    private bool TryLoadWithHeader(string url, string name, string value)
    {
#if ANDROID
        if (webView.Handler?.PlatformView is not global::Android.Webkit.WebView view) return false;
        view.LoadUrl(url, new Dictionary<string, string> { [name] = value });
        return true;
#elif IOS
        if (webView.Handler?.PlatformView is not WebKit.WKWebView view) return false;
        var request = new Foundation.NSMutableUrlRequest(new Foundation.NSUrl(url));
        request.Headers = Foundation.NSDictionary.FromObjectAndKey(
            new Foundation.NSString(value), new Foundation.NSString(name));
        view.LoadRequest(request);
        return true;
#else
        return false;
#endif
    }

    private void PlatformNavigating(WebNavigatingEventArgs e)
    {
        var target = Core.Navigating.Decide(e.Url, AppConfig.WebBaseUrl, InterceptDeviceDetail);
        _cancelled = target.Kind != NavigationKind.Load;
        e.Cancel = _cancelled;

        switch (target.Kind)
        {
            case NavigationKind.Bridge:
                _ = PlatformBridgeAsync(e.Url);
                break;
            case NavigationKind.Tower:
                OpenDeviceDetail(target.TowerId);
                break;
            case NavigationKind.SignIn:
                _ = SignInAsync(createAccount: false);
                break;
            case NavigationKind.Outside:
                _ = Launcher.Default.TryOpenAsync(e.Url);
                break;
            default:
                if (!e.Url.Equals(_sourceUrl, StringComparison.OrdinalIgnoreCase))
                    loadingOverlay.IsVisible = true;
                break;
        }
    }

    private async void PlatformNavigated(WebNavigatedEventArgs e)
    {
        // Before the page is uncovered, so it is not seen changing colour.
        if (e.Result == WebNavigationResult.Success) await ThemePageAsync();

        IsRefreshing = false;
        // A navigation the app took over is not a failure of the page that is showing.
        if (_cancelled && e.Result != WebNavigationResult.Success)
        {
            _cancelled = false;
            return;
        }

        loadingOverlay.IsVisible = false;
        errorOverlay.IsVisible = e.Result != WebNavigationResult.Success;
        if (errorOverlay.IsVisible)
            errorLabel.Text = e.Result == WebNavigationResult.Timeout ? "Connection timed out" : "Unable to connect";
        else if (_handingOff is { } ends)
            AppSession.Current.SessionOpened(ends);
        _handingOff = null;
    }

    private async Task PlatformBridgeAsync(string url)
    {
        if (BridgeCall.Parse(url) is not { } call) return;
        switch (call.Action)
        {
            case "signin":
            case "signup":
                await SignInAsync(createAccount: call.Action == "signup");
                break;
            case "signout":
                await AppSession.Current.SignOutAsync();
                break;
            case "about":
                await Shell.Current.GoToAsync("about");
                break;
            case "tab":
                await CloseCurrentModal();
                (Shell.Current as AppShell)?.ShowTab(call.Argument,
                    call.Query.GetValueOrDefault("family"),
                    Guid.TryParse(call.Query.GetValueOrDefault("deviceId"), out var id) ? id : null);
                break;
            default:
                HandleBridgeCall(url); // close, device and notification are as in the released app
                break;
        }
    }

    private static async Task SignInAsync(bool createAccount)
    {
        var outcome = await AppSession.Current.SignInAsync(createAccount);
        var message = outcome switch
        {
            SignInOutcome.NotAvailable => "Signing in is not set up in this build of the app.",
            SignInOutcome.Failed => "Sign-in did not finish. Check your connection and try again.",
            _ => null
        };
        if (message is not null && Application.Current?.Windows.FirstOrDefault()?.Page is { } page)
            await page.DisplayAlertAsync("Sign in", message, "OK");
    }
}
