using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.DesignSystem;
using MostaqlK.UI.DesignSystem.Tokens;

namespace MostaqlK.UI.PlatformConcepts;

/// <summary>
/// Mobile-OS-family implementation of <see cref="ModalPresenter"/>'s confirmation surface (see
/// <c>cross-platform-ui-conventions.md</c>'s <c>_X.{Family}.cs</c> pattern). Android, iOS, and
/// MacCatalyst share this file: it renders the prompt with the platform's own surfaces —
/// <see cref="Microsoft.Maui.Controls.Page.DisplayAlertAsync(string, string, string)"/> for the common two-button case, and a code-built modal
/// <see cref="ContentPage"/> when <see cref="ConfirmationOptions.RememberCheckBoxText"/> is set
/// (DisplayAlert has no checkbox affordance). This file itself carries no <c>#if</c> and compiles
/// unchanged on every TFM — on Windows it simply exists unused, exactly like
/// <c>_PressableEffect.Mobile.cs</c>.
/// <para>
/// Result contract mirrors <c>ModalPresenter.Windows.cs</c>: <see cref="ConfirmationResult.IsSecondary"/>
/// is true only when the user explicitly picked the secondary (destructive) button; every other
/// dismissal path — primary button, OS back gesture, swipe-down — resolves to the safe outcome.
/// </para>
/// </summary>
public static partial class ModalPresenter
{
    private static Task<ConfirmationResult> MobileShowConfirmationAsync(object? window, ConfirmationOptions options)
    {
        if (!MainThread.IsMainThread)
        {
            return MainThread.InvokeOnMainThreadAsync(() => MobileShowConfirmationAsync(window, options));
        }

        // On mobile there is no separate native window handle: the "window" callers pass is the
        // current Page (see ConfirmationBox's MobileTryGetActiveNativeWindow). Fall back to the
        // first window's page for callers that pass null.
        var page = window as Page
            ?? Application.Current?.Windows.FirstOrDefault()?.Page;

        if (page is null)
        {
            // No UI surface yet (pre-App init, backgrounded) — same safe default as Windows.
            return Task.FromResult(SafeResult());
        }

        return string.IsNullOrEmpty(options.RememberCheckBoxText)
            ? ShowAlertAsync(page, options)
            : ShowModalPageAsync(page, options);
    }

    private static ConfirmationResult SafeResult()
        => new(IsSecondary: PlainBool.False, Remember: PlainBool.False);

    /// <summary>
    /// Two-button native alert. <paramref name="options"/>' secondary (destructive) text is wired
    /// to DisplayAlert's <c>accept</c> slot on purpose: the API returns <c>true</c> only for an
    /// explicit accept tap, so <c>true</c> maps exactly onto "user explicitly chose secondary" —
    /// cancel taps and OS dismissals both return <c>false</c> (safe), matching the Windows contract.
    /// </summary>
    private static async Task<ConfirmationResult> ShowAlertAsync(Page page, ConfirmationOptions options)
    {
        try
        {
            var accepted = await page.DisplayAlertAsync(
                options.Title,
                options.Message,
                accept: options.SecondaryButtonText,
                cancel: options.PrimaryButtonText).ConfigureAwait(false);

            return new ConfirmationResult(PlainBool.From(accepted), PlainBool.False);
        }
        catch (InvalidOperationException ex)
        {
            // Page is mid-navigation/teardown — treat as the safe/non-destructive outcome.
            InteractionLogger.Fault(PlainString.From("ModalPresenter.ShowAlertAsync"), ex);
            return SafeResult();
        }
    }

