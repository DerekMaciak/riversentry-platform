using System.Diagnostics;

namespace RiverSentry.Web.Services;

/// <summary>
/// Reads a page again when towers have uploaded, one read at a time. The slower the last read was, the longer the
/// rest before the next (within bounds): in a flood the database is busiest just when every page wants it, and
/// reading back to back made each read slower still. A change that arrives meanwhile is never dropped.
/// </summary>
public sealed class ReloadPacer(
    Func<Task> read, CancellationToken closed, TimeSpan? gather = null, TimeSpan? least = null, TimeSpan? most = null)
{
    private readonly TimeSpan _gather = gather ?? TimeSpan.FromSeconds(1); // uploads come in bursts
    private readonly TimeSpan _least = least ?? TimeSpan.FromSeconds(3);
    private readonly TimeSpan _most = most ?? TimeSpan.FromSeconds(10);
    private int _busy;
    private volatile bool _changed;

    public void Changed()
    {
        _changed = true;
        if (Interlocked.Exchange(ref _busy, 1) == 0) _ = RunAsync();
    }

    /// <summary>Twice as long as the read took, so that a slow service is not asked without pause.</summary>
    public static TimeSpan Rest(TimeSpan took, TimeSpan least, TimeSpan most) =>
        took * 2 < least ? least : took * 2 > most ? most : took * 2;

    private async Task RunAsync()
    {
        try
        {
            do
            {
                await Task.Delay(_gather, closed);
                _changed = false;
                var clock = Stopwatch.StartNew();
                await read();
                await Task.Delay(Rest(clock.Elapsed, _least, _most), closed);
            } while (_changed);
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
        {
        }
        finally
        {
            Interlocked.Exchange(ref _busy, 0);
        }

        // One that came between the last look and letting go.
        if (_changed && !closed.IsCancellationRequested) Changed();
    }
}
