using Microsoft.Maui.Controls;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.PlatformComponents;

namespace MostaqlK.UI.PlatformConcepts;

/// <summary>
/// Action list surface. Structurally different per platform:
/// an action sheet on mobile vs a context menu / flyout on desktop.
/// </summary>
public static class ActionMenu
{
    public static readonly Func<View>? Current = PlatformSelect.For<Func<View>>(
        android: CreateMobileActionMenu,
        ios: CreateMobileActionMenu,
        windows: CreateContextMenu,
        macCatalyst: CreateContextMenu);

    /// <summary>
    /// Displays an action selection menu for the current platform.
    /// </summary>
    public static async Task<PlainString?> ShowAsync(
        Page page,
        PlainString title,
        PlainString cancel,
        PlainString? destruction,
        params PlainString[] buttons)
    {
        // boundary: MAUI DisplayActionSheetAsync takes raw strings; typed values unwrap here.
        var result = await page.DisplayActionSheetAsync(title.Value, cancel.Value, destruction?.Value, buttons.Select(static b => b.Value).ToArray()).ConfigureAwait(false);
        return result is null ? (PlainString?)null : PlainString.From(result);
    }

    private static View CreateContextMenu()
    {
        return new ContentView();
    }

    private static View CreateMobileActionMenu()
    {
        return new ContentView();
    }
}
