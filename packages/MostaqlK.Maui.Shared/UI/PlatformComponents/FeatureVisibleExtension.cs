using MostaqlK.Core.FeatureFlags;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.UI.PlatformComponents;

/// <summary>
/// XAML markup extension evaluating a <see cref="FeatureFlagKey"/> through the host's
/// <see cref="FeatureGates"/> domain facade, returning <see cref="Fallback"/> when the key is
/// invalid or the facade is unavailable during XAML inflation.
/// </summary>
[ContentProperty(nameof(Flag))]
[AcceptEmptyServiceProvider]
public sealed class FeatureVisibleExtension : IMarkupExtension<bool>
{
    /// <summary>Feature flag key string parsed through <see cref="FeatureFlagKey.TryFrom"/>.</summary>
    public string Flag { get; set; } = string.Empty;

    /// <summary>
    /// Fail-closed default value returned when the key is invalid or the evaluator is unavailable
    /// (matching <see cref="FeatureGates.IsEnabled"/> unknown-flag behavior).
    /// </summary>
    public bool Fallback { get; set; } = false;

    /// <inheritdoc />
    public bool ProvideValue(IServiceProvider serviceProvider)
    {
        if (string.IsNullOrWhiteSpace(Flag)
            || !FeatureFlagKey.TryFrom(PlainString.From(Flag), out FeatureFlagKey flagKey))
        {
            return Fallback;
        }

        FeatureGates? gates = Application.Current?.Handler?.MauiContext?.Services?.GetService<FeatureGates>();
        return gates is not null
            ? gates.IsEnabled(flagKey).Value
            : Fallback;
    }

    /// <inheritdoc />
    object IMarkupExtension.ProvideValue(IServiceProvider serviceProvider) => ProvideValue(serviceProvider);
}
