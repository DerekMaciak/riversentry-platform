using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;

namespace RiverSentry.Web.Services;

/// <summary>
/// The parts of a page (header, banner, list, map) read the same things at the same moment. Here one request
/// answers all of them: the same person asking the same live read while it is on its way, or just after, gets
/// that answer. It is kept only for a moment, is dropped whenever towers upload or anything is changed through
/// this website, and a failure is never kept, so no old state is shown as current.
/// </summary>
public sealed class ReadCache(TimeSpan? keepFor = null)
{
    /// <summary>No longer than the API itself may hold the public live answer, plus a moment.</summary>
    private readonly TimeSpan _keepFor = keepFor ?? TimeSpan.FromSeconds(3);

    private static readonly HashSet<string> Shared = new(StringComparer.OrdinalIgnoreCase)
    {
        "/api/devices", "/api/alerts", "/api/alerts/active", "/api/families", "/api/v1/towers", "/api/v1/live",
        "/api/v1/live/alarms", "/api/v1/public/live", "/api/v1/public/monitor", "/api/v1/monitor",
        // Asked by the frame around every page: tabs of one person share them, which also spares their allowance.
        // Not the bell's count: it says whether an alarm is on, and notifications are made without an upload.
        "/api/v1/me", "/api/v1/demo", "/api/v1/follow-lists/triggers", "/api/v1/areas",
        "/api/v1/towers/unregistered-alerts", "/api/v1/admin-notices"
    };

    private sealed record Answer(HttpStatusCode Status, byte[] Body, MediaTypeHeaderValue? Type);

    private sealed class Entry
    {
        public required Lazy<Task<Answer>> Read;

        /// <summary>Unset while the request is on its way. Set when it ends, whether or not anyone still waits.</summary>
        public DateTime? Until;

        /// <summary>
        /// Ended and no longer to be handed out: too old, refused, failed, or cancelled (ran out of time). A cancelled
        /// read is not "faulted"; missing that once kept one for good, and every later asker was given the failure.
        /// </summary>
        public bool Spent(DateTime now) =>
            Read.IsValueCreated && Read.Value is { IsCompleted: true } read && (!read.IsCompletedSuccessfully || Until <= now);
    }

    private ConcurrentDictionary<string, Entry> _held = new();

    /// <summary>Something changed: what was read before now answers nobody who asks from now on.</summary>
    public void Clear() => Interlocked.Exchange(ref _held, new());

    public DelegatingHandler Handler() => new Sharing(this);

    /// <summary>Set on a request that must be answered by the API now, not by what is held.</summary>
    public static readonly HttpRequestOptionsKey<bool> Fresh = new("rs-fresh");

    private static string Key(HttpRequestMessage request)
    {
        string Header(string name) =>
            request.Headers.TryGetValues(name, out var values) ? string.Join(",", values) : "";
        // The person is part of the key: nobody is given what was read for someone else.
        return string.Join('\n', request.RequestUri!.AbsoluteUri, Header("Authorization"), Header("X-Test-User"),
            Header("X-Test-Email"));
    }

    private sealed class Sharing(ReadCache cache) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method != HttpMethod.Get)
            {
                cache.Clear();
                try
                {
                    return await base.SendAsync(request, cancellationToken);
                }
                finally
                {
                    // Again: a read made while the change was being written may not show it.
                    cache.Clear();
                }
            }

            // What was held was found wanting, so it answers nobody else either.
            if (request.Options.TryGetValue(Fresh, out var fresh) && fresh) cache.Clear();

            if (!Shared.Contains(request.RequestUri!.AbsolutePath) || fresh)
                return await base.SendAsync(request, cancellationToken);

            var held = cache._held;
            var key = Key(request);
            var now = DateTime.UtcNow;
            foreach (var old in held.Where(e => e.Value.Spent(now)).ToList()) held.TryRemove(old);

            var entry = held.GetOrAdd(key, _ =>
            {
                Entry made = null!;
                made = new Entry { Read = new(() => ReadAsync(request, made)) };
                return made;
            });
            Answer answer;
            try
            {
                answer = await entry.Read.Value.WaitAsync(cancellationToken);
            }
            // Faulted or cancelled. This caller's own cancellation leaves the read on its way for the others.
            catch when (entry.Read.Value is { IsCompleted: true, IsCompletedSuccessfully: false })
            {
                held.TryRemove(new KeyValuePair<string, Entry>(key, entry));
                throw;
            }

            if (answer.Status != HttpStatusCode.OK) held.TryRemove(new KeyValuePair<string, Entry>(key, entry));

            var response = new HttpResponseMessage(answer.Status)
            {
                Content = new ByteArrayContent(answer.Body), RequestMessage = request
            };
            response.Content.Headers.ContentType = answer.Type;
            return response;
        }

        // Not cancelled by the first who asked: others may be waiting for the same answer.
        private async Task<Answer> ReadAsync(HttpRequestMessage request, Entry entry)
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            using var response = await base.SendAsync(request, limit.Token);
            var answer = new Answer(response.StatusCode, await response.Content.ReadAsByteArrayAsync(limit.Token),
                response.Content.Headers.ContentType);
            entry.Until = answer.Status == HttpStatusCode.OK ? DateTime.UtcNow + cache._keepFor : DateTime.MinValue;
            return answer;
        }
    }
}
