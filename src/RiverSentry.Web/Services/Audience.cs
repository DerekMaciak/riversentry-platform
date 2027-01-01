using RiverSentry.Help;

namespace RiverSentry.Web.Services;

/// <summary>Who the help is for on this page: worked out here on the server, and the least when in doubt.</summary>
public static class Audience
{
    public static async Task<HelpAudience> ForAsync(Session session)
    {
        if (!await session.IsSignedInAsync()) return HelpAudience.Public;
        try
        {
            return HelpAudience.From(await session.MeAsync()) is var audience && audience != HelpAudience.Public
                ? audience : HelpAudience.AnySignedIn;
        }
        catch (Exception ex) when (ex is ApiProblem or HttpRequestException)
        {
            return HelpAudience.AnySignedIn;
        }
    }
}
