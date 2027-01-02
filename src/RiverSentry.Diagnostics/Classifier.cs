using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using RiverSentry.Domain.Enums;

namespace RiverSentry.Diagnostics;

/// <summary>Which errors are the same one, and how serious. A person can change the severity afterwards.</summary>
public static partial class Classifier
{
    public static string Fingerprint(string app, string exceptionType, string operation, string message, string? stack)
    {
        // Where it happened in our own code, without line numbers: a new build does not make a new issue.
        var frames = string.Join('|', (stack ?? "").Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.StartsWith("at RiverSentry.", StringComparison.Ordinal))
            .Take(3)
            .Select(l => l.Split(" in ")[0]));
        var what = frames.Length > 0 ? frames : Digits().Replace(message, "0");
        var text = string.Join('\n', app, exceptionType, operation, what);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..32].ToLowerInvariant();
    }

    public static IssueSeverity Severity(string exceptionType, string operation, string message, string? stack)
    {
        var where = operation + "\n" + (stack ?? "");
        if (Database().IsMatch(exceptionType + " " + message) || AlarmPath().IsMatch(where)
            || Unreachable().IsMatch(message))
            return IssueSeverity.Critical;
        return CommandOrSignIn().IsMatch(where + "\n" + exceptionType) ? IssueSeverity.High : IssueSeverity.Normal;
    }

    [GeneratedRegex(@"\d+")]
    private static partial Regex Digits();

    [GeneratedRegex(@"SqlException|RetryLimitExceeded|network-related|Cannot open database|database .*not (currently )?available", RegexOptions.IgnoreCase)]
    private static partial Regex Database();

    [GeneratedRegex(@"ingest|alert|alarm|NotificationEvaluator|NotificationWorker|Notifications\.Delivery|FollowDelivery|Webhook|LiveViews|LiveController|LiveUpdates|Monitor|api/v1/public|api/devices|TowerStatus|Overview|MapPage", RegexOptions.IgnoreCase)]
    private static partial Regex AlarmPath();

    [GeneratedRegex(@"service could not be reached|page could not load", RegexOptions.IgnoreCase)]
    private static partial Regex Unreachable();

    [GeneratedRegex(@"remote|tower-commands|TowerCommands|sign-?in|auth|TokenStore|OpenIdConnect|JwtBearer|AppHandOff", RegexOptions.IgnoreCase)]
    private static partial Regex CommandOrSignIn();
}
