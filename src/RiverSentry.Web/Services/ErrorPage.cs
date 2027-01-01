namespace RiverSentry.Web.Services;

/// <summary>The answer when a page could not be served at all: plain, and with nothing that can fail.</summary>
public static class ErrorPage
{
    public static Task WriteAsync(HttpContext context, string reference)
    {
        context.Response.ContentType = "text/html; charset=utf-8";
        context.Response.Headers.CacheControl = "no-store";
        // The reference is ours: letters and digits only.
        return context.Response.WriteAsync($"""
            <!DOCTYPE html>
            <html lang="en">
            <head><meta charset="utf-8" /><meta name="viewport" content="width=device-width, initial-scale=1" />
            <title>Error - River Sentry</title></head>
            <body>
            <main>
            <h1>Something went wrong</h1>
            <p>This page could not be shown. This says nothing about alarms: towers still warn on their own.</p>
            <p>If there is flooding, move to high ground and call 911.</p>
            <p>Reference {reference}</p>
            <p><a href="/">Go to the overview</a></p>
            </main>
            </body>
            </html>
            """);
    }
}