    /// <summary>
    /// Full-fidelity path for prompts carrying a "remember my choice" checkbox, which
    /// <see cref="Microsoft.Maui.Controls.Page.DisplayAlertAsync(string, string, string)"/> cannot express. Builds a minimal code-only
    /// <see cref="ContentPage"/> (no XAML, so no compiled-binding surface) and pushes it modally.
    /// Android back / iOS swipe-down dismissals complete as the safe outcome via
    /// the page's <c>Disappearing</c> lifecycle event.
    /// </summary>
    private static async Task<ConfirmationResult> ShowModalPageAsync(Page host, ConfirmationOptions options)
    {
        var completion = new TaskCompletionSource<ConfirmationResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var completed = false;
        var rememberCheckBox = new CheckBox();
        ContentPage? modalPage = null;

        void Finish(bool isSecondary)
        {
            if (completed)
            {
                return;
            }

            completed = true;
            completion.TrySetResult(new ConfirmationResult(
                PlainBool.From(isSecondary),
                PlainBool.From(rememberCheckBox.IsChecked)));

            if (modalPage is not null
                && host.Navigation.ModalStack.Count > 0
                && ReferenceEquals(host.Navigation.ModalStack[^1], modalPage))
            {
                _ = PopModalSafelyAsync(host);
            }
        }

        modalPage = new ContentPage
        {
            // Arabic-first app: pin RTL explicitly, mirroring ModalPresenter.Windows.cs's
            // explicit FlowDirection fix for ContentDialog.
            FlowDirection = FlowDirection.RightToLeft,
            BackgroundColor = ThemeTokens.Get(PlainString.From("Surface")),
            Content = BuildModalContent(options, rememberCheckBox, Finish),
        };
        modalPage.SetDynamicResource(VisualElement.BackgroundColorProperty, "Surface");

        // OS-level dismiss (Android back, iOS swipe) bypasses the buttons — resolve safe.
        // Disappearing also fires when the app backgrounds, so verify the modal was actually
        // popped from ModalStack before resolving.
        modalPage.Disappearing += (_, _) =>
        {
            if (completed)
            {
                return;
            }

            MainThread.BeginInvokeOnMainThread(() =>
            {
                if (completed)
                {
                    return;
                }

                if (!host.Navigation.ModalStack.Contains(modalPage))
                {
                    completed = true;
                    completion.TrySetResult(SafeResult());
                }
            });
        };

        try
        {
            await host.Navigation.PushModalAsync(modalPage).ConfigureAwait(false);
        }
        catch (InvalidOperationException ex)
        {
            InteractionLogger.Fault(PlainString.From("ModalPresenter.ShowModalPageAsync"), ex);
            // Navigation stack not ready — degrade to the plain alert (remember choice is lost;
            // the destructive action still requires the explicit tap, which stays safe).
            return await ShowAlertAsync(host, options).ConfigureAwait(false);
        }

        return await completion.Task.ConfigureAwait(false);
    }

    private static async Task PopModalSafelyAsync(Page host)
    {
        try
        {
            await host.Navigation.PopModalAsync().ConfigureAwait(false);
        }
        catch (InvalidOperationException ex)
        {
            InteractionLogger.Fault(PlainString.From("ModalPresenter.PopModalAsync"), ex);
        }
    }

    private static View BuildModalContent(
        ConfirmationOptions options,
        CheckBox rememberCheckBox,
        Action<bool> onChoice)
    {
        var titleLabel = new Label
        {
            Text = options.Title,
            FontFamily = "TajawalBold",
            FontSize = 18,
            LineBreakMode = LineBreakMode.WordWrap,
            IsVisible = !string.IsNullOrWhiteSpace(options.Title),
        };
        titleLabel.SetDynamicResource(Label.TextColorProperty, "TextStrong");
        SemanticProperties.SetHeadingLevel(titleLabel, SemanticHeadingLevel.Level2);

        var rememberLabel = new Label
        {
            Text = options.RememberCheckBoxText,
            FontSize = 14,
            VerticalOptions = LayoutOptions.Center,
        };
        rememberLabel.SetDynamicResource(Label.TextColorProperty, "TextSecondary");

        var messageLabel = new Label
        {
            Text = options.Message,
            FontSize = 16,
            LineBreakMode = LineBreakMode.WordWrap,
        };
        messageLabel.SetDynamicResource(Label.TextColorProperty, "TextPrimary");

        var primaryButton = new Button { Text = options.PrimaryButtonText };
        var secondaryButton = new Button { Text = options.SecondaryButtonText };
        secondaryButton.SetDynamicResource(Button.BackgroundColorProperty, "Danger");
        secondaryButton.SetDynamicResource(Button.TextColorProperty, "TextOnAccent");

        primaryButton.Clicked += (_, _) => onChoice(false);
        secondaryButton.Clicked += (_, _) => onChoice(true);

        return new VerticalStackLayout
        {
            Padding = new Thickness(DesignTokens.Spacing.XL),
            Spacing = DesignTokens.Spacing.L,
            VerticalOptions = LayoutOptions.Center,
            HorizontalOptions = LayoutOptions.Center,
            Children =
            {
                titleLabel,
                messageLabel,
                new HorizontalStackLayout
                {
                    Spacing = DesignTokens.Spacing.S,
                    HorizontalOptions = LayoutOptions.Start,
                    Children = { rememberCheckBox, rememberLabel },
                },
                new HorizontalStackLayout
                {
                    Spacing = DesignTokens.Spacing.M,
                    HorizontalOptions = LayoutOptions.End,
                    Children = { primaryButton, secondaryButton },
                },
            },
        };
    }
}
