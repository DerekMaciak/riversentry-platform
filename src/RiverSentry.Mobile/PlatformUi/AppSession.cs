#if ANDROID || IOS
using Microsoft.Identity.Client;
#endif
using RiverSentry.Mobile.Core;

namespace RiverSentry.Mobile.PlatformUi;

public enum SignInOutcome { SignedIn, Cancelled, Failed, NotAvailable }

/// <summary>
/// The app's sign-in (the phone's browser, never a web view) and the website session made from it.
/// MSAL keeps the tokens in the platform's own store; nothing here is logged or written to an address.
/// </summary>
public sealed class AppSession
{
    public static AppSession Current { get; } = new();

    private const string SessionEndsKey = "web_session_ends";

    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(30) };
#if ANDROID || IOS
    private IPublicClientApplication? _client;
#endif

    /// <summary>Counts sign-ins and sign-outs, so a web view can tell that it shows an old one.</summary>
    public int Version { get; private set; }

    public event Action? Changed;

    public static bool SignInAvailable =>
#if ANDROID || IOS
        AppConfig.SignInClientId.Length > 0;
#else
        false;
#endif

    private DateTimeOffset? SessionEnds
    {
        get => Preferences.Default.Get(SessionEndsKey, 0L) is var ticks && ticks > 0
            ? new DateTimeOffset(ticks, TimeSpan.Zero) : null;
        set => Preferences.Default.Set(SessionEndsKey, value?.UtcTicks ?? 0L);
    }

    /// <summary>The web view took the code: its session lasts until then.</summary>
    public void SessionOpened(DateTimeOffset ends) => SessionEnds = ends;

#if ANDROID || IOS
    private static string[] Scopes => [$"api://{AppConfig.SignInApiClientId}/access_as_user"];

    private IPublicClientApplication Client
    {
        get
        {
            if (_client is not null) return _client;
            var builder = PublicClientApplicationBuilder.Create(AppConfig.SignInClientId)
                .WithAuthority(AppConfig.SignInAuthority)
                .WithRedirectUri($"{AppConfig.SignInRedirectScheme}://auth");
#if ANDROID
            builder = builder.WithParentActivityOrWindow(() => Platform.CurrentActivity);
#else
            builder = builder.WithIosKeychainSecurityGroup(AppInfo.Current.PackageName);
#endif
            return _client = builder.Build();
        }
    }
#endif

    public async Task<SignInOutcome> SignInAsync(bool createAccount)
    {
#if ANDROID || IOS
        if (!SignInAvailable) return SignInOutcome.NotAvailable;
        try
        {
            if (createAccount || await SilentTokenAsync() is null)
            {
                await Client.AcquireTokenInteractive(Scopes)
                    .WithUseEmbeddedWebView(false)
                    .WithPrompt(createAccount ? Prompt.Create : Prompt.SelectAccount)
                    .ExecuteAsync();
            }
        }
        catch (MsalClientException ex) when (ex.ErrorCode == MsalError.AuthenticationCanceledError)
        {
            return SignInOutcome.Cancelled;
        }
        // Anything, including Android's WebException: said to the person, never a crash.
        catch (Exception)
        {
            return SignInOutcome.Failed;
        }

        // Every web view asks for a new session, this one first.
        SessionEnds = null;
        Raise();
        return SignInOutcome.SignedIn;
#else
        await Task.CompletedTask;
        return SignInOutcome.NotAvailable;
#endif
    }

    public async Task SignOutAsync()
    {
        SessionEnds = null;
#if ANDROID || IOS
        if (!SignInAvailable) return;
        var accounts = (await Client.GetAccountsAsync()).ToList();
        if (accounts.Count == 0) return; // nothing changed, so nothing is reloaded
        foreach (var account in accounts) await Client.RemoveAsync(account);
        Raise();
#else
        await Task.CompletedTask;
#endif
    }

    /// <summary>A code for the next web view load, when it needs one. Null: load the page as it is.</summary>
    public async Task<HandOffCode?> HandOffIfNeededAsync(CancellationToken ct)
    {
#if ANDROID || IOS
        if (!SignInAvailable) return null;
        try
        {
            var signedIn = (await Client.GetAccountsAsync()).Any();
            if (!WebSessionRule.NeedsHandOff(signedIn, SessionEnds, DateTimeOffset.UtcNow)) return null;
            if (await SilentTokenAsync() is not { } token) return null;
            return await HandOffClient.RequestAsync(_http, AppConfig.WebBaseUrl, token, ct);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return null;
        }
#else
        await Task.CompletedTask;
        return null;
#endif
    }

    /// <summary>Whether a web view opened now would be given a new session.</summary>
    public async Task<bool> NeedsHandOffAsync()
    {
#if ANDROID || IOS
        if (!SignInAvailable) return false;
        var signedIn = (await Client.GetAccountsAsync()).Any();
        return WebSessionRule.NeedsHandOff(signedIn, SessionEnds, DateTimeOffset.UtcNow);
#else
        await Task.CompletedTask;
        return false;
#endif
    }

#if ANDROID || IOS
    private async Task<string?> SilentTokenAsync()
    {
        var account = (await Client.GetAccountsAsync()).FirstOrDefault();
        if (account is null) return null;
        try
        {
            return (await Client.AcquireTokenSilent(Scopes, account).ExecuteAsync()).AccessToken;
        }
        catch (MsalUiRequiredException)
        {
            return null; // the sign-in has ended; the website offers to sign in again
        }
        catch (Exception)
        {
            return null; // no connection: the page opens signed out and says what it cannot reach
        }
    }
#endif

    private void Raise()
    {
        Version++;
        MainThread.BeginInvokeOnMainThread(() => Changed?.Invoke());
    }

    /// <summary>The app came back to the front.</summary>
    public event Action? Resumed;

    public void Resume() => Resumed?.Invoke();
}
