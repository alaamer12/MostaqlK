using MostaqlK.Core.FeatureFlags;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.UI.PlatformComponents;

/// <summary>
/// XAML markup extension evaluating a <see cref="FeatureFlagKey"/> through the host's
/// <see cref="IFeatureFlagEvaluator"/>, returning <see cref="Fallback"/> when the key is invalid
/// or the evaluator is unavailable during XAML inflation.
/// </summary>
[ContentProperty(nameof(Flag))]
[AcceptEmptyServiceProvider]
public sealed class FeatureVisibleExtension : IMarkupExtension<bool>
{
    /// <summary>Feature flag key string parsed through <see cref="FeatureFlagKey.TryFrom"/>.</summary>
    public string Flag { get; set; } = string.Empty;

    /// <summary>
    /// Fail-closed default value returned when the key is invalid or the evaluator is unavailable
    /// (matching <see cref="IFeatureFlagEvaluator.IsEnabled"/> unknown-flag behavior).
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

        IFeatureFlagEvaluator? evaluator = Application.Current?.Handler?.MauiContext?.Services?.GetService<IFeatureFlagEvaluator>();
        return evaluator is not null
            ? evaluator.IsEnabled(flagKey).Value
            : Fallback;
    }

    /// <inheritdoc />
    object IMarkupExtension.ProvideValue(IServiceProvider serviceProvider) => ProvideValue(serviceProvider);
}
