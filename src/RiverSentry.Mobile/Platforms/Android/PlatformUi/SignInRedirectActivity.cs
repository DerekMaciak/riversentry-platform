#if RS_DEV
using Android.App;
using Android.Content;
using Microsoft.Identity.Client;

namespace RiverSentry.Mobile;

/// <summary>Receives the browser's return from Microsoft sign-in.</summary>
[Activity(Exported = true)]
[IntentFilter([Intent.ActionView],
    Categories = [Intent.CategoryBrowsable, Intent.CategoryDefault],
    DataScheme = AppConfig.SignInRedirectScheme, DataHost = "auth")]
public class SignInRedirectActivity : BrowserTabActivity;
#endif
