using System.Net;
using RiverSentry.Web.Services;

namespace RiverSentry.E2E.Tests;

/// <summary>Parts of a page share one request; nothing old, failed or another person's is handed out.</summary>
public class ReadCacheTests
{
    private sealed class Api : HttpMessageHandler
    {
        public int Calls;
        public HttpStatusCode Status = HttpStatusCode.OK;
        public TaskCompletionSource? Hold;
        public bool GiveUp;

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var number = Interlocked.Increment(ref Calls);
            if (Hold is { } held) await held.Task;
            if (GiveUp) throw new TaskCanceledException();
            return new HttpResponseMessage(Status) { Content = new StringContent($"answer {number}") };
        }
    }

    private static HttpClient Client(ReadCache cache, Api api)
    {
        var handler = cache.Handler();
        handler.InnerHandler = api;
        return new HttpClient(handler) { BaseAddress = new Uri("http://api.test") };
    }

    private static async Task<string> ReadAsync(HttpClient client, string path, string? person = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (person is not null) request.Headers.Add("Authorization", $"Bearer {person}");
        using var response = await client.SendAsync(request);
        return await response.Content.ReadAsStringAsync();
    }

    [Fact]
    public async Task The_same_read_at_the_same_moment_is_asked_once()
    {
        var api = new Api { Hold = new TaskCompletionSource() };
        var client = Client(new ReadCache(), api);

        var first = ReadAsync(client, "api/v1/live", "ann");
        var second = ReadAsync(client, "api/v1/live", "ann");
        api.Hold.SetResult();

        Assert.Equal("answer 1", await first);
        Assert.Equal("answer 1", await second);
        Assert.Equal("answer 1", await ReadAsync(client, "api/v1/live", "ann"));
        Assert.Equal(1, api.Calls);
    }

    [Fact]
    public async Task Nobody_is_given_what_was_read_for_someone_else()
    {
        var api = new Api();
        var client = Client(new ReadCache(), api);

        await ReadAsync(client, "api/v1/towers", "ann");
        Assert.Equal("answer 2", await ReadAsync(client, "api/v1/towers", "ben"));
        Assert.Equal("answer 3", await ReadAsync(client, "api/v1/towers"));
    }

    [Fact]
    public async Task An_upload_or_a_change_drops_what_was_read_even_while_it_is_on_its_way()
    {
        var api = new Api { Hold = new TaskCompletionSource() };
        var cache = new ReadCache();
        var client = Client(cache, api);

        var before = ReadAsync(client, "api/v1/live");
        cache.Clear();
        var after = ReadAsync(client, "api/v1/live");
        api.Hold.SetResult();
        Assert.Equal("answer 1", await before);
        Assert.Equal("answer 2", await after);

        using (await client.PostAsync("api/v1/follows", null)) { }
        Assert.Equal("answer 4", await ReadAsync(client, "api/v1/live"));
    }

    /// <summary>A shared read that ran out of time is cancelled, not faulted, and was once kept for good.</summary>
    [Fact]
    public async Task A_read_that_ran_out_of_time_is_not_kept()
    {
        var api = new Api { GiveUp = true };
        var client = Client(new ReadCache(), api);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ReadAsync(client, "api/v1/me", "ann"));
        api.GiveUp = false;
        Assert.Equal("answer 2", await ReadAsync(client, "api/v1/me", "ann"));
    }

    [Fact]
    public async Task An_answer_nobody_waited_for_still_grows_old()
    {
        var api = new Api { Hold = new TaskCompletionSource() };
        var client = Client(new ReadCache(TimeSpan.FromMilliseconds(50)), api);

        using var gone = new CancellationTokenSource();
        var left = client.GetAsync("api/v1/live", gone.Token);
        gone.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => left);
        api.Hold.SetResult();

        await Task.Delay(200);
        Assert.Equal("answer 2", await ReadAsync(client, "api/v1/live"));
    }

    [Fact]
    public async Task A_failure_is_not_kept_and_an_answer_is_not_kept_for_long()
    {
        var api = new Api { Status = HttpStatusCode.ServiceUnavailable };
        var client = Client(new ReadCache(TimeSpan.FromMilliseconds(50)), api);

        await ReadAsync(client, "api/devices");
        api.Status = HttpStatusCode.OK;
        Assert.Equal("answer 2", await ReadAsync(client, "api/devices"));

        await Task.Delay(200);
        Assert.Equal("answer 3", await ReadAsync(client, "api/devices"));
    }

    [Fact]
    public async Task A_read_that_asks_for_now_goes_to_the_api_and_drops_what_was_held()
    {
        var api = new Api();
        var client = Client(new ReadCache(), api);
        await ReadAsync(client, "api/v1/towers", "ann");

        using var request = new HttpRequestMessage(HttpMethod.Get, "api/v1/towers");
        request.Options.Set(ReadCache.Fresh, true);
        request.Headers.Add("Authorization", "Bearer ann");
        using var now = await client.SendAsync(request);

        Assert.Equal("answer 2", await now.Content.ReadAsStringAsync());
        Assert.Equal("answer 3", await ReadAsync(client, "api/v1/towers", "ann"));
    }

    [Fact]
    public async Task Other_reads_are_always_asked()
    {
        var api = new Api();
        var client = Client(new ReadCache(), api);

        await ReadAsync(client, "api/v1/follows", "ann");
        await ReadAsync(client, "api/v1/follows", "ann");
        Assert.Equal(2, api.Calls);
    }
}
