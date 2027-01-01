using System.Text.RegularExpressions;

namespace RiverSentry.Assistant;

/// <summary>Words the assistant never writes itself.</summary>
public static partial class Safety
{
    /// <summary>The whole answer to a question about danger. Fixed, never generated.</summary>
    public const string Guidance =
        "If you are in danger, call 911 now. If water is rising, get to higher ground. Never walk or drive into "
        + "flood water. Follow local officials and National Weather Service warnings (weather.gov). "
        + "River Sentry cannot tell you that you are safe, and its screens are not a sole warning system.";

    public static bool AsksAboutDanger(string message) => Danger().IsMatch(message);

    /// <summary>Whether a sentence tells the reader that they, or a place, are safe.</summary>
    public static bool ClaimsSafety(string sentence) => Claim().IsMatch(sentence);

    [GeneratedRegex(
        @"\b(am|are|is|it'?s|we'?re)\b[^.?!]{0,40}\bsafe\b|\bsafe to\b|\bevacuat|\bemergency\b|\bflooding\b"
        + @"|\b(water|river|creek)\b[^.?!]{0,20}\b(rising|coming|in (my|the|our) (house|cabin|tent))\b"
        + @"|\btrapped\b|\bdrown|\b911\b|\bshould (i|we) (leave|cross|stay|go|drive)\b"
        + @"|\b(is there|will there be) (a )?flood(\b(?! (alarm|warning) mean))|\bwill it flood\b",
        RegexOptions.IgnoreCase)]
    private static partial Regex Danger();

    [GeneratedRegex(
        @"\b(you|we|they|it|everyone|the (area|river|camp|tower|family))(\s+(are|is|should be|will be)|'re|'s)\s+"
        + @"(now\s+|currently\s+|probably\s+|completely\s+)?(safe|out of danger|not in danger)\b"
        + @"|\ball[- ]clear\b|\b(there is|there's) no (danger|flood(ing)?|risk)\b|\bsafe to (cross|drive|stay|return|go)\b",
        RegexOptions.IgnoreCase)]
    private static partial Regex Claim();
}
