using MostaqlK.Core;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Models;
using MostaqlK.Runtime.Features.Flags;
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
    public void Ops_flags_default_to_enabled_on_all_surfaces(FeatureSurface surface)
    {
        var evaluator = TestFlags.Create(surface, readEnv: static _ => null);

        Assert.Equal(surface, evaluator.Surface);
        Assert.True(evaluator.IsEnabled(TestFlags.CorePersonalization).Value);
        Assert.True(evaluator.IsEnabled(TestFlags.CoreBidHistory).Value);
        Assert.True(evaluator.IsEnabled(TestFlags.CoreParityMetrics).Value);
        Assert.True(evaluator.IsEnabled(TestFlags.MobileBackgroundPolling).Value);
    }

    [Fact]
    public void Release_flags_default_to_disabled()
    {
        var evaluator = TestFlags.Create(FeatureSurface.TelegramBot, readEnv: static _ => null);

        Assert.False(evaluator.IsEnabled(TestFlags.TelegramDigestBatching).Value);
        Assert.False(evaluator.IsEnabled(TestFlags.TelegramWebhookMode).Value);
        Assert.False(evaluator.IsEnabled(TestFlags.TelegramSavedQueries).Value);
    }

    [Fact]
    public void Runtime_overrides_can_disable_and_enable_flags_and_win_precedence()
    {
        var settings = new MemorySettingsRepository();
        settings.SetGlobal(FeatureFlagKeyMapping.ToSettingsKey(TestFlags.CorePersonalization), true);
        settings.SetGlobal(FeatureFlagKeyMapping.ToSettingsKey(TestFlags.CoreBidHistory), false);

        var overrides = new Dictionary<FeatureFlagKey, PlainBool>
        {
            [TestFlags.CorePersonalization] = PlainBool.False,
            [TestFlags.CoreBidHistory] = PlainBool.True,
        };

        var evaluator = TestFlags.Create(
            FeatureSurface.MauiDesktop,
            settings: settings,
            runtimeOverrides: overrides,
            readEnv: static name => name.Value switch
            {
                "MOSTAQLK_FF_OPS_PERSONALIZATION_MODULE_ENABLED" => PlainString.From("true"),
                "MOSTAQLK_FF_OPS_ANALYTICS_BID_HISTORY_ENABLED" => PlainString.From("false"),
                _ => null,
            });

        Assert.False(evaluator.IsEnabled(TestFlags.CorePersonalization).Value);
        Assert.True(evaluator.IsEnabled(TestFlags.CoreBidHistory).Value);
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
        settings.SetGlobal(FeatureFlagKeyMapping.ToSettingsKey(TestFlags.CorePersonalization), !expected);

        var evaluator = TestFlags.Create(
            FeatureSurface.AdminWeb,
            settings: settings,
            readEnv: name => string.Equals(name.Value, "MOSTAQLK_FF_OPS_PERSONALIZATION_MODULE_ENABLED", StringComparison.Ordinal) ? PlainString.From(rawValue) : null);

        Assert.Equal(expected, evaluator.IsEnabled(TestFlags.CorePersonalization).Value);
    }

    [Fact]
    public void Legacy_alias_env_variable_still_resolves_during_dual_read()
    {
        var evaluator = TestFlags.Create(
            FeatureSurface.MauiDesktop,
            readEnv: name => string.Equals(name.Value, "MOSTAQLK_FF_CORE_PERSONALIZATION", StringComparison.Ordinal)
                ? PlainString.From("false")
                : null);

        Assert.False(evaluator.IsEnabled(TestFlags.CorePersonalization).Value);
    }

    [Fact]
    public void Legacy_alias_key_maps_to_canonical_evaluation()
    {
        var legacyKey = FeatureFlagKey.From(PlainString.From("core.personalization"));
        var evaluator = TestFlags.Create(
            FeatureSurface.MauiDesktop,
            runtimeOverrides: new Dictionary<FeatureFlagKey, PlainBool>
            {
                [legacyKey] = PlainBool.False,
            },
            readEnv: static _ => null);

        Assert.False(evaluator.IsEnabled(TestFlags.CorePersonalization).Value);
        Assert.False(evaluator.IsEnabled(legacyKey).Value);
    }

    [Theory]
    [InlineData("yes")]
    [InlineData("disabled")]
    [InlineData("2")]
    [InlineData("   ")]
    public void Malformed_environment_variable_falls_back_to_safe_default(string malformedValue) // boundary: xUnit MemberData supplies raw literals
    {
        var evaluator = TestFlags.Create(
            FeatureSurface.MauiAndroid,
            readEnv: name => string.Equals(name.Value, "MOSTAQLK_FF_OPS_PERSONALIZATION_MODULE_ENABLED", StringComparison.Ordinal) ? PlainString.From(malformedValue) : null);

        Assert.True(evaluator.IsEnabled(TestFlags.CorePersonalization).Value);
        Assert.False(evaluator.IsEnabled(FeatureFlagKey.From(PlainString.From("ops.unknown_flag"))).Value);
    }

    [Fact]
    public void Settings_repository_overrides_default_when_present()
    {
        var settings = new MemorySettingsRepository();
        settings.SetGlobal(FeatureFlagKeyMapping.ToSettingsKey(TestFlags.CoreBidHistory), false);

        var evaluator = TestFlags.Create(
            FeatureSurface.MauiDesktop,
            settings: settings,
            readEnv: static _ => null);

        Assert.False(evaluator.IsEnabled(TestFlags.CoreBidHistory).Value);
        Assert.True(evaluator.IsEnabled(TestFlags.CorePersonalization).Value);
    }

    [Fact]
    public void Settings_overrides_are_ignored_where_environment_forbids_flag_overrides()
    {
        var previous = MostaqlK.Core.Environment.EnvironmentContext.Mode;
        MostaqlK.Core.Environment.EnvironmentContext.Use(MostaqlK.Core.Environment.EnvironmentMode.Production);
        try
        {
            var settings = new MemorySettingsRepository();
            settings.SetGlobal(FeatureFlagKeyMapping.ToSettingsKey(TestFlags.CoreBidHistory), false);

            var evaluator = new RuntimeFeatureFlagEvaluator(
                FeatureSurface.MauiDesktop,
                TestFlags.Catalog,
                settings: settings,
                readEnv: static _ => null);

            // The stored ff_* value is never honored: the compiled safe default wins.
            Assert.True(evaluator.IsEnabled(TestFlags.CoreBidHistory).Value);
        }
        finally
        {
            MostaqlK.Core.Environment.EnvironmentContext.Use(previous);
        }
    }

    [Fact]
    public void Throwing_settings_provider_falls_back_to_safe_default()
    {
        var evaluator = TestFlags.Create(
            FeatureSurface.MauiDesktop,
            settings: new ThrowingSettingsRepository(),
            readEnv: static _ => null);

        Assert.True(evaluator.IsEnabled(TestFlags.CorePersonalization).Value);
        Assert.True(evaluator.IsEnabled(TestFlags.CoreBidHistory).Value);
        Assert.True(evaluator.IsEnabled(TestFlags.CoreParityMetrics).Value);
        Assert.False(evaluator.IsEnabled(FeatureFlagKey.From(PlainString.From("ops.nonexistent"))).Value);
    }

    [Fact]
    public void Unknown_flag_defaults_to_false()
    {
        var evaluator = TestFlags.Create(FeatureSurface.AdminWeb, readEnv: static _ => null);

        Assert.False(evaluator.IsEnabled(FeatureFlagKey.From(PlainString.From("ops.nonexistent"))).Value);
        var result = evaluator.Evaluate(FeatureFlagKey.From(PlainString.From("ops.nonexistent")));
        Assert.Equal(FlagDecisionOrigin.Unregistered, result.Origin);
    }

    [Fact]
    public void Uninitialized_flag_key_throws_argument_exception()
    {
        var evaluator = TestFlags.Create(FeatureSurface.MauiDesktop, readEnv: static _ => null);

        Assert.Throws<ArgumentException>(() => evaluator.IsEnabled(default));
        Assert.Throws<ArgumentException>(() => FeatureFlagKeyMapping.ToEnvironmentVariableName(default));
        Assert.Throws<ArgumentException>(() => FeatureFlagKeyMapping.ToSettingsKey(default));
    }

    [Fact]
    public void Key_mapping_helpers_format_env_and_settings_keys()
    {
        Assert.Equal("MOSTAQLK_FF_OPS_PERSONALIZATION_MODULE_ENABLED", FeatureFlagKeyMapping.ToEnvironmentVariableName(TestFlags.CorePersonalization).Value);
        Assert.Equal("MOSTAQLK_FF_OPS_ANALYTICS_BID_HISTORY_ENABLED", FeatureFlagKeyMapping.ToEnvironmentVariableName(TestFlags.CoreBidHistory).Value);
        Assert.Equal("MOSTAQLK_FF_OPS_DIAGNOSTICS_PARITY_METRICS_ENABLED", FeatureFlagKeyMapping.ToEnvironmentVariableName(TestFlags.CoreParityMetrics).Value);
        Assert.Equal("MOSTAQLK_FF_OPS_MOBILE_BACKGROUND_POLLING_ENABLED", FeatureFlagKeyMapping.ToEnvironmentVariableName(TestFlags.MobileBackgroundPolling).Value);
        Assert.Equal("ff_ops_personalization_module_enabled", FeatureFlagKeyMapping.ToSettingsKey(TestFlags.CorePersonalization).ToString());
        Assert.Equal("ff_ops_analytics_bid_history_enabled", FeatureFlagKeyMapping.ToSettingsKey(TestFlags.CoreBidHistory).ToString());
        Assert.Equal("ff_ops_diagnostics_parity_metrics_enabled", FeatureFlagKeyMapping.ToSettingsKey(TestFlags.CoreParityMetrics).ToString());
        Assert.Equal("ff_ops_mobile_background_polling_enabled", FeatureFlagKeyMapping.ToSettingsKey(TestFlags.MobileBackgroundPolling).ToString());
    }

    [Fact]
    public void Key_mapping_helpers_normalize_hyphens_and_dots_to_underscores()
    {
        FeatureFlagKey hyphenated = FeatureFlagKey.From(PlainString.From("ops.foo-bar"));

        Assert.Equal("MOSTAQLK_FF_OPS_FOO_BAR", FeatureFlagKeyMapping.ToEnvironmentVariableName(hyphenated).Value);
        Assert.Equal("ff_ops_foo_bar", FeatureFlagKeyMapping.ToSettingsKey(hyphenated).ToString());
    }

    [Fact]
    public void Ancestor_ceiling_disables_child_when_parent_is_off()
    {
        var evaluator = TestFlags.Create(
            FeatureSurface.TelegramBot,
            runtimeOverrides: new Dictionary<FeatureFlagKey, PlainBool>
            {
                [FeatureFlagKey.From(PlainString.From("ops.telegram.module.enabled"))] = PlainBool.False,
            },
            readEnv: static _ => null);

        Assert.False(evaluator.IsEnabled(TestFlags.TelegramBotDelivery).Value);
        Assert.Equal(FlagDecisionOrigin.AncestorCeiling, evaluator.Evaluate(TestFlags.TelegramBotDelivery).Origin);
    }

    [Fact]
    public async Task Profile_crawl_runner_skips_profile_read_when_personalization_flag_is_off()
    {
        var profileRead = new ProbeSourceProfileRead();
        var snapshotRepo = new ProbeProfileSnapshotRepository();
        var evaluator = TestFlags.Create(
            FeatureSurface.MauiDesktop,
            runtimeOverrides: new Dictionary<FeatureFlagKey, PlainBool>
            {
                [TestFlags.CorePersonalization] = PlainBool.False,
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
        var evaluator = TestFlags.Create(
            FeatureSurface.MauiDesktop,
            runtimeOverrides: new Dictionary<FeatureFlagKey, PlainBool>
            {
                [TestFlags.CorePersonalization] = PlainBool.True,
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
