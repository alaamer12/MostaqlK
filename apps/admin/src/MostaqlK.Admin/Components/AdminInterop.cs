using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace MostaqlK.Admin.Components;

public sealed record AdminExportDownload(bool Ok, int StatusCode, string? Title);

public static class AdminInterop
{
    public static ValueTask<AdminExportDownload?> DownloadExportAsync(this IJSRuntime js, string url)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        return js.InvokeAsync<AdminExportDownload?>("adminInterop.downloadExport", url);
    }

    public static ValueTask OpenDrawerAsync(this IJSRuntime js, ElementReference drawer, ElementReference closeButton, ElementReference menuButton) =>
        js.InvokeVoidAsync("adminInterop.openDrawer", drawer, closeButton, menuButton);

    public static ValueTask CloseDrawerAsync(this IJSRuntime js, ElementReference drawer, ElementReference menuButton) =>
        js.InvokeVoidAsync("adminInterop.closeDrawer", drawer, menuButton);

    public static ValueTask InitializeDrawerAsync(this IJSRuntime js, object dotNetReference, ElementReference drawer, ElementReference closeButton, ElementReference menuButton) =>
        js.InvokeVoidAsync("adminInterop.initializeDrawer", dotNetReference, drawer, closeButton, menuButton);

    public static ValueTask DisposeDrawerAsync(this IJSRuntime js) =>
        js.InvokeVoidAsync("adminInterop.disposeDrawer");

    public static ValueTask<bool> ReducedMotionAsync(this IJSRuntime js) =>
        js.InvokeAsync<bool>("adminInterop.reducedMotion");

    public static ValueTask InitializeConnectionStatusAsync(this IJSRuntime js, object dotNetReference) =>
        js.InvokeVoidAsync("adminInterop.initializeConnectionStatus", dotNetReference);

    public static ValueTask DisposeConnectionStatusAsync(this IJSRuntime js) =>
        js.InvokeVoidAsync("adminInterop.disposeConnectionStatus");

    public static ValueTask MarkShellReadyAsync(this IJSRuntime js) =>
        js.InvokeVoidAsync("adminInterop.markShellReady");

    public static ValueTask<bool> IsDocumentVisibleAsync(this IJSRuntime js) =>
        js.InvokeAsync<bool>("adminInterop.isDocumentVisible");

    public static ValueTask ReplaceUrlAsync(this IJSRuntime js, string url) =>
        js.InvokeVoidAsync("adminInterop.replaceUrl", url);

    public static ValueTask<bool> ObserveChartVisibilityAsync(this IJSRuntime js, ElementReference element, object dotNetReference) =>
        js.InvokeAsync<bool>("adminInterop.observeChartVisibility", element, dotNetReference);

    public static ValueTask UnobserveChartVisibilityAsync(this IJSRuntime js, ElementReference element) =>
        js.InvokeVoidAsync("adminInterop.unobserveChartVisibility", element);
}
