using Microsoft.Maui.Controls;
using MostaqlK.UI.DesignSystem;

namespace MostaqlK.UI.PlatformComponents;

/// <summary>
/// Semantic visual variants for <see cref="AppButton"/> and <see cref="AppActionButton"/>.
/// Colors resolve exclusively via <c>SetDynamicResource</c> against theme and brand tokens.
/// </summary>
public enum AppButtonVariant
{
    Primary,
    Secondary,
    Ghost,
    Danger,
    Icon,
}

/// <summary>
/// Shared, platform-neutral button. Looks and behaves the same on every target — only native
/// handler mapping / padding / corner-radius / ripple tweaks differ per OS (see
/// <c>AppButton.Windows.cs</c>, <c>AppButton.Android.cs</c>, and <c>AppButton.iOS.cs</c>).
/// </summary>
/// <remarks>
/// Variant resources are applied when <see cref="Variant"/> is explicitly set (or via
/// <see cref="ApplyVariant"/>), so legacy Desktop call sites relying on explicit
/// <c>Style="{StaticResource AppButtonBase}"</c> or <c>GhostButtonStyle</c> remain untouched.
/// </remarks>
public partial class AppButton : PressableButton
{
    public static readonly BindableProperty VariantProperty =
        BindableProperty.Create(
            nameof(Variant),
            typeof(AppButtonVariant),
            typeof(AppButton),
            AppButtonVariant.Primary,
            propertyChanged: OnVariantChanged);

    public static readonly BindableProperty IsLoadingProperty =
        BindableProperty.Create(
            nameof(IsLoading),
            typeof(bool),
            typeof(AppButton),
            false,
            propertyChanged: OnIsLoadingChanged);

    public static readonly BindableProperty LoadingTextProperty =
        BindableProperty.Create(
            nameof(LoadingText),
            typeof(string),
            typeof(AppButton),
            "...");

    private bool _hasSavedLoadingState;
    private bool _savedIsEnabled = true;
    private string? _savedText;
    private double _savedOpacity = 1.0;

    public AppButtonVariant Variant
    {
        get => (AppButtonVariant)GetValue(VariantProperty);
        set => SetValue(VariantProperty, value);
    }

    public bool IsLoading
    {
        get => (bool)GetValue(IsLoadingProperty);
        set => SetValue(IsLoadingProperty, value);
    }

    public string LoadingText
    {
        get => (string)GetValue(LoadingTextProperty);
        set => SetValue(LoadingTextProperty, value);
    }

    public AppButton()
    {
        MinimumHeightRequest = 48;
        InitializePlatformButton();
    }

    /// <summary>Explicitly applies the dynamic-resource styling for <paramref name="variant"/>.</summary>
    public void ApplyVariant(AppButtonVariant variant)
    {
        RemoveDynamicResource(BackgroundColorProperty);
        RemoveDynamicResource(TextColorProperty);
        RemoveDynamicResource(BorderColorProperty);

        MinimumHeightRequest = 48;

        switch (variant)
        {
            case AppButtonVariant.Primary:
                SetDynamicResource(BackgroundColorProperty, "Brand");
                SetDynamicResource(TextColorProperty, "OnBrand");
                BorderWidth = 0;
                CornerRadius = (int)DesignTokens.CornerRadius.Default;
                Padding = new Thickness(DesignTokens.Spacing.L, DesignTokens.Spacing.M);
                break;

            case AppButtonVariant.Secondary:
                SetDynamicResource(BackgroundColorProperty, "SurfaceElevated");
                SetDynamicResource(TextColorProperty, "TextPrimary");
                SetDynamicResource(BorderColorProperty, "Hairline");
                BorderWidth = 1;
                CornerRadius = (int)DesignTokens.CornerRadius.Default;
                Padding = new Thickness(DesignTokens.Spacing.L, DesignTokens.Spacing.M);
                break;

            case AppButtonVariant.Ghost:
                BackgroundColor = Colors.Transparent;
                SetDynamicResource(TextColorProperty, "BrandInk");
                BorderWidth = 0;
                CornerRadius = (int)DesignTokens.CornerRadius.Default;
                Padding = new Thickness(DesignTokens.Spacing.M, 10);
                break;

            case AppButtonVariant.Danger:
                SetDynamicResource(BackgroundColorProperty, "DangerSoft");
                SetDynamicResource(TextColorProperty, "Danger");
                SetDynamicResource(BorderColorProperty, "Danger");
                BorderWidth = 1;
                CornerRadius = (int)DesignTokens.CornerRadius.Default;
                Padding = new Thickness(DesignTokens.Spacing.L, DesignTokens.Spacing.M);
                break;

            case AppButtonVariant.Icon:
                BackgroundColor = Colors.Transparent;
                SetDynamicResource(TextColorProperty, "TextPrimary");
                BorderWidth = 0;
                CornerRadius = 24;
                Padding = new Thickness(DesignTokens.Spacing.S);
                MinimumWidthRequest = 48;
                MinimumHeightRequest = 48;
                break;
        }

        OnVariantAppliedForPlatform(variant);
    }

    protected override void OnHandlerChanged()
    {
        base.OnHandlerChanged();
        ApplyPlatformButtonMapping();
    }

    private static void OnVariantChanged(BindableObject bindable, object oldValue, object newValue)
    {
        if (bindable is AppButton button && newValue is AppButtonVariant variant)
        {
            button.ApplyVariant(variant);
        }
    }

    private static void OnIsLoadingChanged(BindableObject bindable, object oldValue, object newValue)
    {
        if (bindable is AppButton button && newValue is bool isLoading)
        {
            button.UpdateLoadingState(isLoading);
        }
    }

    private void UpdateLoadingState(bool isLoading)
    {
        if (isLoading)
        {
            if (!_hasSavedLoadingState)
            {
                _savedIsEnabled = IsEnabled;
                _savedText = Text;
                _savedOpacity = Opacity;
                _hasSavedLoadingState = true;
            }

            IsEnabled = false;
            Opacity = 0.72;
            if (Variant != AppButtonVariant.Icon)
            {
                Text = LoadingText;
            }
        }
        else if (_hasSavedLoadingState)
        {
            IsEnabled = _savedIsEnabled;
            Opacity = _savedOpacity;
            if (Variant != AppButtonVariant.Icon)
            {
                Text = _savedText;
            }

            _hasSavedLoadingState = false;
            _savedText = null;
        }
    }

#pragma warning disable S3251 // Deliberate no-op seams on platforms without extra button mapping.
    partial void InitializePlatformButton();
    partial void ApplyPlatformButtonMapping();
    partial void OnVariantAppliedForPlatform(AppButtonVariant variant);
#pragma warning restore S3251
}
