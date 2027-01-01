using RiverSentry.Web.Services;

namespace RiverSentry.E2E.Tests;

/// <summary>Uploads make a page read again: one read at a time, rested after a slow one, and none forgotten.</summary>
public class ReloadPacerTests
{
    private static readonly TimeSpan Moment = TimeSpan.FromMilliseconds(20);

    [Fact]
    public async Task A_burst_is_read_once_and_a_change_during_a_read_is_read_afterwards()
    {
        var reads = 0;
        var going = new TaskCompletionSource();
        var hold = new TaskCompletionSource();
        var pacer = new ReloadPacer(async () =>
        {
            if (Interlocked.Increment(ref reads) > 1) return;
            going.SetResult();
            await hold.Task;
        }, CancellationToken.None, Moment, Moment, Moment);

        pacer.Changed();
        pacer.Changed();
        await going.Task.WaitAsync(TimeSpan.FromSeconds(5));
        pacer.Changed();
        pacer.Changed();
        await Task.Delay(200);
        Assert.Equal(1, reads);

        hold.SetResult();
        await Task.Delay(500);
        Assert.Equal(2, reads);
    }

    [Theory]
    [InlineData(100, 3000)]
    [InlineData(2000, 4000)]
    [InlineData(20000, 10000)]
    public void A_slow_read_is_followed_by_a_longer_rest_within_bounds(int took, int rest) =>
        Assert.Equal(TimeSpan.FromMilliseconds(rest), ReloadPacer.Rest(
            TimeSpan.FromMilliseconds(took), TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(10)));
}
