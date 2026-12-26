using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

// Interop exceptions propagate to callers, which guard with try/catch (JSException/TaskCanceledException/InvalidOperationException).
#pragma warning disable BL0016

namespace MostaqlK.Admin.Components;

public sealed record AdminExportDownload(PlainBool Ok, PlainInt StatusCode, PlainString? Title);

public static class AdminInterop
{
    public static ValueTask<AdminExportDownload?> DownloadExportAsync(this IJSRuntime js, NonEmptyString url) =>
        js.InvokeAsync<AdminExportDownload?>("adminInterop.downloadExport", url.Value);

    public static ValueTask OpenDrawerAsync(this IJSRuntime js, ElementReference drawer, ElementReference closeButton, ElementReference menuButton) =>
        js.InvokeVoidAsync("adminInterop.openDrawer", drawer, closeButton, menuButton);

    public static ValueTask CloseDrawerAsync(this IJSRuntime js, ElementReference drawer, ElementReference menuButton) =>
        js.InvokeVoidAsync("adminInterop.closeDrawer", drawer, menuButton);

    // boundary: DotNetObjectReference is an opaque JS handle; IJSRuntime args are object?[] regardless.
    public static ValueTask InitializeDrawerAsync(this IJSRuntime js, object dotNetReference, ElementReference drawer, ElementReference closeButton, ElementReference menuButton) =>
        js.InvokeVoidAsync("adminInterop.initializeDrawer", dotNetReference, drawer, closeButton, menuButton);

    public static ValueTask DisposeDrawerAsync(this IJSRuntime js) =>
        js.InvokeVoidAsync("adminInterop.disposeDrawer");

    public static ValueTask<PlainBool> ReducedMotionAsync(this IJSRuntime js) =>
        js.InvokeAsync<PlainBool>("adminInterop.reducedMotion");

    // boundary: DotNetObjectReference is an opaque JS handle; IJSRuntime args are object?[] regardless.
    public static ValueTask InitializeConnectionStatusAsync(this IJSRuntime js, object dotNetReference) =>
        js.InvokeVoidAsync("adminInterop.initializeConnectionStatus", dotNetReference);

    public static ValueTask DisposeConnectionStatusAsync(this IJSRuntime js) =>
        js.InvokeVoidAsync("adminInterop.disposeConnectionStatus");

    public static ValueTask MarkShellReadyAsync(this IJSRuntime js) =>
        js.InvokeVoidAsync("adminInterop.markShellReady");

    public static ValueTask<PlainBool> IsDocumentVisibleAsync(this IJSRuntime js) =>
        js.InvokeAsync<PlainBool>("adminInterop.isDocumentVisible");

    public static ValueTask ReplaceUrlAsync(this IJSRuntime js, NonEmptyString url) =>
        js.InvokeVoidAsync("adminInterop.replaceUrl", url.Value);

    // boundary: DotNetObjectReference is an opaque JS handle; IJSRuntime args are object?[] regardless.
    public static ValueTask<PlainBool> ObserveChartVisibilityAsync(this IJSRuntime js, ElementReference element, object dotNetReference) =>
        js.InvokeAsync<PlainBool>("adminInterop.observeChartVisibility", element, dotNetReference);

    public static ValueTask UnobserveChartVisibilityAsync(this IJSRuntime js, ElementReference element) =>
        js.InvokeVoidAsync("adminInterop.unobserveChartVisibility", element);
}

#pragma warning restore BL0016
