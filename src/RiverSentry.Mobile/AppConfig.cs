namespace RiverSentry.Mobile;

public static class AppConfig
{
#if DEBUG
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
}
