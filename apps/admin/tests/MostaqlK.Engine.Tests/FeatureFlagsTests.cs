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
    public void Authority_bus_override_reloads_evaluation_without_restart()
    {
        var bus = new MostaqlK.Runtime.Authority.InProcessAuthorityBus();
        using var evaluator = new RuntimeFeatureFlagEvaluator(
            FeatureSurface.TelegramBot,
            TestFlags.Catalog,
            authorityBus: bus,
            readEnv: static _ => null);

        Assert.True(evaluator.IsEnabled(TestFlags.TelegramBotDelivery).Value);

        bus.Publish(new MostaqlK.Core.Authority.FeatureFlagOverridden(
            TestFlags.TelegramBotDelivery, PlainBool.False));
        var denied = evaluator.Evaluate(TestFlags.TelegramBotDelivery);
        Assert.False(denied.Value.Value);
        Assert.Equal(FlagDecisionOrigin.Override, denied.Origin);

        bus.Publish(new MostaqlK.Core.Authority.FeatureFlagOverrideCleared(TestFlags.TelegramBotDelivery));
        Assert.True(evaluator.IsEnabled(TestFlags.TelegramBotDelivery).Value);
    }

    [Fact]
    public void Authority_bus_parent_kill_cascades_to_descendants_live()
    {
        var bus = new MostaqlK.Runtime.Authority.InProcessAuthorityBus();
        var parent = FeatureFlagKey.From(PlainString.From("ops.telegram.module.enabled"));
        using var evaluator = new RuntimeFeatureFlagEvaluator(
            FeatureSurface.TelegramBot,
            TestFlags.Catalog,
            authorityBus: bus,
            readEnv: static _ => null);

        Assert.True(evaluator.IsEnabled(TestFlags.TelegramBotDelivery).Value);
        Assert.True(evaluator.IsEnabled(TestFlags.TelegramNewSignups).Value);

        // Operator kills the module flag: every descendant must fail closed through
        // the ancestor ceiling on the very next evaluation — no restart, no refresh.
        bus.Publish(new MostaqlK.Core.Authority.FeatureFlagOverridden(parent, PlainBool.False));

        Assert.False(evaluator.IsEnabled(parent).Value);
        var delivery = evaluator.Evaluate(TestFlags.TelegramBotDelivery);
        Assert.False(delivery.Value.Value);
        Assert.Equal(FlagDecisionOrigin.AncestorCeiling, delivery.Origin);
        var signups = evaluator.Evaluate(TestFlags.TelegramNewSignups);
        Assert.False(signups.Value.Value);
        Assert.Equal(FlagDecisionOrigin.AncestorCeiling, signups.Origin);

        bus.Publish(new MostaqlK.Core.Authority.FeatureFlagOverrideCleared(parent));
        Assert.True(evaluator.IsEnabled(TestFlags.TelegramBotDelivery).Value);
        Assert.True(evaluator.IsEnabled(TestFlags.TelegramNewSignups).Value);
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

    // ---------- Ring 1: FlagRuleEngine catalog validation (FF-002 family) ----------

    private static FeatureFlagKey TestKey(string wire) => FeatureFlagKey.From(PlainString.From(wire));

    private static FeatureFlagDefinition Def(string wire, string? parent = null) => new(
        TestKey(wire),
        FlagType.Ops,
        FlagMode.SoftGate,
        FlagStatus.On,
        parent is null ? null : TestKey(parent),
        NonEmptyString.From(PlainString.From("platform")),
        PlainBool.True,
        PlainString.From("2027-06-01"),
        null,
        NonEmptyString.From(PlainString.From($"Flag '{wire}'.")));

    [Fact]
    public void ValidateCatalog_accepts_a_well_formed_parent_chain()
    {
        var catalog = FlagCatalog.Create(
        [
            Def("ops.test.module.enabled"),
            Def("ops.test.child.enabled", "ops.test.module.enabled"),
            Def("ops.test.grandchild.enabled", "ops.test.child.enabled"),
        ]);

        FlagRuleEngine.ValidateCatalog(catalog); // no throw
    }

    [Fact]
    public void ValidateCatalog_rejects_self_parent()
    {
        var catalog = FlagCatalog.Create([Def("ops.test.self.enabled", "ops.test.self.enabled")]);

        Assert.Throws<ArgumentException>(() => FlagRuleEngine.ValidateCatalog(catalog));
    }

    [Fact]
    public void ValidateCatalog_rejects_unregistered_parent()
    {
        var catalog = FlagCatalog.Create([Def("ops.test.orphan.enabled", "ops.test.missing.enabled")]);

        Assert.Throws<ArgumentException>(() => FlagRuleEngine.ValidateCatalog(catalog));
    }

    [Fact]
    public void ValidateCatalog_rejects_parent_cycles()
    {
        var catalog = FlagCatalog.Create(
        [
            Def("ops.test.a.enabled", "ops.test.b.enabled"),
            Def("ops.test.b.enabled", "ops.test.a.enabled"),
        ]);

        Assert.Throws<ArgumentException>(() => FlagRuleEngine.ValidateCatalog(catalog));
    }

    [Fact]
    public void ValidateCatalog_rejects_three_node_cycle()
    {
        var catalog = FlagCatalog.Create(
        [
            Def("ops.test.a.enabled", "ops.test.c.enabled"),
            Def("ops.test.b.enabled", "ops.test.a.enabled"),
            Def("ops.test.c.enabled", "ops.test.b.enabled"),
        ]);

        Assert.Throws<ArgumentException>(() => FlagRuleEngine.ValidateCatalog(catalog));
    }

    [Fact]
    public void ValidateCatalog_rejects_rules_for_unregistered_flags()
    {
        var catalog = FlagCatalog.Create(
            [Def("ops.test.registered.enabled")],
            [new FlagTargetingRule(
                FlagRuleId.From(PlainString.From("rule.1")),
                TestKey("ops.test.ghost.enabled"),
                NonNegativeInt.From(PlainInt.From(0)),
                PlainBool.True)]);

        Assert.Throws<ArgumentException>(() => FlagRuleEngine.ValidateCatalog(catalog));
    }

    [Fact]
    public void ValidateCatalog_rejects_rollout_permille_above_bucket_count()
    {
        var catalog = FlagCatalog.Create(
            [Def("ops.test.registered.enabled")],
            [new FlagTargetingRule(
                FlagRuleId.From(PlainString.From("rule.1")),
                TestKey("ops.test.registered.enabled"),
                NonNegativeInt.From(PlainInt.From(0)),
                PlainBool.True,
                RolloutPermille: NonNegativeInt.From(PlainInt.From(10001)))]);

        Assert.Throws<ArgumentOutOfRangeException>(() => FlagRuleEngine.ValidateCatalog(catalog));
    }

    // ---------- Ring 1: FlagBooleanParser (total parser contract) ----------

    [Theory]
    [InlineData("true", true)]
    [InlineData("TRUE", true)]
    [InlineData("  true  ", true)]
    [InlineData("1", true)]
    [InlineData("on", true)]
    [InlineData("On", true)]
    [InlineData("false", false)]
    [InlineData("FALSE", false)]
    [InlineData("0", false)]
    [InlineData("off", false)]
    [InlineData("Off", false)]
    [InlineData("yes", false)]   // unrecognized → parsed=false below
    [InlineData("enabled", false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    public void FlagBooleanParser_parses_known_literals_and_rejects_the_rest(string raw, bool expectedValue)
    {
        var parsed = FlagBooleanParser.TryParse(PlainString.From(raw), out var value);

        Assert.Equal(expectedValue, value.Value);
        // "yes"/"enabled"/empty are NOT valid literals — TryParse must report failure
        // so callers fall through the precedence chain rather than force a value.
        var isKnownLiteral = raw.Trim() is "true" or "TRUE" or "1" or "on" or "On"
            or "false" or "FALSE" or "0" or "off" or "Off";
        Assert.Equal(isKnownLiteral, parsed);
    }

    [Fact]
    public void FlagBooleanParser_null_and_default_return_false_unparsed()
    {
        Assert.False(FlagBooleanParser.TryParse(null, out var nullValue));
        Assert.False(nullValue.Value);
        Assert.False(FlagBooleanParser.TryParse(default, out var defaultValue));
        Assert.False(defaultValue.Value);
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
