using MostaqlK.Core;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Models;
using MostaqlK.Services.Pipeline;
using MostaqlK.TestSupport.Fakes;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Engine.Tests;

public sealed class FeatureFlagsTests
{
    [Theory]
    [InlineData(FeatureSurface.MauiDesktop)]
    [InlineData(FeatureSurface.MauiAndroid)]
    [InlineData(FeatureSurface.MauiIos)]
    [InlineData(FeatureSurface.AdminWeb)]
    public void Declared_flags_default_to_enabled_on_all_surfaces(FeatureSurface surface)
    {
        var evaluator = new FeatureFlagEvaluator(surface, readEnv: static _ => null);

        Assert.Equal(surface, evaluator.Surface);
        Assert.True(evaluator.IsEnabled(FeatureFlags.CorePersonalization).Value);
        Assert.True(evaluator.IsEnabled(FeatureFlags.CoreBidHistory).Value);
        Assert.True(evaluator.IsEnabled(FeatureFlags.CoreParityMetrics).Value);
        Assert.True(evaluator.IsEnabled(FeatureFlags.MobileBackgroundPolling).Value);
    }

    [Fact]
    public void Runtime_overrides_can_disable_and_enable_flags_and_win_precedence()
    {
        var settings = new MemorySettingsRepository();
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
        var settings = new MemorySettingsRepository();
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
        var settings = new MemorySettingsRepository();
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
        Assert.True(evaluator.IsEnabled(FeatureFlags.CoreParityMetrics).Value);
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
        Assert.Equal("MOSTAQLK_FF_CORE_PARITY_METRICS", FeatureFlags.ToEnvironmentVariableName(FeatureFlags.CoreParityMetrics).Value);
        Assert.Equal("MOSTAQLK_FF_MOBILE_BACKGROUND_POLLING", FeatureFlags.ToEnvironmentVariableName(FeatureFlags.MobileBackgroundPolling).Value);
        Assert.Equal("ff_core_personalization", FeatureFlags.ToSettingsKey(FeatureFlags.CorePersonalization).ToString());
        Assert.Equal("ff_core_bid_history", FeatureFlags.ToSettingsKey(FeatureFlags.CoreBidHistory).ToString());
        Assert.Equal("ff_core_parity_metrics", FeatureFlags.ToSettingsKey(FeatureFlags.CoreParityMetrics).ToString());
        Assert.Equal("ff_mobile_background_polling", FeatureFlags.ToSettingsKey(FeatureFlags.MobileBackgroundPolling).ToString());
    }

    [Fact]
    public void Key_mapping_helpers_normalize_hyphens_and_dots_to_underscores()
    {
        FeatureFlagKey hyphenated = FeatureFlagKey.From(PlainString.From("core.foo-bar"));

        Assert.Equal("MOSTAQLK_FF_CORE_FOO_BAR", FeatureFlags.ToEnvironmentVariableName(hyphenated).Value);
        Assert.Equal("ff_core_foo_bar", FeatureFlags.ToSettingsKey(hyphenated).ToString());
    }

    [Fact]
    public async Task Profile_crawl_runner_skips_profile_read_when_personalization_flag_is_off()
    {
        var profileRead = new ProbeSourceProfileRead();
        var snapshotRepo = new ProbeProfileSnapshotRepository();
        var evaluator = new FeatureFlagEvaluator(
            FeatureSurface.MauiDesktop,
            runtimeOverrides: new Dictionary<FeatureFlagKey, PlainBool>
            {
                [FeatureFlags.CorePersonalization] = PlainBool.False,
            },
            readEnv: static _ => null);
        var runner = new ProfileCrawlRunner(
            profileRead,
            snapshotRepo,
            NonNegativeInt.From(PlainInt.From(1)),
            featureFlags: evaluator);

        await runner.RunIfDueAsync(CancellationToken.None);

        Assert.Equal(0, profileRead.CallCount);
        Assert.Equal(0, snapshotRepo.InsertCount);
    }

    [Fact]
    public async Task Profile_crawl_runner_invokes_profile_read_when_personalization_flag_is_on()
    {
        var profileRead = new ProbeSourceProfileRead();
        var snapshotRepo = new ProbeProfileSnapshotRepository();
        var evaluator = new FeatureFlagEvaluator(
            FeatureSurface.MauiDesktop,
            runtimeOverrides: new Dictionary<FeatureFlagKey, PlainBool>
            {
                [FeatureFlags.CorePersonalization] = PlainBool.True,
            },
            readEnv: static _ => null);
        var runner = new ProfileCrawlRunner(
            profileRead,
            snapshotRepo,
            NonNegativeInt.From(PlainInt.From(1)),
            featureFlags: evaluator);

        await runner.RunIfDueAsync(CancellationToken.None);

        Assert.Equal(1, profileRead.CallCount);
        Assert.Equal(0, snapshotRepo.InsertCount);
    }

    private sealed class ProbeSourceProfileRead : ISourceProfileRead
    {
        public SourceId Source { get; } = SourceId.From(PlainString.From("test_source"));
        public int CallCount { get; private set; }

        public Task<ProfileReadResult?> ReadOwnProfileAsync(CancellationToken cancellationToken = default)
        {
            CallCount++;
            return Task.FromResult(ProfileReadResult.NotAttempted);
        }
    }

    private sealed class ProbeProfileSnapshotRepository : IProfileSnapshotRepository
    {
        public int InsertCount { get; private set; }

        public Task<Result<SnapshotId>> InsertAsync(ProfileSnapshot snapshot, CancellationToken cancellationToken = default)
        {
            InsertCount++;
            return Task.FromResult(Result<SnapshotId>.Ok(SnapshotId.From(PlainLong.From(1))));
        }

        public Task<Result<ProfileSnapshot?>> GetLatestOkAsync(SourceId source, CancellationToken cancellationToken = default)
            => Task.FromResult(Result<ProfileSnapshot?>.Ok(null));

        public Task<Result<ProfileSnapshot?>> GetLatestAsync(SourceId source, CancellationToken cancellationToken = default)
            => Task.FromResult(Result<ProfileSnapshot?>.Ok(null));

        public Task<Result<NonNegativeInt>> PruneToNewestAsync(SourceId source, PositiveInt keep, CancellationToken cancellationToken = default)
            => Task.FromResult(Result<NonNegativeInt>.Ok(NonNegativeInt.Zero));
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
