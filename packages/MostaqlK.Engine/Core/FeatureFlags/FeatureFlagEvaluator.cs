using MostaqlK.Core.Sources;

namespace MostaqlK.Core.FeatureFlags;

/// <summary>
/// Evaluates <c>lite</c>-tier feature flags using the precedence chain:
/// runtime overrides, environment variables, global settings, and safe defaults.
/// </summary>
public sealed class FeatureFlagEvaluator : IFeatureFlagEvaluator
{
    private readonly ISettingsRepository? _settings;
    private readonly IReadOnlyDictionary<string, bool>? _runtimeOverrides;
    private readonly Func<string, string?> _readEnv;

    public FeatureFlagEvaluator(
        FeatureSurface surface,
        ISettingsRepository? settings = null,
        IReadOnlyDictionary<string, bool>? runtimeOverrides = null,
        Func<string, string?>? readEnv = null)
    {
        Surface = surface;
        _settings = settings;
        _runtimeOverrides = runtimeOverrides;
        _readEnv = readEnv ?? Environment.GetEnvironmentVariable;
    }

    public FeatureSurface Surface { get; }

    public bool IsEnabled(string flagKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(flagKey);

        if (_runtimeOverrides is not null && _runtimeOverrides.TryGetValue(flagKey, out bool runtimeValue))
        {
            return runtimeValue;
        }

        string envName = FeatureFlags.ToEnvironmentVariableName(flagKey);
        if (TryParseEnvBoolean(_readEnv(envName), out bool envValue))
        {
            return envValue;
        }

        bool defaultValue = FeatureFlags.Defaults.GetValueOrDefault(flagKey, false);

        if (_settings is not null)
        {
            string settingsKey = FeatureFlags.ToSettingsKey(flagKey);
            try
            {
                if (_settings.ContainsGlobal(settingsKey))
                {
                    return _settings.GetGlobal(settingsKey, defaultValue);
                }
            }
            catch (Exception)
            {
                // Failing settings storage must never crash evaluation; fall back to safe default.
            }
        }

        return defaultValue;
    }

    private static bool TryParseEnvBoolean(string? raw, out bool value)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            value = false;
            return false;
        }

        string normalized = raw.Trim();
        if (string.Equals(normalized, "true", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalized, "1", StringComparison.Ordinal)
            || string.Equals(normalized, "on", StringComparison.OrdinalIgnoreCase))
        {
            value = true;
            return true;
        }

        if (string.Equals(normalized, "false", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalized, "0", StringComparison.Ordinal)
            || string.Equals(normalized, "off", StringComparison.OrdinalIgnoreCase))
        {
            value = false;
            return true;
        }

        value = false;
        return false;
    }
}
