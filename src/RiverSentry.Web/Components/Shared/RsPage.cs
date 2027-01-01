using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Components;
using RiverSentry.Diagnostics;
using Microsoft.JSInterop;
using RiverSentry.Web.Services;

namespace RiverSentry.Web.Components.Shared;

public enum LoadPhase { Loading, Ready, Failed, SignIn, Refused, NotFound }

/// <summary>
/// Every page: loading, failure and refusal are said as such, a failed refresh is shown as not updating,
/// and nothing is counted or summarised before it has been read.
/// </summary>
public abstract class RsPage : ComponentBase, IDisposable
{
    [Inject] protected Session Session { get; set; } = default!;
    [Inject] protected PlatformApi Api { get; set; } = default!;
    [Inject] protected ShellState Shell { get; set; } = default!;
    [Inject] protected ClientClock Clock { get; set; } = default!;
    [Inject] protected PageInfo Info { get; set; } = default!;
    [Inject] protected NavigationManager Nav { get; set; } = default!;
    [Inject] protected IJSRuntime JS { get; set; } = default!;
    [Inject] private LiveUpdates Updates { get; set; } = default!;
    [Inject] private LastFailure Failure { get; set; } = default!;
    [Inject] private ILoggerFactory Loggers { get; set; } = default!;

    protected LoadPhase Phase { get; private set; } = LoadPhase.Loading;

    /// <summary>The last refresh failed: what is on screen is from <see cref="LoadedAt"/>.</summary>
    protected bool Stale { get; private set; }

    protected DateTime? LoadedAt { get; private set; }

    private readonly CancellationTokenSource _closed = new();
    private readonly SemaphoreSlim _loading = new(1, 1);
    private string? _key;

    protected bool Saving { get; private set; }
    protected string? ActionError { get; set; }
    protected string? ActionDone { get; set; }

    /// <summary>A change. It is reported as done only after the API has said so.</summary>
    protected async Task<bool> ActAsync(Func<Task> change, string done)
    {
        if (Saving) return false;
        Saving = true;
        ActionError = ActionDone = null;
        try
        {
            await change();
            ActionDone = done;
            await ReloadAsync();
            return true;
        }
        catch (ApiProblem problem)
        {
            ActionError = problem.Message;
            return false;
        }
        finally
        {
            Saving = false;
        }
    }

    protected abstract string Title { get; }
    protected virtual bool RequiresSignIn => false;
    protected virtual TimeSpan? RefreshEvery => null;

    /// <summary>Read again as soon as towers upload something.</summary>
    protected virtual bool Live => false;

    private const int LiveGapMilliseconds = 3000; // uploads come in bursts
    private bool _listening;
    private int _pending;

    private void OnTowersChanged()
    {
        if (Interlocked.Exchange(ref _pending, 1) == 1) return;
        _ = ReadSoonAsync();
    }

    private async Task ReadSoonAsync()
    {
        try
        {
            await Task.Delay(LiveGapMilliseconds / 3, _closed.Token);
            await InvokeAsync(async () =>
            {
                Interlocked.Exchange(ref _pending, 0);
                if (Phase is LoadPhase.Ready or LoadPhase.Failed) await ReloadAsync();
                StateHasChanged();
            });
            await Task.Delay(LiveGapMilliseconds, _closed.Token);
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
        {
        }
    }

    /// <summary>What the page is showing; a change loads it again from the start.</summary>
    protected virtual string Key => "";

    protected abstract Task LoadAsync();

    protected override async Task OnParametersSetAsync()
    {
        if (_key == Key) return;
        var first = _key is null;
        _key = Key;
        Phase = LoadPhase.Loading;
        LoadedAt = null;
        Stale = false;
        Tell();
        await ReloadAsync();
        if (first && RefreshEvery is { } every) _ = RepeatAsync(every);
        // Not while prerendering: that copy of the page is never refreshed.
        if (first && Live && !_listening && RendererInfo.IsInteractive)
        {
            Updates.Changed += OnTowersChanged;
            _listening = true;
        }
    }

    protected async Task ReloadAsync()
    {
        await _loading.WaitAsync();
        try
        {
            if (RequiresSignIn && !await Session.IsSignedInAsync())
            {
                Phase = LoadPhase.SignIn;
                return;
            }

            await LoadAsync();
            if (Phase != LoadPhase.NotFound || LoadedAt is not null) Phase = LoadPhase.Ready;
            LoadedAt = DateTime.UtcNow;
            Stale = false;
            Failure.Reference = null;
        }
        catch (ApiProblem problem) when (problem.Status == HttpStatusCode.Unauthorized) { Phase = LoadPhase.SignIn; }
        catch (ApiProblem problem) when (problem.Status == HttpStatusCode.Forbidden) { Phase = LoadPhase.Refused; }
        catch (ApiProblem problem) when (problem.Status == HttpStatusCode.NotFound) { Phase = LoadPhase.NotFound; }
        catch (Exception ex) when (ex is ApiProblem or HttpRequestException or TaskCanceledException or JsonException)
        {
            if (ex is HttpRequestException { StatusCode: HttpStatusCode.NotFound }) Phase = LoadPhase.NotFound;
            else
            {
                if (LoadedAt is null) Phase = LoadPhase.Failed;
                else Stale = true;
                Failure.Reference = Reported(ex);
            }
        }
        finally
        {
            _loading.Release();
            Tell();
        }
    }

    // The API's own errors arrive with their reference; what failed on the way is recorded here under a new one.
    private string Reported(Exception ex)
    {
        if (ex is ApiProblem { Reference: { } held }) return held;
        var reference = ErrorReference.New();
        Loggers.CreateLogger(GetType()).LogError(ex, "The page could not load. Reference {Reference}", reference);
        return reference;
    }

    /// <summary>Called from <see cref="LoadAsync"/> when what was asked for does not exist for this person.</summary>
    protected static ApiProblem Missing() => new(HttpStatusCode.NotFound, "Not found.");

    protected static ApiProblem Refused() => new(HttpStatusCode.Forbidden, "You do not have access to this.");

    private void Tell()
    {
        var updated = Phase == LoadPhase.Failed ? "No data"
            : LoadedAt is not { } at || Phase != LoadPhase.Ready ? ""
            : (Stale ? "Not updating since " : "Updated ") + Clock.Time(at);
        Info.Set(Title, updated, Stale || Phase == LoadPhase.Failed);
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender || Clock.IsKnown) return;
        await Clock.LearnAsync(JS);
        Tell();
        StateHasChanged();
    }

    private async Task RepeatAsync(TimeSpan every)
    {
        using var timer = new PeriodicTimer(every);
        try
        {
            while (await timer.WaitForNextTickAsync(_closed.Token))
                await InvokeAsync(async () =>
                {
                    if (Phase is LoadPhase.Ready or LoadPhase.Failed) await ReloadAsync();
                    StateHasChanged();
                });
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
        {
        }
    }

    public virtual void Dispose()
    {
        if (_listening) Updates.Changed -= OnTowersChanged;
        _closed.Cancel();
        GC.SuppressFinalize(this);
    }
}
