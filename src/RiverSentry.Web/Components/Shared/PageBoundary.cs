using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.AspNetCore.Components.Web;
using RiverSentry.Diagnostics;

namespace RiverSentry.Web.Components.Shared;

/// <summary>
/// A page that fails says so, with its reference, and the menus keep working. Going elsewhere clears it.
/// </summary>
public sealed class PageBoundary : ErrorBoundaryBase, IDisposable
{
    [Inject] private ILogger<PageBoundary> Logger { get; set; } = default!;
    [Inject] private NavigationManager Nav { get; set; } = default!;

    private string _reference = "";

    protected override void OnInitialized() => Nav.LocationChanged += OnNavigated;

    protected override Task OnErrorAsync(Exception exception)
    {
        _reference = ErrorReference.New();
        Logger.LogError(exception, "A page failed. Reference {Reference}", _reference);
        return Task.CompletedTask;
    }

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        if (CurrentException is null)
        {
            builder.AddContent(0, ChildContent);
            return;
        }

        builder.OpenElement(1, "div");
        builder.AddAttribute(2, "class", "card statebox");
        builder.AddAttribute(3, "role", "alert");
        builder.AddMarkupContent(4,
            "<h1>Something went wrong</h1><p class=\"muted\">This page could not be shown. This says nothing about alarms: towers still warn on their own.</p>");
        builder.OpenComponent<ReportHint>(5);
        builder.AddAttribute(6, nameof(ReportHint.Reference), _reference);
        builder.CloseComponent();
        builder.OpenElement(7, "button");
        builder.AddAttribute(8, "type", "button");
        builder.AddAttribute(9, "class", "btn");
        builder.AddAttribute(10, "onclick", EventCallback.Factory.Create<MouseEventArgs>(this, Recover));
        builder.AddContent(11, "Try again");
        builder.CloseElement();
        builder.CloseElement();
    }

    private void OnNavigated(object? sender, LocationChangedEventArgs e)
    {
        if (CurrentException is not null) _ = InvokeAsync(Recover);
    }

    public void Dispose() => Nav.LocationChanged -= OnNavigated;
}
