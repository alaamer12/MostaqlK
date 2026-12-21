using CommunityToolkit.Maui.Alerts;
using CommunityToolkit.Maui.Core;
using Microsoft.Maui.Accessibility;
using Microsoft.Maui.Controls;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.DesignSystem.BrandTokens;
using MostaqlK.UI.DesignSystem.Tokens;
using MauiFont = Microsoft.Maui.Font;

namespace MostaqlK.UI.Feedback;

/// <summary>
/// Sealed implementation of <see cref="IToastService"/> backed by
/// <see cref="CommunityToolkit.Maui.Alerts.Snackbar"/>. Uses live dynamic theme/brand colors
/// and announces messages politely through <see cref="SemanticScreenReader"/>.
/// </summary>
public sealed class MobileToastService : IToastService
{
    private static readonly TimeSpan DefaultDuration = TimeSpan.FromSeconds(3.5);

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "MobileToastService_ShowAsync")]
    public async Task ShowAsync(
        string message,
        string? actionLabel = null,
        Func<Task>? onAction = null,
        TimeSpan? duration = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(message) || ct.IsCancellationRequested)
        {
            return;
        }

        try
        {
            await MainThread.InvokeOnMainThreadAsync(async () =>
            {
                var options = new SnackbarOptions
                {
                    BackgroundColor = ThemeTokens.SurfaceCard,
                    TextColor = ThemeTokens.TextPrimary,
                    ActionButtonTextColor = BrandPalette.BrandInk,
                    CornerRadius = new CornerRadius(12),
                    Font = MauiFont.OfSize("TajawalMedium", 13.5),
                    ActionButtonFont = MauiFont.OfSize("TajawalBold", 13.5),
                };

                Action? action = null;
                string actionText = string.Empty;
                if (!string.IsNullOrWhiteSpace(actionLabel) && onAction is not null)
                {
                    actionText = actionLabel;
                    action = () => _ = InvokeActionSafelyAsync(onAction);
                }

                var anchor = ResolveSnackbarAnchor();
                var snackbar = Snackbar.Make(
                    message: message,
                    action: action,
                    actionButtonText: actionText,
                    duration: duration ?? DefaultDuration,
                    visualOptions: options,
                    anchor: anchor);

                SemanticScreenReader.Default.Announce(message);
                await snackbar.Show(ct);
            });
        }
        catch (OperationCanceledException)
        {
            // Transient cancellation when callers supersede/navigate away.
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("MobileToastService.ShowAsync"), ex);
        }
    }

    private static VisualElement? ResolveSnackbarAnchor()
    {
        var page = Shell.Current?.CurrentPage
            ?? Application.Current?.Windows.FirstOrDefault()?.Page;
        if (page is NavigationPage navPage)
        {
            page = navPage.CurrentPage;
        }

        // Anchor to TabScaffold's Body (row 1) so Material Snackbars float above MobileBottomNav.
        if (page is ContentPage { Content: Grid grid } && grid.Children.Count > 1 && grid.Children[1] is VisualElement body)
        {
            return body;
        }

        return null;
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "MobileToastService_InvokeActionSafelyAsync")]
    private static async Task InvokeActionSafelyAsync(Func<Task> onAction)
    {
        try
        {
            await onAction();
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("MobileToastService.Action"), ex);
        }
    }
}
