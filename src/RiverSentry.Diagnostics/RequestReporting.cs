using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace RiverSentry.Diagnostics;

public static class RequestReporting
{
    public static readonly TimeSpan Slow = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Gives every answer its reference, records server errors that nothing else logged and notes slow requests.
    /// Goes first in the pipeline, outside the exception handler.
    /// </summary>
    /// <param name="failed">
    /// Writes the answer for an unhandled exception, given the reference. Null leaves exceptions to the host.
    /// </param>
    public static void UseRiverSentryRequestReporting(
        this WebApplication app, Func<HttpContext, string, Task>? failed)
    {
        var queue = app.Services.GetRequiredService<ErrorQueue>();
        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("RiverSentry.Requests");

        app.Use(async (context, next) =>
        {
            var reference = ErrorReference.Current();
            context.Items[ErrorCaptureProvider.ReferenceItem] = reference;
            context.Response.OnStarting(() =>
            {
                context.Response.Headers[ErrorReference.Header] = reference;
                return Task.CompletedTask;
            });
            var started = Stopwatch.GetTimestamp();
            try
            {
                await next(context);
            }
            catch (Exception ex) when (failed is not null && !context.Response.HasStarted
                && !(ex is OperationCanceledException && context.RequestAborted.IsCancellationRequested))
            {
                logger.LogError(ex, "Unhandled exception. Reference {Reference}", reference);
                context.Response.Clear();
                context.Response.StatusCode = StatusCodes.Status500InternalServerError;
                await failed(context, reference);
            }
            finally
            {
                var route = (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? "(no route)";
                var took = Stopwatch.GetElapsedTime(started);
                // Live connections are long by design.
                if (took > Slow && !context.Request.Path.StartsWithSegments("/hubs")
                    && !context.Request.Path.StartsWithSegments("/_blazor") && !context.WebSockets.IsWebSocketRequest)
                    logger.LogWarning("Slow request: {Method} {Route} took {Milliseconds} ms. Reference {Reference}",
                        context.Request.Method, route, (long)took.TotalMilliseconds, reference);

                if (context.Response.StatusCode >= 500 && !context.Items.ContainsKey(ErrorCaptureProvider.CapturedItem))
                {
                    var now = DateTime.UtcNow;
                    queue.Add(new(queue.App, "ServerError", $"The request failed with status {context.Response.StatusCode}.",
                        null, Scrubber.Path($"{context.Request.Method} {route}"), queue.Version, reference, 1, now, now));
                }
            }
        });
    }
}
