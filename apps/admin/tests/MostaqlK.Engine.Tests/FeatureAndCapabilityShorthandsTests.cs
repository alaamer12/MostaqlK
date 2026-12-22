using MostaqlK.Core.Capabilities;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Core.Languages;
using MostaqlK.Core.Layers;
using MostaqlK.Core.Sources;
using MostaqlK.Core.Terminology;
using MostaqlK.Features.Settings;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Sources.Nafezly;
using MostaqlK.TestSupport.Fakes;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Engine.Tests;

public sealed class FeatureAndCapabilityShorthandsTests
{
    [Fact]
    public async Task Feature_flag_shortcuts_branch_on_enabled_disabled_runtime_env_and_settings()
    {
        var settings = new MemorySettingsRepository();
        settings.SetGlobal(FeatureFlags.ToSettingsKey(FeatureFlags.CoreParityMetrics), false);

        var envNamePersonalization = FeatureFlags.ToEnvironmentVariableName(FeatureFlags.CorePersonalization);
        var evaluator = new FeatureFlagEvaluator(
            FeatureSurface.MauiIos,
            settings: settings,
            runtimeOverrides: new Dictionary<FeatureFlagKey, PlainBool>
            {
                [FeatureFlags.CoreBidHistory] = PlainBool.False,
            },
            readEnv: name => name == envNamePersonalization ? PlainString.From("on") : null);

        // ON via env var
        int syncCalls = 0;
        evaluator.WhenEnabled(FeatureFlags.CorePersonalization, () => syncCalls++);
        Assert.Equal(1, syncCalls);

        int asyncCalls = 0;
        await evaluator.WhenEnabledAsync(FeatureFlags.CorePersonalization, () =>
        {
            asyncCalls++;
            return Task.CompletedTask;
        });
        Assert.Equal(1, asyncCalls);

        // OFF via runtime override
        evaluator.WhenEnabled(FeatureFlags.CoreBidHistory, () => syncCalls++);
        await evaluator.WhenEnabledAsync(FeatureFlags.CoreBidHistory, () =>
        {
            asyncCalls++;
            return Task.CompletedTask;
        });
        Assert.Equal(1, syncCalls);
        Assert.Equal(1, asyncCalls);

        // OFF via settings fallback
        evaluator.WhenEnabled(FeatureFlags.CoreParityMetrics, () => syncCalls++);
        Assert.Equal(1, syncCalls);

        // Switch executes only selected branch
        int enabledBranchCalls = 0;
        int disabledBranchCalls = 0;
        string onResult = evaluator.Switch(
            FeatureFlags.CorePersonalization,
            onEnabled: () =>
            {
                enabledBranchCalls++;
                return "enabled";
            },
            onDisabled: () =>
            {
                disabledBranchCalls++;
                return "disabled";
            });
        Assert.Equal("enabled", onResult);
        Assert.Equal(1, enabledBranchCalls);
        Assert.Equal(0, disabledBranchCalls);

        string offResult = evaluator.Switch(
            FeatureFlags.CoreBidHistory,
            onEnabled: () =>
            {
                enabledBranchCalls++;
                return "enabled";
            },
            onDisabled: () =>
            {
                disabledBranchCalls++;
                return "disabled";
            });
        Assert.Equal("disabled", offResult);
        Assert.Equal(1, enabledBranchCalls);
        Assert.Equal(1, disabledBranchCalls);

        // ValueOrDefault across ON and OFF
        Assert.Equal(42, evaluator.ValueOrDefault(FeatureFlags.CorePersonalization, 42, 0));
        Assert.Equal(0, evaluator.ValueOrDefault(FeatureFlags.CoreBidHistory, 42, 0));
        Assert.Equal(0, evaluator.ValueOrDefault(FeatureFlags.CoreParityMetrics, 42, 0));
    }

