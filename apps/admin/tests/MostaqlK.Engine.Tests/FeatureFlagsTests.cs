using MostaqlK.Core.FeatureFlags;
using MostaqlK.Core.Sources;

namespace MostaqlK.Engine.Tests;

public sealed class FeatureFlagsTests
{
    [Theory]
    [InlineData(FeatureSurface.MauiDesktop)]
    [InlineData(FeatureSurface.MauiAndroid)]
    [InlineData(FeatureSurface.AdminWeb)]
    public void Declared_flags_default_to_enabled_on_all_surfaces(FeatureSurface surface)
    {
        var evaluator = new FeatureFlagEvaluator(surface, readEnv: static _ => null);

        Assert.Equal(surface, evaluator.Surface);
        Assert.True(evaluator.IsEnabled(FeatureFlags.CorePersonalization));
        Assert.True(evaluator.IsEnabled(FeatureFlags.CoreBidHistory));
    }

    [Fact]
    public void Runtime_overrides_can_disable_and_enable_flags_and_win_precedence()
    {
        var settings = new FakeSettingsRepository();
        settings.SetGlobal(FeatureFlags.ToSettingsKey(FeatureFlags.CorePersonalization), true);
        settings.SetGlobal(FeatureFlags.ToSettingsKey(FeatureFlags.CoreBidHistory), false);

        var overrides = new Dictionary<string, bool>(StringComparer.Ordinal)
        {
            [FeatureFlags.CorePersonalization] = false,
            [FeatureFlags.CoreBidHistory] = true
        };

        var evaluator = new FeatureFlagEvaluator(
            FeatureSurface.MauiDesktop,
            settings: settings,
            runtimeOverrides: overrides,
            readEnv: static name => name switch
            {
                "MOSTAQLK_FF_CORE_PERSONALIZATION" => "true",
                "MOSTAQLK_FF_CORE_BID_HISTORY" => "false",
                _ => null
            });

        Assert.False(evaluator.IsEnabled(FeatureFlags.CorePersonalization));
        Assert.True(evaluator.IsEnabled(FeatureFlags.CoreBidHistory));
    }

    [Theory]
    [InlineData("0", false)]
    [InlineData("false", false)]
    [InlineData("FALSE", false)]
    [InlineData("off", false)]
    [InlineData("1", true)]
    [InlineData("true", true)]
    [InlineData("TRUE", true)]
    [InlineData("on", true)]
    public void Environment_variable_overrides_settings_and_defaults(string rawValue, bool expected)
    {
        var settings = new FakeSettingsRepository();
        settings.SetGlobal(FeatureFlags.ToSettingsKey(FeatureFlags.CorePersonalization), !expected);

        var evaluator = new FeatureFlagEvaluator(
            FeatureSurface.AdminWeb,
            settings: settings,
            readEnv: name => name == "MOSTAQLK_FF_CORE_PERSONALIZATION" ? rawValue : null);

        Assert.Equal(expected, evaluator.IsEnabled(FeatureFlags.CorePersonalization));
    }

    [Theory]
    [InlineData("yes")]
    [InlineData("disabled")]
    [InlineData("2")]
    [InlineData("   ")]
    public void Malformed_environment_variable_falls_back_to_safe_default(string malformedValue)
    {
        var evaluator = new FeatureFlagEvaluator(
            FeatureSurface.MauiAndroid,
            readEnv: name => name == "MOSTAQLK_FF_CORE_PERSONALIZATION" ? malformedValue : null);

        Assert.True(evaluator.IsEnabled(FeatureFlags.CorePersonalization));
        Assert.False(evaluator.IsEnabled("core.unknown_flag"));
    }

    [Fact]
    public void Settings_repository_overrides_default_when_present()
    {
        var settings = new FakeSettingsRepository();
        settings.SetGlobal(FeatureFlags.ToSettingsKey(FeatureFlags.CoreBidHistory), false);

        var evaluator = new FeatureFlagEvaluator(
            FeatureSurface.MauiDesktop,
            settings: settings,
            readEnv: static _ => null);

        Assert.False(evaluator.IsEnabled(FeatureFlags.CoreBidHistory));
        Assert.True(evaluator.IsEnabled(FeatureFlags.CorePersonalization));
    }

