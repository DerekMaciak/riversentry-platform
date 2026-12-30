namespace RiverSentry.Mobile;

public static class AppConfig
{
#if RS_DEV
    // The development build (-p:RsFlavor=Dev): the DEV environment, whatever the configuration.
    public const string WebBaseUrl = "https://riversentry-web-dev.azurewebsites.net";
    public const string ApiBaseUrl = "https://riversentry-api-dev.azurewebsites.net";
#elif DEBUG
#if ANDROID
    // Android emulator uses 10.0.2.2 to reach services running on the host machine.
    public const string WebBaseUrl = "http://10.0.2.2:5210";
    public const string ApiBaseUrl = "http://10.0.2.2:5217";
#else
    public const string WebBaseUrl = "https://localhost:7113";
    public const string ApiBaseUrl = "https://localhost:7010";
#endif
#else
    public const string WebBaseUrl = "https://riversentry-web.azurewebsites.net";
    public const string ApiBaseUrl = "https://riversentry-api.azurewebsites.net";
#endif

#if RS_PLATFORM_UI
    // Entra External ID. These ids are not secrets; the app is a public client and holds none.
#if RS_DEV
    public const string SignInAuthority = "https://riversentrydev.ciamlogin.com/0a1abd78-007e-4497-8348-fbb65917f32d";
    public const string SignInClientId = "4a16c48d-9ba5-4525-9129-c2a7b4cdfa80";
    public const string SignInApiClientId = "2d72be9d-1c0f-4d9e-86bb-d983193bb40a";
#else
    // Production has no sign-in tenant yet: the app says so.
    public const string SignInAuthority = "";
    public const string SignInClientId = "";
    public const string SignInApiClientId = "";
#endif
    /// <summary>The redirect address registered for the app; the Android intent filter uses the same.</summary>
    public const string SignInRedirectScheme = "msal" + SignInClientId;
#endif
}