    [Fact]
    public async Task Feature_flag_shortcuts_validate_arguments_and_uninitialized_keys()
    {
        var evaluator = new FeatureFlagEvaluator(FeatureSurface.MauiDesktop, readEnv: static _ => null);

        Assert.Throws<ArgumentNullException>(() =>
            FeatureFlagShortcuts.WhenEnabled(null!, FeatureFlags.CorePersonalization, static () => { }));
        Assert.Throws<ArgumentNullException>(() =>
            evaluator.WhenEnabled(FeatureFlags.CorePersonalization, null!));
        Assert.Throws<ArgumentException>(() =>
            evaluator.WhenEnabled(default, static () => { }));

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            FeatureFlagShortcuts.WhenEnabledAsync(null!, FeatureFlags.CorePersonalization, static () => Task.CompletedTask));
        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            evaluator.WhenEnabledAsync(FeatureFlags.CorePersonalization, null!));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            evaluator.WhenEnabledAsync(default, static () => Task.CompletedTask));

        Assert.Throws<ArgumentNullException>(() =>
            FeatureFlagShortcuts.Switch(null!, FeatureFlags.CorePersonalization, static () => 1, static () => 0));
        Assert.Throws<ArgumentNullException>(() =>
            evaluator.Switch(FeatureFlags.CorePersonalization, null!, static () => 0));
        Assert.Throws<ArgumentNullException>(() =>
            evaluator.Switch(FeatureFlags.CorePersonalization, static () => 1, null!));
        Assert.Throws<ArgumentException>(() =>
            evaluator.Switch(default, static () => 1, static () => 0));

        Assert.Throws<ArgumentNullException>(() =>
            FeatureFlagShortcuts.ValueOrDefault(null!, FeatureFlags.CorePersonalization, 1, 0));
        Assert.Throws<ArgumentException>(() =>
            evaluator.ValueOrDefault(default, 1, 0));
    }

    [Theory]
    [InlineData(FeatureSurface.MauiDesktop)]
    [InlineData(FeatureSurface.MauiAndroid)]
    [InlineData(FeatureSurface.MauiIos)]
    [InlineData(FeatureSurface.AdminWeb)]
    public void Feature_gates_exposes_surface_and_typed_flag_states_across_all_surfaces(FeatureSurface surface)
    {
        var settings = new MemorySettingsRepository();
        settings.SetGlobal(FeatureFlags.ToSettingsKey(FeatureFlags.CoreParityMetrics), false);

        var defaultEvaluator = new FeatureFlagEvaluator(surface, readEnv: static _ => null);
        var defaultGates = new FeatureGates(defaultEvaluator);

        Assert.Equal(surface, defaultGates.Surface);
        Assert.True(defaultGates.CanUsePersonalization.Value);
        Assert.True(defaultGates.CanUseBidHistory.Value);
        Assert.True(defaultGates.CanEmitParityMetrics.Value);
        Assert.True(defaultGates.IsEnabled(FeatureFlags.CorePersonalization).Value);
        Assert.False(defaultGates.IsEnabled(FeatureFlagKey.From(PlainString.From("core.unknown"))).Value);

        var envBidHistory = FeatureFlags.ToEnvironmentVariableName(FeatureFlags.CoreBidHistory);
        var overriddenEvaluator = new FeatureFlagEvaluator(
            surface,
            settings: settings,
            runtimeOverrides: new Dictionary<FeatureFlagKey, PlainBool>
            {
                [FeatureFlags.CorePersonalization] = PlainBool.False,
            },
            readEnv: name => name == envBidHistory ? PlainString.From("0") : null);
        var overriddenGates = new FeatureGates(overriddenEvaluator);

        Assert.Equal(surface, overriddenGates.Surface);
        Assert.False(overriddenGates.CanUsePersonalization.Value);
        Assert.False(overriddenGates.CanUseBidHistory.Value);
        Assert.False(overriddenGates.CanEmitParityMetrics.Value);
        Assert.False(overriddenGates.IsEnabled(FeatureFlags.CorePersonalization).Value);

        Assert.Throws<ArgumentNullException>(() => new FeatureGates(null!));
        Assert.Throws<ArgumentException>(() => defaultGates.IsEnabled(default));
    }

    [Fact]
    public void Feature_access_check_and_match_cover_all_four_availability_statuses()
    {
        ISourceDescriptor[] bothSources = [MostaqlSource.Instance, NafezlySource.Instance];

        var enabledFlags = new FeatureFlagEvaluator(
            FeatureSurface.MauiIos,
            runtimeOverrides: new Dictionary<FeatureFlagKey, PlainBool>
            {
                [FeatureFlags.CoreBidHistory] = PlainBool.True,
            },
            readEnv: static _ => null);

        var disabledFlags = new FeatureFlagEvaluator(
            FeatureSurface.MauiIos,
            runtimeOverrides: new Dictionary<FeatureFlagKey, PlainBool>
            {
                [FeatureFlags.CoreBidHistory] = PlainBool.False,
            },
            readEnv: static _ => null);

        // 1. Available (Full coverage, flag ON and flag omitted)
        FeatureAvailability available = FeatureAccess.Check(
            bothSources,
            bothSources,
            CapabilityCatalog.MarketPulse,
            FeatureFlags.CoreBidHistory,
            enabledFlags);
        Assert.Equal(FeatureAvailabilityStatus.Available, available.Status);
        Assert.True(available.IsUsable.Value);
        Assert.Null(available.Reason);
        Assert.Equal(
            "ok",
            available.Match(
                available: static () => "ok",
                partial: static _ => "partial",
                unavailableBySource: static _ => "unavailable",
                disabledByFlag: static _ => "disabled"));

        // 2. Partial (Nafezly supports BidderProfiles, Mostaql does not)
        FeatureAvailability partial = FeatureAccess.Check(
            bothSources,
            bothSources,
            CapabilityCatalog.BidderProfiles,
            FeatureFlags.CoreBidHistory,
            enabledFlags);
        Assert.Equal(FeatureAvailabilityStatus.Partial, partial.Status);
        Assert.True(partial.IsUsable.Value);
        Assert.NotNull(partial.Reason);
        Assert.Equal(
            $"partial:{partial.Reason}",
            partial.Match(
                available: static () => "ok",
                partial: static reason => $"partial:{reason}",
                unavailableBySource: static _ => "unavailable",
                disabledByFlag: static _ => "disabled"));

        // 3. UnavailableBySource (single unsupported source and empty selection with flag ON)
        FeatureAvailability unavailableSingle = FeatureAccess.Check(
            MostaqlSource.Instance,
            CapabilityCatalog.BidderProfiles,
            FeatureFlags.CoreBidHistory,
            enabledFlags);
        Assert.Equal(FeatureAvailabilityStatus.UnavailableBySource, unavailableSingle.Status);
        Assert.False(unavailableSingle.IsUsable.Value);
        Assert.NotNull(unavailableSingle.Reason);
        Assert.Equal(
            $"unavailable:{unavailableSingle.Reason}",
            unavailableSingle.Match(
                available: static () => "ok",
                partial: static _ => "partial",
                unavailableBySource: static reason => $"unavailable:{reason}",
                disabledByFlag: static _ => "disabled"));

        FeatureAvailability unavailableEmpty = FeatureAccess.Check(
            [],
            bothSources,
            CapabilityCatalog.MarketPulse,
            FeatureFlags.CoreBidHistory,
            enabledFlags);
        Assert.Equal(FeatureAvailabilityStatus.UnavailableBySource, unavailableEmpty.Status);
        Assert.False(unavailableEmpty.IsUsable.Value);
        Assert.NotNull(unavailableEmpty.Reason);

        // 4. DisabledByFlag (flag OFF overrides both supported sources and empty selection)
        FeatureAvailability disabledSupported = FeatureAccess.Check(
            bothSources,
            bothSources,
            CapabilityCatalog.MarketPulse,
            FeatureFlags.CoreBidHistory,
            disabledFlags);
        Assert.Equal(FeatureAvailabilityStatus.DisabledByFlag, disabledSupported.Status);
        Assert.False(disabledSupported.IsUsable.Value);
        Assert.Equal(FeatureFlags.CoreBidHistory, disabledSupported.GateFlag);
        Assert.NotNull(disabledSupported.Reason);
        Assert.Equal(
            $"flag:{FeatureFlags.CoreBidHistory}",
            disabledSupported.Match(
                available: static () => "ok",
                partial: static _ => "partial",
                unavailableBySource: static _ => "unavailable",
                disabledByFlag: static flag => $"flag:{flag}"));

        FeatureAvailability disabledSingle = FeatureAccess.Check(
            NafezlySource.Instance,
            CapabilityCatalog.BidderProfiles,
            FeatureFlags.CoreBidHistory,
            disabledFlags);
        Assert.Equal(FeatureAvailabilityStatus.DisabledByFlag, disabledSingle.Status);
        Assert.False(disabledSingle.IsUsable.Value);

        FeatureAvailability disabledEmpty = FeatureAccess.Check(
            [],
            bothSources,
            CapabilityCatalog.MarketPulse,
            FeatureFlags.CoreBidHistory,
            disabledFlags);
        Assert.Equal(FeatureAvailabilityStatus.DisabledByFlag, disabledEmpty.Status);

        // Single-source convenience without flag
        FeatureAvailability singleAvailableNoFlag = FeatureAccess.Check(
            MostaqlSource.Instance,
            CapabilityCatalog.ColumnProjectType);
        Assert.Equal(FeatureAvailabilityStatus.Available, singleAvailableNoFlag.Status);
        Assert.True(singleAvailableNoFlag.IsUsable.Value);
        Assert.Null(singleAvailableNoFlag.GateFlag);
    }

    [Fact]
    public void Feature_access_validates_inputs()
    {
        ISourceDescriptor[] sources = [MostaqlSource.Instance];

        Assert.Throws<ArgumentNullException>(() =>
            FeatureAccess.Check((IReadOnlyList<ISourceDescriptor>)null!, sources, CapabilityCatalog.MarketPulse));
        Assert.Throws<ArgumentNullException>(() =>
            FeatureAccess.Check(sources, null!, CapabilityCatalog.MarketPulse));
        Assert.Throws<ArgumentNullException>(() =>
            FeatureAccess.Check((ISourceDescriptor)null!, CapabilityCatalog.MarketPulse));
        Assert.Throws<ArgumentException>(() =>
            FeatureAccess.Check(sources, sources, default));
        Assert.Throws<ArgumentException>(() =>
            FeatureAccess.Check(sources, sources, CapabilityCatalog.MarketPulse, gateFlag: default(FeatureFlagKey)));

        FeatureAvailability availability = FeatureAccess.Check(MostaqlSource.Instance, CapabilityCatalog.MarketPulse);
        Assert.Throws<ArgumentNullException>(() =>
            availability.Match(null!, static _ => 0, static _ => 0, static _ => 0));
        Assert.Throws<ArgumentNullException>(() =>
            availability.Match(static () => 0, null!, static _ => 0, static _ => 0));
        Assert.Throws<ArgumentNullException>(() =>
            availability.Match(static () => 0, static _ => 0, null!, static _ => 0));
        Assert.Throws<ArgumentNullException>(() =>
            availability.Match(static () => 0, static _ => 0, static _ => 0, null!));
    }

    [Fact]
    public void Lexicon_shortcuts_resolve_single_source_native_and_multi_source_neutral_and_localized_terms()
    {
        // Single-source native forms
        TermForm mostaqlForm = LexiconShortcuts.Term(SemanticTerm.Performer, [MostaqlSource.Instance]);
        Assert.Equal("مستقل", mostaqlForm.SingularAr.Value);
        Assert.Equal("Freelancer", mostaqlForm.SingularEn.Value);
        Assert.Equal(mostaqlForm, LexiconShortcuts.Term(SemanticTerm.Performer, MostaqlSource.Instance));

        TermForm nafezlyForm = LexiconShortcuts.Term(SemanticTerm.Performer, NafezlySource.Instance);
        Assert.Equal("منفّذ", nafezlyForm.SingularAr.Value);
        Assert.Equal("Executor", nafezlyForm.SingularEn.Value);

        // Multi-source and empty fall back to Neutral
        TermForm multiForm = LexiconShortcuts.Term(
            SemanticTerm.Performer,
            [MostaqlSource.Instance, NafezlySource.Instance]);
        Assert.Equal(SourceLexicon.Neutral.Resolve(SemanticTerm.Performer), multiForm);

        TermForm emptyForm = LexiconShortcuts.Term(SemanticTerm.Performer, []);
        Assert.Equal(SourceLexicon.Neutral.Resolve(SemanticTerm.Performer), emptyForm);

        // Localized with explicit LanguageDictionaryService and preferred LanguageTag
        LocalizedTerm mostaqlArabic = LexiconShortcuts.LocalizedTerm(
            SemanticTerm.Performer,
            [MostaqlSource.Instance],
            LanguageDictionaryService.Default,
            LanguageTag.From(PlainString.From("ar-EG")));
        Assert.Equal("مستقل", mostaqlArabic.Singular.Value);
        Assert.Equal("مستقلون", mostaqlArabic.Plural.Value);

        LocalizedTerm nafezlyEnglish = LexiconShortcuts.LocalizedTerm(
            SemanticTerm.Performer,
            NafezlySource.Instance,
            LanguageDictionaryService.Default,
            LanguageTag.From(PlainString.From("en-US")));
        Assert.Equal("Executor", nafezlyEnglish.Singular.Value);
        Assert.Equal("Executors", nafezlyEnglish.Plural.Value);

        LocalizedTerm multiLocalizedEn = LexiconShortcuts.LocalizedTerm(
            SemanticTerm.Performer,
            [MostaqlSource.Instance, NafezlySource.Instance],
            LanguageDictionaryService.Default,
            LanguageTag.English);
        Assert.Equal("Performer", multiLocalizedEn.Singular.Value);
        Assert.Equal("Performers", multiLocalizedEn.Plural.Value);

        LocalizedTerm multiLocalizedDefaultDict = LexiconShortcuts.LocalizedTerm(
            SemanticTerm.Performer,
            [MostaqlSource.Instance, NafezlySource.Instance],
            LanguageTag.Arabic);
        Assert.Equal("المنفّذ / المستقل", multiLocalizedDefaultDict.Singular.Value);

        LocalizedTerm singleDefaultDict = LexiconShortcuts.LocalizedTerm(
            SemanticTerm.WorkItem,
            MostaqlSource.Instance,
            LanguageTag.Arabic);
        Assert.Equal("مشروع", singleDefaultDict.Singular.Value);

        // Guards
        Assert.Throws<ArgumentNullException>(() =>
            LexiconShortcuts.Term(SemanticTerm.Performer, (IReadOnlyList<ISourceDescriptor>)null!));
        Assert.Throws<ArgumentNullException>(() =>
            LexiconShortcuts.Term(SemanticTerm.Performer, (ISourceDescriptor)null!));
        Assert.Throws<ArgumentNullException>(() =>
            LexiconShortcuts.LocalizedTerm(SemanticTerm.Performer, (ISourceDescriptor)null!, LanguageDictionaryService.Default, LanguageTag.English));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            LexiconShortcuts.Term((SemanticTerm)999, [MostaqlSource.Instance]));
    }

    [Fact]
    public void Settings_catalog_compose_and_layer_key_shorthands_isolate_desktop_only_rows_off_mobile()
    {
        ComposedSettings desktop = SettingsCatalog.Compose(MostaqlSource.Instance, [], surface: AppSurface.Desktop);
        ComposedSettings mobile = SettingsCatalog.Compose(MostaqlSource.Instance, [], surface: AppSurface.Mobile);

        Assert.Contains(desktop.Descriptors, d => d.Key == SettingsKeys.StartupEnabled);
        Assert.Contains(desktop.Descriptors, d => d.Key == SettingsKeys.CloseBehaviorAction);
        Assert.Contains(desktop.Descriptors, d => d.Key == SettingsKeys.CloseBehaviorRemembered);

        Assert.DoesNotContain(mobile.Descriptors, d => d.Key == SettingsKeys.StartupEnabled);
        Assert.DoesNotContain(mobile.Descriptors, d => d.Key == SettingsKeys.CloseBehaviorAction);
        Assert.DoesNotContain(mobile.Descriptors, d => d.Key == SettingsKeys.CloseBehaviorRemembered);
        Assert.Contains(mobile.Descriptors, d => d.Key == SettingsKeys.PollIntervalSeconds);

        LayerKey desktopKey = LayerKey.ForSurface(AppSurface.Desktop);
        LayerKey compositeKey = LayerKey.For(surface: AppSurface.Mobile, channel: ChannelLayer.Canary, source: MostaqlSource.Instance.Id);

        Assert.True(desktopKey.Matches(LayerContext.For(MostaqlSource.Instance.Id, AppSurface.Desktop)).Value);
        Assert.False(desktopKey.Matches(LayerContext.For(MostaqlSource.Instance.Id, AppSurface.Mobile)).Value);
        Assert.Equal(3, compositeKey.Specificity.Value);
    }

    [Fact]
    public void Feature_access_combines_source_descriptor_capabilities_with_feature_flag_evaluator_precedence()
    {
        ISourceDescriptor[] allSources = [MostaqlSource.Instance, NafezlySource.Instance];

        // 1. Attachments is public on both sources.
        FeatureAvailability mostaqlAttachments = FeatureAccess.Check(MostaqlSource.Instance, CapabilityCatalog.Attachments);
        FeatureAvailability nafezlyAttachments = FeatureAccess.Check(NafezlySource.Instance, CapabilityCatalog.Attachments);
        Assert.Equal(FeatureAvailabilityStatus.Available, mostaqlAttachments.Status);
        Assert.Equal(FeatureAvailabilityStatus.Available, nafezlyAttachments.Status);
        Assert.True(mostaqlAttachments.IsUsable.Value);

        // 2. Exclusive capability (CatalogServices): Unsupported on Mostaql (suggests Nafezly), Available on Nafezly, Partial across both.
        CapabilityEvaluation mostaqlServicesCoverage = CapabilityEvaluator.Evaluate(
            [MostaqlSource.Instance],
            CapabilityCatalog.CatalogServices,
            allSources);
        Assert.Equal(CapabilityCoverageMode.Unavailable, mostaqlServicesCoverage.CoverageMode);
        Assert.Single(mostaqlServicesCoverage.UnsupportedSources);
        Assert.Equal([NafezlySource.Instance], mostaqlServicesCoverage.SuggestedSourcesToAdd);

        FeatureAvailability mostaqlServices = FeatureAccess.Check(
            [MostaqlSource.Instance],
            allSources,
            CapabilityCatalog.CatalogServices,
            FeatureFlags.CoreParityMetrics,
            new FeatureFlagEvaluator(FeatureSurface.MauiDesktop, readEnv: static _ => null));
        Assert.Equal(FeatureAvailabilityStatus.UnavailableBySource, mostaqlServices.Status);
        Assert.False(mostaqlServices.IsUsable.Value);
        Assert.NotNull(mostaqlServices.Reason);

        FeatureAvailability nafezlyServices = FeatureAccess.Check(
            [NafezlySource.Instance],
            allSources,
            CapabilityCatalog.CatalogServices);
        Assert.Equal(FeatureAvailabilityStatus.Available, nafezlyServices.Status);
        Assert.True(nafezlyServices.IsUsable.Value);

        FeatureAvailability mixedServices = FeatureAccess.Check(
            allSources,
            allSources,
            CapabilityCatalog.CatalogServices);
        Assert.Equal(FeatureAvailabilityStatus.Partial, mixedServices.Status);
        Assert.True(mixedServices.IsUsable.Value);

        // 3. AuthenticatedOnly capability (BidderPriceAndDuration) on Nafezly is usable when CoreBidHistory flag is ON.
        var settings = new MemorySettingsRepository();
        settings.SetGlobal(FeatureFlags.ToSettingsKey(FeatureFlags.CorePersonalization), false);

        var settingsDisabledEvaluator = new FeatureFlagEvaluator(
            FeatureSurface.MauiDesktop,
            settings: settings,
            readEnv: static _ => null);

        FeatureAvailability sniperDisabledBySettings = FeatureAccess.Check(
            MostaqlSource.Instance,
            CapabilityCatalog.SniperScoring,
            FeatureFlags.CorePersonalization,
            settingsDisabledEvaluator);
        Assert.Equal(FeatureAvailabilityStatus.DisabledByFlag, sniperDisabledBySettings.Status);
        Assert.False(sniperDisabledBySettings.IsUsable.Value);
        Assert.Equal(FeatureFlags.CorePersonalization, sniperDisabledBySettings.GateFlag);

        // Environment variable overrides global settings fallback.
        string envPersonalization = FeatureFlags.ToEnvironmentVariableName(FeatureFlags.CorePersonalization).Value;
        var envEnabledEvaluator = new FeatureFlagEvaluator(
            FeatureSurface.MauiDesktop,
            settings: settings,
            readEnv: name => string.Equals(name.Value, envPersonalization, StringComparison.Ordinal) ? PlainString.From("on") : null);

        FeatureAvailability sniperEnabledByEnv = FeatureAccess.Check(
            allSources,
            allSources,
            CapabilityCatalog.SniperScoring,
            FeatureFlags.CorePersonalization,
            envEnabledEvaluator);
        Assert.Equal(FeatureAvailabilityStatus.Available, sniperEnabledByEnv.Status);
        Assert.True(sniperEnabledByEnv.IsUsable.Value);

        // Runtime override takes highest precedence over both env var and settings.
        var runtimeDisabledEvaluator = new FeatureFlagEvaluator(
            FeatureSurface.MauiDesktop,
            settings: settings,
            runtimeOverrides: new Dictionary<FeatureFlagKey, PlainBool>
            {
                [FeatureFlags.CorePersonalization] = PlainBool.False,
            },
            readEnv: name => string.Equals(name.Value, envPersonalization, StringComparison.Ordinal) ? PlainString.From("on") : null);

        FeatureAvailability sniperDisabledByRuntime = FeatureAccess.Check(
            allSources,
            allSources,
            CapabilityCatalog.SniperScoring,
            FeatureFlags.CorePersonalization,
            runtimeDisabledEvaluator);
        Assert.Equal(FeatureAvailabilityStatus.DisabledByFlag, sniperDisabledByRuntime.Status);
        Assert.False(sniperDisabledByRuntime.IsUsable.Value);
    }

    [Fact]
    public void Lexicon_shortcuts_adapt_between_single_source_native_duplicate_single_source_and_multi_source_neutral_across_terms()
    {
        // WorkItem: Mostaql native vs Nafezly native vs Multi-source neutral
        LocalizedTerm mostaqlWorkAr = LexiconShortcuts.LocalizedTerm(SemanticTerm.WorkItem, MostaqlSource.Instance, LanguageTag.Arabic);
        LocalizedTerm nafezlyWorkAr = LexiconShortcuts.LocalizedTerm(SemanticTerm.WorkItem, NafezlySource.Instance, LanguageTag.Arabic);
        LocalizedTerm neutralWorkAr = LexiconShortcuts.LocalizedTerm(SemanticTerm.WorkItem, [MostaqlSource.Instance, NafezlySource.Instance], LanguageTag.Arabic);

        Assert.Equal("مشروع", mostaqlWorkAr.Singular.Value);
        Assert.Equal("مشاريع", mostaqlWorkAr.Plural.Value);
        Assert.Equal("مشروع أو خدمة", nafezlyWorkAr.Singular.Value);
        Assert.Equal("مشاريع وخدمات", nafezlyWorkAr.Plural.Value);
        Assert.Equal("فرصة", neutralWorkAr.Singular.Value);
        Assert.Equal("فرص / أعمال", neutralWorkAr.Plural.Value);

        // Duplicate entries of the same source still resolve as single-source native.
        LocalizedTerm duplicateSingleSource = LexiconShortcuts.LocalizedTerm(
            SemanticTerm.Offer,
            [MostaqlSource.Instance, MostaqlSource.Instance],
            LanguageTag.From(PlainString.From("en-GB")));
        Assert.Equal("Bid", duplicateSingleSource.Singular.Value);
        Assert.Equal("Bids", duplicateSingleSource.Plural.Value);

        // Adding a second distinct source flips Offer and Client to neutral terminology.
        LocalizedTerm multiSourceOfferEn = LexiconShortcuts.LocalizedTerm(
            SemanticTerm.Offer,
            [MostaqlSource.Instance, NafezlySource.Instance],
            LanguageTag.English);
        Assert.Equal("Offer", multiSourceOfferEn.Singular.Value);
        Assert.Equal("Offers", multiSourceOfferEn.Plural.Value);

        LocalizedTerm mostaqlClientEn = LexiconShortcuts.LocalizedTerm(SemanticTerm.Client, MostaqlSource.Instance, LanguageTag.English);
        LocalizedTerm nafezlyClientEn = LexiconShortcuts.LocalizedTerm(SemanticTerm.Client, NafezlySource.Instance, LanguageTag.English);
        LocalizedTerm multiClientEn = LexiconShortcuts.LocalizedTerm(SemanticTerm.Client, [MostaqlSource.Instance, NafezlySource.Instance], LanguageTag.English);
        Assert.Equal("Project Owner", mostaqlClientEn.Singular.Value);
        Assert.Equal("Client", nafezlyClientEn.Singular.Value);
        Assert.Equal("Client", multiClientEn.Singular.Value);
        Assert.Equal("Clients", multiClientEn.Plural.Value);

        // Regional Arabic tag falls back cleanly via BCP-47 chain and preserves native vs neutral contrast.
        LanguageTag saudiArabic = LanguageTag.From(PlainString.From("ar-SA"));
        LocalizedTerm nafezlyPerformerArSa = LexiconShortcuts.LocalizedTerm(SemanticTerm.Performer, NafezlySource.Instance, saudiArabic);
        LocalizedTerm neutralPerformerArSa = LexiconShortcuts.LocalizedTerm(SemanticTerm.Performer, [], saudiArabic);
        Assert.Equal("منفّذ", nafezlyPerformerArSa.Singular.Value);
        Assert.Equal("المنفّذ / المستقل", neutralPerformerArSa.Singular.Value);
    }
}