    [Fact]
    public void Throwing_settings_provider_falls_back_to_safe_default()
    {
        var evaluator = new FeatureFlagEvaluator(
            FeatureSurface.MauiDesktop,
            settings: new ThrowingSettingsRepository(),
            readEnv: static _ => null);

        Assert.True(evaluator.IsEnabled(FeatureFlags.CorePersonalization));
        Assert.True(evaluator.IsEnabled(FeatureFlags.CoreBidHistory));
        Assert.False(evaluator.IsEnabled("core.unknown_flag"));
    }

    [Fact]
    public void Unknown_flag_defaults_to_false()
    {
        var evaluator = new FeatureFlagEvaluator(FeatureSurface.AdminWeb, readEnv: static _ => null);

        Assert.False(evaluator.IsEnabled("core.nonexistent"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Blank_flag_key_throws_argument_exception(string blankKey)
    {
        var evaluator = new FeatureFlagEvaluator(FeatureSurface.MauiDesktop, readEnv: static _ => null);

        Assert.Throws<ArgumentException>(() => evaluator.IsEnabled(blankKey));
        Assert.Throws<ArgumentException>(() => FeatureFlags.ToEnvironmentVariableName(blankKey));
        Assert.Throws<ArgumentException>(() => FeatureFlags.ToSettingsKey(blankKey));
    }

    [Fact]
    public void Null_flag_key_throws_argument_null_exception()
    {
        var evaluator = new FeatureFlagEvaluator(FeatureSurface.MauiDesktop, readEnv: static _ => null);

        Assert.Throws<ArgumentNullException>(() => evaluator.IsEnabled(null!));
        Assert.Throws<ArgumentNullException>(() => FeatureFlags.ToEnvironmentVariableName(null!));
        Assert.Throws<ArgumentNullException>(() => FeatureFlags.ToSettingsKey(null!));
    }

    [Fact]
    public void Key_mapping_helpers_format_env_and_settings_keys()
    {
        Assert.Equal("MOSTAQLK_FF_CORE_PERSONALIZATION", FeatureFlags.ToEnvironmentVariableName(FeatureFlags.CorePersonalization));
        Assert.Equal("MOSTAQLK_FF_CORE_BID_HISTORY", FeatureFlags.ToEnvironmentVariableName(FeatureFlags.CoreBidHistory));
        Assert.Equal("ff_core_personalization", FeatureFlags.ToSettingsKey(FeatureFlags.CorePersonalization));
        Assert.Equal("ff_core_bid_history", FeatureFlags.ToSettingsKey(FeatureFlags.CoreBidHistory));
    }

    private sealed class FakeSettingsRepository : ISettingsRepository
    {
        private readonly Dictionary<string, object> _global = new(StringComparer.Ordinal);

        public T Get<T>(SourceId source, string key, T fallback) => fallback;

        public void Set<T>(SourceId source, string key, T value)
        {
        }

        public bool Contains(SourceId source, string key) => false;

        public T GetGlobal<T>(string key, T fallback)
        {
            return _global.TryGetValue(key, out object? value) ? (T)value : fallback;
        }

        public void SetGlobal<T>(string key, T value)
        {
            _global[key] = value!;
        }

        public bool ContainsGlobal(string key) => _global.ContainsKey(key);
    }

    private sealed class ThrowingSettingsRepository : ISettingsRepository
    {
        public T Get<T>(SourceId source, string key, T fallback) => throw new InvalidOperationException("Settings unavailable.");

        public void Set<T>(SourceId source, string key, T value) => throw new InvalidOperationException("Settings unavailable.");

        public bool Contains(SourceId source, string key) => throw new InvalidOperationException("Settings unavailable.");

        public T GetGlobal<T>(string key, T fallback) => throw new InvalidOperationException("Settings unavailable.");

        public void SetGlobal<T>(string key, T value) => throw new InvalidOperationException("Settings unavailable.");

        public bool ContainsGlobal(string key) => throw new InvalidOperationException("Settings unavailable.");
    }
}
