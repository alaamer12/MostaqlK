using MostaqlK.Core.FeatureFlags;
using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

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
        Assert.True(evaluator.IsEnabled(FeatureFlags.CorePersonalization).Value);
        Assert.True(evaluator.IsEnabled(FeatureFlags.CoreBidHistory).Value);
    }

    [Fact]
    public void Runtime_overrides_can_disable_and_enable_flags_and_win_precedence()
    {
        var settings = new FakeSettingsRepository();
        settings.SetGlobal(FeatureFlags.ToSettingsKey(FeatureFlags.CorePersonalization), true);
        settings.SetGlobal(FeatureFlags.ToSettingsKey(FeatureFlags.CoreBidHistory), false);

        var overrides = new Dictionary<FeatureFlagKey, PlainBool>
        {
            [FeatureFlags.CorePersonalization] = PlainBool.False,
            [FeatureFlags.CoreBidHistory] = PlainBool.True,
        };

        var evaluator = new FeatureFlagEvaluator(
            FeatureSurface.MauiDesktop,
            settings: settings,
            runtimeOverrides: overrides,
            readEnv: static name => name.Value switch
            {
                "MOSTAQLK_FF_CORE_PERSONALIZATION" => PlainString.From("true"),
                "MOSTAQLK_FF_CORE_BID_HISTORY" => PlainString.From("false"),
                _ => null,
            });

        Assert.False(evaluator.IsEnabled(FeatureFlags.CorePersonalization).Value);
        Assert.True(evaluator.IsEnabled(FeatureFlags.CoreBidHistory).Value);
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
    public void Environment_variable_overrides_settings_and_defaults(string rawValue, bool expected) // boundary: xUnit MemberData supplies raw literals
    {
        var settings = new FakeSettingsRepository();
        settings.SetGlobal(FeatureFlags.ToSettingsKey(FeatureFlags.CorePersonalization), !expected);

        var evaluator = new FeatureFlagEvaluator(
            FeatureSurface.AdminWeb,
            settings: settings,
            readEnv: name => string.Equals(name.Value, "MOSTAQLK_FF_CORE_PERSONALIZATION", StringComparison.Ordinal) ? PlainString.From(rawValue) : null);

        Assert.Equal(expected, evaluator.IsEnabled(FeatureFlags.CorePersonalization).Value);
    }

    [Theory]
    [InlineData("yes")]
    [InlineData("disabled")]
    [InlineData("2")]
    [InlineData("   ")]
    public void Malformed_environment_variable_falls_back_to_safe_default(string malformedValue) // boundary: xUnit MemberData supplies raw literals
    {
        var evaluator = new FeatureFlagEvaluator(
            FeatureSurface.MauiAndroid,
            readEnv: name => string.Equals(name.Value, "MOSTAQLK_FF_CORE_PERSONALIZATION", StringComparison.Ordinal) ? PlainString.From(malformedValue) : null);

        Assert.True(evaluator.IsEnabled(FeatureFlags.CorePersonalization).Value);
        Assert.False(evaluator.IsEnabled(FeatureFlagKey.From(PlainString.From("core.unknown_flag"))).Value);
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

        Assert.False(evaluator.IsEnabled(FeatureFlags.CoreBidHistory).Value);
        Assert.True(evaluator.IsEnabled(FeatureFlags.CorePersonalization).Value);
    }

    [Fact]
    public void Throwing_settings_provider_falls_back_to_safe_default()
    {
        var evaluator = new FeatureFlagEvaluator(
            FeatureSurface.MauiDesktop,
            settings: new ThrowingSettingsRepository(),
            readEnv: static _ => null);

        Assert.True(evaluator.IsEnabled(FeatureFlags.CorePersonalization).Value);
        Assert.True(evaluator.IsEnabled(FeatureFlags.CoreBidHistory).Value);
        Assert.False(evaluator.IsEnabled(FeatureFlagKey.From(PlainString.From("core.unknown_flag"))).Value);
    }

    [Fact]
    public void Unknown_flag_defaults_to_false()
    {
        var evaluator = new FeatureFlagEvaluator(FeatureSurface.AdminWeb, readEnv: static _ => null);

        Assert.False(evaluator.IsEnabled(FeatureFlagKey.From(PlainString.From("core.nonexistent"))).Value);
    }

    [Fact]
    public void Uninitialized_flag_key_throws_argument_exception()
    {
        var evaluator = new FeatureFlagEvaluator(FeatureSurface.MauiDesktop, readEnv: static _ => null);

        Assert.Throws<ArgumentException>(() => evaluator.IsEnabled(default));
        Assert.Throws<ArgumentException>(() => FeatureFlags.ToEnvironmentVariableName(default));
        Assert.Throws<ArgumentException>(() => FeatureFlags.ToSettingsKey(default));
    }

    [Fact]
    public void Key_mapping_helpers_format_env_and_settings_keys()
    {
        Assert.Equal("MOSTAQLK_FF_CORE_PERSONALIZATION", FeatureFlags.ToEnvironmentVariableName(FeatureFlags.CorePersonalization).Value);
        Assert.Equal("MOSTAQLK_FF_CORE_BID_HISTORY", FeatureFlags.ToEnvironmentVariableName(FeatureFlags.CoreBidHistory).Value);
        Assert.Equal("ff_core_personalization", FeatureFlags.ToSettingsKey(FeatureFlags.CorePersonalization).ToString());
        Assert.Equal("ff_core_bid_history", FeatureFlags.ToSettingsKey(FeatureFlags.CoreBidHistory).ToString());
    }

    private sealed class FakeSettingsRepository : ISettingsRepository
    {
        private readonly Dictionary<string, object> _global = new(StringComparer.Ordinal);

        public T Get<T>(SourceId source, SettingKey key, T fallback) => fallback;

        public void Set<T>(SourceId source, SettingKey key, T value)
        {
        }

        public PlainBool Contains(SourceId source, SettingKey key) => PlainBool.False;

        public T GetGlobal<T>(SettingKey key, T fallback)
        {
            return _global.TryGetValue(key.ToString(), out object? value) ? (T)value : fallback;
        }

        public void SetGlobal<T>(SettingKey key, T value)
        {
            _global[key.ToString()] = value!;
        }

        public PlainBool ContainsGlobal(SettingKey key) => PlainBool.From(_global.ContainsKey(key.ToString()));
    }

    private sealed class ThrowingSettingsRepository : ISettingsRepository
    {
        public T Get<T>(SourceId source, SettingKey key, T fallback) => throw new InvalidOperationException("Settings unavailable.");

        public void Set<T>(SourceId source, SettingKey key, T value) => throw new InvalidOperationException("Settings unavailable.");

        public PlainBool Contains(SourceId source, SettingKey key) => throw new InvalidOperationException("Settings unavailable.");

        public T GetGlobal<T>(SettingKey key, T fallback) => throw new InvalidOperationException("Settings unavailable.");

        public void SetGlobal<T>(SettingKey key, T value) => throw new InvalidOperationException("Settings unavailable.");

        public PlainBool ContainsGlobal(SettingKey key) => throw new InvalidOperationException("Settings unavailable.");
    }
}
