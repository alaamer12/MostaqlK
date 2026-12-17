using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.FeatureFlags;

/// <summary>
/// Ergonomic extension helpers over <see cref="IFeatureFlagEvaluator"/> for single-decision-point
/// branching without scattering raw flag checks.
/// </summary>
public static class FeatureFlagShortcuts
{
    /// <summary>
    /// Executes <paramref name="action"/> only when <paramref name="flagKey"/> evaluates to
    /// <see cref="PlainBool.True"/> on <paramref name="evaluator"/>.
    /// </summary>
    public static void WhenEnabled(
        this IFeatureFlagEvaluator evaluator,
        FeatureFlagKey flagKey,
        Action action)
    {
        ArgumentNullException.ThrowIfNull(action);

        if (EvaluateFlag(evaluator, flagKey).Value)
        {
            action();
        }
    }

    /// <summary>
    /// Executes <paramref name="action"/> asynchronously when <paramref name="flagKey"/> evaluates to
    /// <see cref="PlainBool.True"/> on <paramref name="evaluator"/>; otherwise returns <see cref="Task.CompletedTask"/>.
    /// </summary>
    public static Task WhenEnabledAsync(
        this IFeatureFlagEvaluator evaluator,
        FeatureFlagKey flagKey,
        Func<Task> action)
    {
        ArgumentNullException.ThrowIfNull(action);

        return EvaluateFlag(evaluator, flagKey).Value
            ? action()
            : Task.CompletedTask;
    }

    /// <summary>
    /// Evaluates <paramref name="flagKey"/> on <paramref name="evaluator"/> and invokes
    /// <paramref name="onEnabled"/> when enabled or <paramref name="onDisabled"/> when disabled.
    /// </summary>
    public static T Switch<T>(
        this IFeatureFlagEvaluator evaluator,
        FeatureFlagKey flagKey,
        Func<T> onEnabled,
        Func<T> onDisabled)
    {
        ArgumentNullException.ThrowIfNull(onEnabled);
        ArgumentNullException.ThrowIfNull(onDisabled);

        return EvaluateFlag(evaluator, flagKey).Value
            ? onEnabled()
            : onDisabled();
    }

    /// <summary>
    /// Returns <paramref name="enabledValue"/> when <paramref name="flagKey"/> is enabled on
    /// <paramref name="evaluator"/>; otherwise returns <paramref name="disabledValue"/>.
    /// </summary>
    public static T ValueOrDefault<T>(
        this IFeatureFlagEvaluator evaluator,
        FeatureFlagKey flagKey,
        T enabledValue,
        T disabledValue)
    {
        return EvaluateFlag(evaluator, flagKey).Value
            ? enabledValue
            : disabledValue;
    }

    private static PlainBool EvaluateFlag(IFeatureFlagEvaluator evaluator, FeatureFlagKey flagKey)
    {
        ArgumentNullException.ThrowIfNull(evaluator);
        if (flagKey == default)
        {
            throw new ArgumentException("FeatureFlagKey must be initialized.", nameof(flagKey));
        }

        return evaluator.IsEnabled(flagKey);
    }
}
