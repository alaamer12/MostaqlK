using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.FeatureFlags;

/// <summary>
/// Evaluates <c>lite</c>-tier feature flags using the precedence chain:
/// runtime overrides, environment variables, global settings, and safe defaults.
/// </summary>
public sealed class FeatureFlagEvaluator : IFeatureFlagEvaluator
{
    private readonly ISettingsRepository? _settings;
    private readonly IReadOnlyDictionary<FeatureFlagKey, PlainBool>? _runtimeOverrides;
    private readonly Func<NonEmptyString, PlainString?> _readEnv;

    /// <summary>
    /// Initializes a <see cref="FeatureFlagEvaluator"/> for <paramref name="surface"/>.
    /// </summary>
    public FeatureFlagEvaluator(
        FeatureSurface surface,
        ISettingsRepository? settings = null,
        IReadOnlyDictionary<FeatureFlagKey, PlainBool>? runtimeOverrides = null,
        Func<NonEmptyString, PlainString?>? readEnv = null)
    {
        Surface = surface;
        _settings = settings;
        _runtimeOverrides = runtimeOverrides;
        _readEnv = readEnv ?? (static envName => PlainString.From(MostaqlK.Core.Environment.ProcessEnvironment.Get(envName.Value)));
    }

    /// <inheritdoc />
    public FeatureSurface Surface { get; }

    /// <inheritdoc />
    public PlainBool IsEnabled(FeatureFlagKey flagKey)
    {
        if (flagKey == default)
        {
            throw new ArgumentException("FeatureFlagKey must be initialized.", nameof(flagKey));
        }

        if (_runtimeOverrides is not null && _runtimeOverrides.TryGetValue(flagKey, out PlainBool runtimeValue))
        {
            return runtimeValue;
        }

        NonEmptyString envName = FeatureFlags.ToEnvironmentVariableName(flagKey);
        if (TryParseEnvBoolean(_readEnv(envName), out PlainBool envValue))
        {
            return envValue;
        }

        PlainBool defaultValue = FeatureFlags.Defaults.GetValueOrDefault(flagKey, PlainBool.False);

        if (_settings is not null)
        {
            SettingKey settingsKey = FeatureFlags.ToSettingsKey(flagKey);
            try
            {
                if (_settings.ContainsGlobal(settingsKey).Value)
                {
                    return PlainBool.From(_settings.GetGlobal(settingsKey, defaultValue.Value));
                }
            }
#pragma warning disable RCS1075 // Deliberate fail-safe: any settings-storage failure must fall back to the default.
            catch (Exception)
            {
                // Failing settings storage must never crash evaluation; fall back to safe default.
            }
#pragma warning restore RCS1075
        }

        return defaultValue;
    }

    private static bool TryParseEnvBoolean(PlainString? raw, out PlainBool value)
    {
        if (raw is not { } rawText)
        {
            value = PlainBool.False;
            return false;
        }

        string normalized = rawText.Trim().Value;
        if (normalized.Length == 0)
        {
            value = PlainBool.False;
            return false;
        }

        if (string.Equals(normalized, "true", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalized, "1", StringComparison.Ordinal)
            || string.Equals(normalized, "on", StringComparison.OrdinalIgnoreCase))
        {
            value = PlainBool.True;
            return true;
        }

        if (string.Equals(normalized, "false", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalized, "0", StringComparison.Ordinal)
            || string.Equals(normalized, "off", StringComparison.OrdinalIgnoreCase))
        {
            value = PlainBool.False;
            return true;
        }

        value = PlainBool.False;
        return false;
    }
}
