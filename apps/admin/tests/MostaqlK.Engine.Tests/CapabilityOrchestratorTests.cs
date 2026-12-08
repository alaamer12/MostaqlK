using MostaqlK.Core.Business;
using MostaqlK.Core.Capabilities;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Core.Languages;
using MostaqlK.Core.Parsing;
using MostaqlK.Core.Sources;
using MostaqlK.Core.Terminology;
using MostaqlK.Core.Types.Brands;
using MostaqlK.Core.Types.Shapes;
using MostaqlK.Features.Projects.ViewModels;
using MostaqlK.Models;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Sources.Nafezly;

namespace MostaqlK.Engine.Tests;

public sealed class CapabilityOrchestratorTests
{
    [Fact]
    public void Capability_id_normalizes_and_models_feature_micro_column_hierarchy()
    {
        CapabilityId feature = CapabilityCatalog.BidderProfiles;
        CapabilityId micro = CapabilityCatalog.BidderPriceAndDuration;
        CapabilityId column = CapabilityCatalog.ColumnExecutorName;
        CapabilityId parentAward = CapabilityCatalog.AwardOutcomes;

        Assert.Equal("bidder_profiles", feature.Value);
        Assert.Equal("bidder_profiles.price_and_duration", micro.Value);
        Assert.Equal("award_outcomes.executor_name", column.Value);

        Assert.Null(feature.Parent);
        Assert.Equal(feature, micro.Parent);
        Assert.True(micro.IsChildOf(feature));
        Assert.False(feature.IsChildOf(micro));
        Assert.Equal(parentAward, column.Parent);
        Assert.True(column.IsChildOf(parentAward));

        CapabilityId mixedCase = CapabilityId.From("  Bidder_Profiles.Price_And_Duration  ");
        Assert.Equal(micro, mixedCase);
        Assert.True(CapabilityId.TryFrom("  MARKET_PULSE ", out CapabilityId parsed));
        Assert.Equal(CapabilityCatalog.MarketPulse, parsed);

        Assert.False(CapabilityId.TryFrom(null, out _));
        Assert.False(CapabilityId.TryFrom("   ", out _));
        Assert.Throws<ArgumentException>(() => CapabilityId.From("   "));
        Assert.Equal(string.Empty, default(CapabilityId).ToString());
        Assert.Null(default(CapabilityId).Parent);
        Assert.False(default(CapabilityId).IsChildOf(feature));
    }

    [Fact]
    public void Source_capability_manifest_enforces_uniqueness_and_resolves_by_id_and_schema_column()
    {
        Assert.Empty(SourceCapabilityManifest.Empty.Declarations);
        Assert.False(SourceCapabilityManifest.Empty.IsSupported(CapabilityCatalog.MarketPulse));

        Assert.Throws<ArgumentException>(() => new SourceCapabilityManifest(
        [
            CapabilityCatalog.ForSource(CapabilityCatalog.MarketPulse, CapabilityAvailability.Public),
            CapabilityCatalog.ForSource(CapabilityCatalog.MarketPulse, CapabilityAvailability.Unsupported),
        ]));

        Assert.Throws<ArgumentException>(() => new SourceCapabilityManifest(
        [
            new CapabilityDeclaration(
                CapabilityId.From("custom.one"),
                "One",
                "واحد",
                CapabilityGranularity.Column,
                CapabilityAvailability.Public,
                SchemaTable: "projects",
                SchemaColumn: "executor_name"),
            new CapabilityDeclaration(
                CapabilityId.From("custom.two"),
                "Two",
                "اثنان",
                CapabilityGranularity.Column,
                CapabilityAvailability.Public,
                SchemaTable: "PROJECTS",
                SchemaColumn: "  Executor_Name "),
        ]));

        Assert.True(NafezlySource.Instance.CapabilityManifest.TryGetForColumn("projects", "executor_name", out CapabilityDeclaration? executorDecl));
        Assert.NotNull(executorDecl);
        Assert.Equal(CapabilityCatalog.ColumnExecutorName, executorDecl.Id);
        Assert.Equal(CapabilityAvailability.Exclusive, executorDecl.Availability);

        Assert.True(MostaqlSource.Instance.CapabilityManifest.TryGetForColumn("OWNERS", "  HIRING_RATE_PERCENT ", out CapabilityDeclaration? hireRateDecl));
        Assert.NotNull(hireRateDecl);
        Assert.Equal(CapabilityCatalog.ColumnOwnerHireRate, hireRateDecl.Id);
        Assert.Equal(CapabilityAvailability.Public, hireRateDecl.Availability);

        Assert.True(NafezlySource.Instance.CapabilityManifest.TryGetForColumn("projects", "client_meta", out CapabilityDeclaration? countryDecl));
        Assert.NotNull(countryDecl);
        Assert.Equal(CapabilityCatalog.ColumnOwnerCountry, countryDecl.Id);
        Assert.Equal(CapabilityAvailability.Public, countryDecl.Availability);

        Assert.False(MostaqlSource.Instance.CapabilityManifest.TryGetForColumn("", "project_type", out _));
        Assert.False(MostaqlSource.Instance.CapabilityManifest.TryGetForColumn("projects", "nonexistent_col", out _));
    }

    [Fact]
    public void Mostaql_and_nafezly_descriptors_expose_verified_capabilities_currency_and_schema_links()
    {
        MostaqlSource mostaql = MostaqlSource.Instance;
        NafezlySource nafezly = NafezlySource.Instance;

        Assert.Equal("USD", mostaql.CurrencyIsoCode);
        Assert.Equal("USD", nafezly.CurrencyIsoCode);
        Assert.Equal(20, CapabilityCatalog.BaselineDefinitions.Count);

        // Mostaql specifics
        Assert.False(mostaql.CapabilityManifest.IsSupported(CapabilityCatalog.BidderProfiles));
        Assert.False(mostaql.CapabilityManifest.IsSupported(CapabilityCatalog.BidderPriceAndDuration));
        Assert.False(mostaql.CapabilityManifest.IsSupported(CapabilityCatalog.ColumnExecutorName));
        Assert.False(mostaql.CapabilityManifest.IsSupported(CapabilityCatalog.CatalogServices));
        Assert.False(mostaql.CapabilityManifest.IsSupported(CapabilityCatalog.ColumnOwnerCountry));
        Assert.True(mostaql.CapabilityManifest.IsSupported(CapabilityCatalog.Attachments));
        Assert.True(mostaql.CapabilityManifest.IsSupported(CapabilityCatalog.ColumnOwnerHireRate));
        Assert.Contains(mostaql.CapabilityManifest.ExclusiveDeclarations, d => d.Id == CapabilityCatalog.ColumnProjectType);
        Assert.Contains(mostaql.CapabilityManifest.ExclusiveDeclarations, d => d.Id == CapabilityCatalog.ColumnRenewalPeriod);
        Assert.Contains(mostaql.CapabilityManifest.ExclusiveDeclarations, d => d.Id == CapabilityCatalog.LifecycleAutoClose21d);

        // Nafezly specifics
        Assert.True(nafezly.CapabilityManifest.IsSupported(CapabilityCatalog.BidderProfiles));
        Assert.Equal(
            CapabilityAvailability.AuthenticatedOnly,
            nafezly.CapabilityManifest.Find(CapabilityCatalog.BidderPriceAndDuration)?.Availability);
        Assert.True(nafezly.CapabilityManifest.IsSupported(CapabilityCatalog.BidderPriceAndDuration));
        Assert.False(nafezly.CapabilityManifest.IsSupported(CapabilityCatalog.Attachments));
        Assert.False(nafezly.CapabilityManifest.IsSupported(CapabilityCatalog.ColumnProjectType));
        Assert.False(nafezly.CapabilityManifest.IsSupported(CapabilityCatalog.ColumnRenewalPeriod));
        Assert.False(nafezly.CapabilityManifest.IsSupported(CapabilityCatalog.ColumnOwnerHireRate));
        Assert.True(nafezly.CapabilityManifest.IsSupported(CapabilityCatalog.ColumnOwnerCountry));
        Assert.Contains(nafezly.CapabilityManifest.ExclusiveDeclarations, d => d.Id == CapabilityCatalog.ColumnExecutorName);
        Assert.Contains(nafezly.CapabilityManifest.ExclusiveDeclarations, d => d.Id == CapabilityCatalog.CatalogServices);

        // SchemaMap linkage
        Assert.Contains(mostaql.SchemaMap, s => s.Key == "project_type" && s.RequiredCapability == CapabilityCatalog.ColumnProjectType);
        Assert.Contains(nafezly.SchemaMap, s => s.Key == "executor_name" && s.RequiredCapability == CapabilityCatalog.ColumnExecutorName);
    }

    [Fact]
    public void Evaluator_computes_full_partial_and_unavailable_coverage_with_suggestions()
    {
        ISourceDescriptor[] allSources = [MostaqlSource.Instance, NafezlySource.Instance];

        CapabilityEvaluation fullPulse = CapabilityEvaluator.Evaluate(
            allSources,
            CapabilityCatalog.MarketPulse,
            allSources);
        Assert.Equal(CapabilityCoverageMode.Full, fullPulse.CoverageMode);
        Assert.Equal(2, fullPulse.SupportedSources.Count);
        Assert.Empty(fullPulse.UnsupportedSources);
        Assert.Empty(fullPulse.SuggestedSourcesToAdd);

        CapabilityEvaluation partialBidders = CapabilityEvaluator.Evaluate(
            allSources,
            CapabilityCatalog.BidderProfiles,
            allSources);
        Assert.Equal(CapabilityCoverageMode.Partial, partialBidders.CoverageMode);
        Assert.Single(partialBidders.SupportedSources, s => s.Id == NafezlySource.Instance.Id);
        UnsupportedCapabilitySource unsupportedMostaql = Assert.Single(partialBidders.UnsupportedSources);
        Assert.Equal(MostaqlSource.Instance.Id, unsupportedMostaql.Source.Id);
        Assert.Contains("bidder", unsupportedMostaql.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.False(string.IsNullOrWhiteSpace(unsupportedMostaql.Workaround));
        Assert.Empty(partialBidders.SuggestedSourcesToAdd);

        CapabilityEvaluation unavailableBiddersOnMostaql = CapabilityEvaluator.Evaluate(
            [MostaqlSource.Instance],
            CapabilityCatalog.BidderProfiles,
            allSources);
        Assert.Equal(CapabilityCoverageMode.Unavailable, unavailableBiddersOnMostaql.CoverageMode);
        Assert.Empty(unavailableBiddersOnMostaql.SupportedSources);
        Assert.Single(unavailableBiddersOnMostaql.UnsupportedSources);
        ISourceDescriptor suggested = Assert.Single(unavailableBiddersOnMostaql.SuggestedSourcesToAdd);
        Assert.Equal(NafezlySource.Instance.Id, suggested.Id);

        CapabilityEvaluation unavailableAttachmentsOnNafezly = CapabilityEvaluator.Evaluate(
            [NafezlySource.Instance],
            CapabilityCatalog.Attachments,
            allSources);
        Assert.Equal(CapabilityCoverageMode.Unavailable, unavailableAttachmentsOnNafezly.CoverageMode);
        ISourceDescriptor suggestedMostaql = Assert.Single(unavailableAttachmentsOnNafezly.SuggestedSourcesToAdd);
        Assert.Equal(MostaqlSource.Instance.Id, suggestedMostaql.Id);
    }

    [Theory]
    [InlineData(FeatureSurface.MauiDesktop)]
    [InlineData(FeatureSurface.MauiAndroid)]
    [InlineData(FeatureSurface.AdminWeb)]
    public void Evaluator_with_flag_honors_feature_flag_state_across_surfaces(FeatureSurface surface)
    {
        ISourceDescriptor[] allSources = [MostaqlSource.Instance, NafezlySource.Instance];

        var enabledEvaluator = new FeatureFlagEvaluator(
            surface,
            runtimeOverrides: new Dictionary<string, bool>(StringComparer.Ordinal)
            {
                [FeatureFlags.CoreBidHistory] = true,
            },
            readEnv: static _ => null);

        CapabilityEvaluation whenEnabled = CapabilityEvaluator.EvaluateWithFlag(
            allSources,
            CapabilityCatalog.BidderProfiles,
            allSources,
            enabledEvaluator,
            FeatureFlags.CoreBidHistory,
            surface);
        Assert.Equal(CapabilityCoverageMode.Partial, whenEnabled.CoverageMode);
        Assert.Single(whenEnabled.SupportedSources);

        var disabledEvaluator = new FeatureFlagEvaluator(
            surface,
            runtimeOverrides: new Dictionary<string, bool>(StringComparer.Ordinal)
            {
                [FeatureFlags.CoreBidHistory] = false,
            },
            readEnv: static _ => null);

        CapabilityEvaluation whenDisabled = CapabilityEvaluator.EvaluateWithFlag(
            allSources,
            CapabilityCatalog.BidderProfiles,
            allSources,
            disabledEvaluator,
            FeatureFlags.CoreBidHistory,
            surface);
        Assert.Equal(CapabilityCoverageMode.Unavailable, whenDisabled.CoverageMode);
        Assert.Empty(whenDisabled.SupportedSources);
        Assert.Empty(whenDisabled.UnsupportedSources);
        Assert.Empty(whenDisabled.SuggestedSourcesToAdd);

        CapabilityEvaluation whenBlankKey = CapabilityEvaluator.EvaluateWithFlag(
            allSources,
            CapabilityCatalog.MarketPulse,
            allSources,
            disabledEvaluator,
            "   ",
            surface);
        Assert.Equal(CapabilityCoverageMode.Full, whenBlankKey.CoverageMode);
    }

    [Fact]
    public void Build_parity_report_computes_dynamic_summaries_and_rows()
    {
        ParityReport report = CapabilityEvaluator.BuildParityReport(
            [MostaqlSource.Instance, NafezlySource.Instance]);

        Assert.Equal(2, report.Sources.Count);
        Assert.Equal(CapabilityCatalog.BaselineDefinitions.Count, report.Rows.Count);
        Assert.All(report.Rows, row => Assert.True(row.IsBaseline));

        ParitySourceSummary mostaqlSummary = Assert.Single(report.Sources, s => s.SourceId == MostaqlSource.Instance.Id);
        ParitySourceSummary nafezlySummary = Assert.Single(report.Sources, s => s.SourceId == NafezlySource.Instance.Id);

        Assert.Equal(report.Rows.Count, mostaqlSummary.HaveCount + mostaqlSummary.HaveMoreCount + mostaqlSummary.HaveNotCount);
        Assert.Equal(report.Rows.Count, nafezlySummary.HaveCount + nafezlySummary.HaveMoreCount + nafezlySummary.HaveNotCount);
        Assert.Equal(3, mostaqlSummary.HaveMoreCount); // project_type, renewal_period, auto_close_21d
        Assert.Equal(5, mostaqlSummary.HaveNotCount);  // bidder_profiles, price_and_duration, catalog_services, executor_name, owner_country
        Assert.Equal(75, mostaqlSummary.BaselineCoveragePercent); // 15 / 20 = 75%

        Assert.Equal(2, nafezlySummary.HaveMoreCount); // catalog_services, executor_name
        Assert.Equal(5, nafezlySummary.HaveNotCount);  // attachments, project_type, renewal_period, owner_hire_rate, auto_close_21d
        Assert.Equal(75, nafezlySummary.BaselineCoveragePercent); // 15 / 20 = 75%

        ParityMatrixRow marketPulseRow = Assert.Single(report.Rows, r => r.Id == CapabilityCatalog.MarketPulse);
        Assert.True(marketPulseRow.IsFullParity);
        Assert.False(marketPulseRow.HasGap);
        Assert.False(marketPulseRow.IsExclusive);
        Assert.Equal("/admin/overview", marketPulseRow.AdminRoute);

        ParityMatrixRow projectTypeRow = Assert.Single(report.Rows, r => r.Id == CapabilityCatalog.ColumnProjectType);
        Assert.False(projectTypeRow.IsFullParity);
        Assert.True(projectTypeRow.HasGap);
        Assert.True(projectTypeRow.IsExclusive);
        Assert.Equal(CapabilityGranularity.Column, projectTypeRow.Granularity);
    }

    [Fact]
    public void Lexicon_resolver_returns_native_single_source_terms_and_neutral_multi_source_terms()
    {
        ResolvedTerm mostaqlPerformer = LexiconResolver.Resolve(SemanticTerm.Performer, [MostaqlSource.Instance]);
        Assert.True(mostaqlPerformer.IsNative);
        Assert.Equal(MostaqlSource.Instance.Id, mostaqlPerformer.NativeSourceId);
        Assert.Equal("مستقل", mostaqlPerformer.Form.SingularAr);
        Assert.Equal("Freelancer", mostaqlPerformer.Form.SingularEn);

        ResolvedTerm nafezlyPerformer = LexiconResolver.Resolve(SemanticTerm.Performer, [NafezlySource.Instance]);
        Assert.True(nafezlyPerformer.IsNative);
        Assert.Equal(NafezlySource.Instance.Id, nafezlyPerformer.NativeSourceId);
        Assert.Equal("منفّذ", nafezlyPerformer.Form.SingularAr);
        Assert.Equal("Executor", nafezlyPerformer.Form.SingularEn);

        ResolvedTerm combinedPerformer = LexiconResolver.Resolve(
            SemanticTerm.Performer,
            [MostaqlSource.Instance, NafezlySource.Instance]);
        Assert.False(combinedPerformer.IsNative);
        Assert.Null(combinedPerformer.NativeSourceId);
        Assert.Equal(SourceLexicon.Neutral.Resolve(SemanticTerm.Performer), combinedPerformer.Form);
        Assert.Equal("مستقل", combinedPerformer.PerSourceForms[MostaqlSource.Instance.Id].SingularAr);
        Assert.Equal("منفّذ", combinedPerformer.PerSourceForms[NafezlySource.Instance.Id].SingularAr);

        ResolvedTerm emptySelection = LexiconResolver.Resolve(SemanticTerm.WorkItem, []);
        Assert.False(emptySelection.IsNative);
        Assert.Null(emptySelection.NativeSourceId);
        Assert.Equal(SourceLexicon.Neutral.Resolve(SemanticTerm.WorkItem), emptySelection.Form);
        Assert.Empty(emptySelection.PerSourceForms);

        // Partial lexicon falls back to Neutral for omitted terms
        var partialLexicon = new SourceLexicon(
            new Dictionary<SemanticTerm, TermForm>
            {
                [SemanticTerm.Offer] = new("مقترح", "مقترحات", "Proposal", "Proposals"),
            });
        Assert.Equal("مقترح", partialLexicon.Resolve(SemanticTerm.Offer).SingularAr);
        Assert.Equal(SourceLexicon.Neutral.Resolve(SemanticTerm.Budget), partialLexicon.Resolve(SemanticTerm.Budget));
    }

    [Fact]
    public void Third_mock_platform_plugs_into_capabilities_parity_and_lexicon_with_zero_engine_edits()
    {
        var thirdSource = new FakeUpworkStyleSource();
        ISourceDescriptor[] allThree = [MostaqlSource.Instance, NafezlySource.Instance, thirdSource];

        // Default ISourceDescriptor properties work, and overridden CurrencyIsoCode/Manifest/Lexicon take effect
        Assert.Equal("USD", thirdSource.CurrencyIsoCode);
        Assert.True(thirdSource.CapabilityManifest.IsSupported(CapabilityCatalog.BidderProfiles));
        Assert.True(thirdSource.CapabilityManifest.IsSupported(FakeUpworkStyleSource.ConnectsCost));
        Assert.True(thirdSource.CapabilityManifest.TryGetForColumn("upwork_meta", "connects_required", out CapabilityDeclaration? customCol));
        Assert.Equal(FakeUpworkStyleSource.ConnectsCost, customCol?.Id);

        // CapabilityEvaluator suggests both Nafezly and thirdSource when evaluating BidderProfiles on Mostaql alone
        CapabilityEvaluation evaluation = CapabilityEvaluator.Evaluate(
            [MostaqlSource.Instance],
            CapabilityCatalog.BidderProfiles,
            allThree);
        Assert.Equal(CapabilityCoverageMode.Unavailable, evaluation.CoverageMode);
        Assert.Equal(2, evaluation.SuggestedSourcesToAdd.Count);
        Assert.Contains(evaluation.SuggestedSourcesToAdd, s => s.Id == NafezlySource.Instance.Id);
        Assert.Contains(evaluation.SuggestedSourcesToAdd, s => s.Id == thirdSource.Id);

        // BuildParityReport dynamically appends thirdSource and its non-baseline exclusive capability row
        ParityReport report = CapabilityEvaluator.BuildParityReport(allThree);
        Assert.Equal(3, report.Sources.Count);
        Assert.Equal(CapabilityCatalog.BaselineDefinitions.Count + 1, report.Rows.Count);

        ParityMatrixRow customRow = Assert.Single(report.Rows, r => r.Id == FakeUpworkStyleSource.ConnectsCost);
        Assert.False(customRow.IsBaseline);
        Assert.True(customRow.IsExclusive);
        Assert.False(customRow.IsFullParity);
        Assert.True(customRow.HasGap);
        Assert.Equal(CapabilityAvailability.Exclusive, customRow.AvailabilityBySource[thirdSource.Id]);
        Assert.Equal(CapabilityAvailability.Unsupported, customRow.AvailabilityBySource[MostaqlSource.Instance.Id]);
        Assert.Equal(CapabilityAvailability.Unsupported, customRow.AvailabilityBySource[NafezlySource.Instance.Id]);

        ParitySourceSummary thirdSummary = Assert.Single(report.Sources, s => s.SourceId == thirdSource.Id);
        Assert.Equal(report.Rows.Count, thirdSummary.HaveCount + thirdSummary.HaveMoreCount + thirdSummary.HaveNotCount);
        Assert.Equal(1, thirdSummary.HaveMoreCount);

        // LexiconResolver picks up thirdSource's native terms when alone and falls back to Neutral when combined
        ResolvedTerm nativeThird = LexiconResolver.Resolve(SemanticTerm.Performer, [thirdSource]);
        Assert.True(nativeThird.IsNative);
        Assert.Equal(thirdSource.Id, nativeThird.NativeSourceId);
        Assert.Equal("Talent", nativeThird.Form.SingularEn);

        ResolvedTerm omittedTerm = LexiconResolver.Resolve(SemanticTerm.AwardedStatus, [thirdSource]);
        Assert.False(omittedTerm.IsNative);
        Assert.Equal(SourceLexicon.Neutral.Resolve(SemanticTerm.AwardedStatus), omittedTerm.Form);

        ResolvedTerm multiWithThird = LexiconResolver.Resolve(SemanticTerm.Performer, allThree);
        Assert.False(multiWithThird.IsNative);
        Assert.Equal("Talent", multiWithThird.PerSourceForms[thirdSource.Id].SingularEn);
    }

    [Fact]
    public void Field_catalog_covers_all_18_standard_fields_and_drives_source_schema_maps()
    {
        Assert.Equal(18, FieldKey.AllStandardFields.Count);

        var structuralKeys = new HashSet<FieldKey>
        {
            FieldKey.Title,
            FieldKey.Description,
            FieldKey.Skills,
            FieldKey.Attachments,
        };

        for (int i = 0; i < FieldKey.AllStandardFields.Count; i++)
        {
            FieldKey key = FieldKey.AllStandardFields[i];
            FieldSpec spec = FieldCatalog.Standard(key, i);

            Assert.Equal(key, spec.TypedKey);
            Assert.Equal(key.Value, spec.Key);
            Assert.Equal(i, spec.Order);
            Assert.Equal(key == FieldKey.Budget, spec.IsMoney);
            Assert.Equal(key == FieldKey.ExecutorName, spec.RequiresExecutorInfo);

            if (structuralKeys.Contains(key))
            {
                Assert.Null(spec.LabelKey);
                Assert.Null(spec.LabelAr);
                Assert.Null(spec.Resolve);
                Assert.Equal(key.Value, spec.ResolveLabel(LanguageTag.English));
            }
            else
            {
                LabelKey expectedLabelKey = LabelKey.From($"field.{key.Value}");
                Assert.Equal(expectedLabelKey, spec.LabelKey);
                Assert.NotNull(spec.Resolve);
                Assert.Equal(
                    LanguageDictionaryService.Default.ResolveLabel(expectedLabelKey, LanguageTag.Arabic),
                    spec.LabelAr);
                Assert.Equal(
                    LanguageDictionaryService.Default.ResolveLabel(expectedLabelKey, LanguageTag.English),
                    spec.ResolveLabel(LanguageTag.English));
            }
        }

        FieldSpec overridden = FieldCatalog.Standard(
            FieldKey.Budget,
            order: 3,
            labelKeyOverride: LabelKey.From("cap.economics"));
        Assert.Equal("الاقتصاد والتسعير", overridden.LabelAr);
        Assert.Equal("Economics & Pricing", overridden.ResolveLabel(LanguageTag.English));
        Assert.Throws<ArgumentException>(() => FieldCatalog.Standard(FieldKey.From("unknown_field"), 0));

        // Mostaql and Nafezly SchemaMaps preserve exact field order and extractors via FieldCatalog
        Assert.Equal(17, MostaqlSource.Instance.SchemaMap.Count);
        Assert.Equal(10, NafezlySource.Instance.SchemaMap.Count);
        Assert.Equal("budget", MostaqlSource.Instance.SchemaMap[5].Key);
        Assert.True(MostaqlSource.Instance.SchemaMap[5].IsMoney);
        Assert.Equal("executor_name", NafezlySource.Instance.SchemaMap[9].Key);
        Assert.True(NafezlySource.Instance.SchemaMap[9].RequiresExecutorInfo);
        Assert.Equal(CapabilityCatalog.ColumnExecutorName, NafezlySource.Instance.SchemaMap[9].RequiredCapability);

        var sampleDetails = new ProjectDetails
        {
            ProjectStatus = "مفتوح",
            Budget = "$100 - $200",
            DeliveryDays = 5,
            ProposalCount = 3,
            ExecutorName = "المنفذ التجريبي",
            Owner = new Owner { Name = "صاحب", HiringRatePercent = 85 },
        };
        Assert.Equal("$100 - $200", MostaqlSource.Instance.SchemaMap[5].Resolve!(sampleDetails));
        Assert.Equal("85%", MostaqlSource.Instance.SchemaMap[13].Resolve!(sampleDetails));
        Assert.Equal("المنفذ التجريبي", NafezlySource.Instance.SchemaMap[9].Resolve!(sampleDetails));
    }

    [Fact]
    public void Term_form_and_lexicon_resolver_support_multi_language_fallback_chains()
    {
        var baseForm = new TermForm("مستقل", "مستقلون", "Freelancer", "Freelancers");
        TermForm extended = baseForm
            .WithTranslation(LanguageTag.From("cs"), new LocalizedTerm("Odborník", "Odborníci"))
            .WithTranslation(LanguageTag.From("fr-ca"), new LocalizedTerm("Pigiste CA", "Pigistes CA"));

        // Original remains unchanged and value equality holds across identical maps
        Assert.Equal(2, baseForm.Translations.Count);
        Assert.Equal(4, extended.Translations.Count);
        Assert.Equal(baseForm, new TermForm("مستقل", "مستقلون", "Freelancer", "Freelancers"));
        Assert.Equal(baseForm.GetHashCode(), new TermForm("مستقل", "مستقلون", "Freelancer", "Freelancers").GetHashCode());

        // Fallback chain: cs-cz -> cs -> en
        LocalizedTerm czechRegional = extended.ResolveFor(LanguageTag.From("cs-CZ"));
        Assert.Equal("Odborník", czechRegional.Singular);
        Assert.Equal("Odborníci", czechRegional.Plural);

        LocalizedTerm unknownToEnglish = extended.ResolveFor(LanguageTag.From("ja-JP"));
        Assert.Equal("Freelancer", unknownToEnglish.Singular);

        // Non-English-first custom dictionary without English falls back to first translation
        var onlyGerman = new TermForm(
            new Dictionary<LanguageTag, LocalizedTerm>
            {
                [LanguageTag.From("de")] = new("Freiberufler", "Freiberufler"),
            });
        Assert.Equal("Freiberufler", onlyGerman.ResolveFor(LanguageTag.From("es")).Singular);

        // LexiconResolver localized overload tracks Matched language, IsNative, and PerSourceForms
        ResolvedLocalizedTerm multiLocalized = LexiconResolver.Resolve(
            SemanticTerm.Performer,
            [MostaqlSource.Instance, NafezlySource.Instance],
            LanguageTag.From("en-US"));
        Assert.False(multiLocalized.IsNative);
        Assert.Null(multiLocalized.NativeSourceId);
        Assert.Equal(LanguageTag.English, multiLocalized.ResolvedLanguage);
        Assert.Equal("Performer", multiLocalized.Form.Singular);
        Assert.Equal("Freelancer", multiLocalized.PerSourceForms[MostaqlSource.Instance.Id].Singular);
        Assert.Equal("Executor", multiLocalized.PerSourceForms[NafezlySource.Instance.Id].Singular);

        ResolvedLocalizedTerm singleArabic = LexiconResolver.Resolve(
            SemanticTerm.WorkItem,
            [MostaqlSource.Instance],
            LanguageTag.From("ar-EG"));
        Assert.True(singleArabic.IsNative);
        Assert.Equal(MostaqlSource.Instance.Id, singleArabic.NativeSourceId);
        Assert.Equal(LanguageTag.Arabic, singleArabic.ResolvedLanguage);
        Assert.Equal("مشروع", singleArabic.Form.Singular);
    }

    [Fact]
    public void Schema_column_ref_capability_catalog_and_budget_band_profile_resolve_typed_labels()
    {
        // SchemaColumnRef lookup overload on SourceCapabilityManifest
        var execColRef = new SchemaColumnRef("projects", "executor_name");
        Assert.True(NafezlySource.Instance.CapabilityManifest.TryGetForColumn(execColRef, out CapabilityDeclaration? execDecl));
        Assert.NotNull(execDecl);
        Assert.Equal(execColRef, execDecl.ColumnRef);
        Assert.Equal(AdminPageKey.Lifecycle, execDecl.PageKey);
        Assert.Equal(LabelKey.From("cap.award_outcomes.executor_name"), execDecl.LabelKey);
        Assert.Equal("Awarded Executor Name", execDecl.ResolveLabel(LanguageTag.English));
        Assert.Equal("اسم المنفّذ الفائز", execDecl.ResolveLabel(LanguageTag.Arabic));
        Assert.False(NafezlySource.Instance.CapabilityManifest.TryGetForColumn(default(SchemaColumnRef), out _));

        // CapabilityCatalog baseline declarations match BuiltInLanguagePacks 1-to-1
        foreach (CapabilityDeclaration baseline in CapabilityCatalog.BaselineDefinitions)
        {
            LabelKey expectedKey = LabelKey.From($"cap.{baseline.Id.Value}");
            Assert.Equal(expectedKey, baseline.LabelKey);
            Assert.NotNull(baseline.PageKey);
            Assert.Equal(
                LanguageDictionaryService.Default.ResolveLabel(expectedKey, LanguageTag.English),
                baseline.LabelEn);
            Assert.Equal(
                LanguageDictionaryService.Default.ResolveLabel(expectedKey, LanguageTag.Arabic),
                baseline.LabelAr);
        }

        // BudgetBandProfile.ResolveLabel resolves both string and BudgetBandKey in ar/en
        Assert.Equal("<100", BudgetBandProfile.ResolveLabel("lt_100", LanguageTag.English));
        Assert.Equal("أقل من 100", BudgetBandProfile.ResolveLabel("lt_100", LanguageTag.Arabic));
        Assert.Equal("100–499", BudgetBandProfile.ResolveLabel(BudgetBandKey.Band100To499, LanguageTag.English));
        Assert.Equal("500 - 999", BudgetBandProfile.ResolveLabel(BudgetBandKey.Band500To999, LanguageTag.Arabic));
        Assert.Equal("1000+", BudgetBandProfile.ResolveLabel(BudgetBandKey.Gte1000, LanguageTag.English));
        Assert.Equal("unknown_band", BudgetBandProfile.ResolveLabel("unknown_band", LanguageTag.English));
        Assert.Equal(string.Empty, BudgetBandProfile.ResolveLabel("   ", LanguageTag.English));

        // DetailSchemaRenderer section localization and ISourceDescriptor typed defaults
        Assert.Equal("Project Card", DetailSchemaRenderer.SectionTitle("project", LanguageTag.English));
        Assert.Equal("بطاقة المشروع", DetailSchemaRenderer.SectionTitleAr("project"));
        Assert.Equal("custom_section", DetailSchemaRenderer.SectionTitle("custom_section", LanguageTag.English));

        ISourceDescriptor mostaqlDescriptor = MostaqlSource.Instance;
        Assert.Equal(CurrencyIso.Usd, mostaqlDescriptor.Currency);
        Assert.Equal(LanguageTag.Arabic, mostaqlDescriptor.PrimaryLanguage);
        Assert.Empty(mostaqlDescriptor.LanguagePacks);
    }

    private sealed class FakeUpworkStyleSource : ISourceDescriptor
    {
        public static CapabilityId ConnectsCost { get; } = CapabilityId.From("sniper_scoring.connects_cost");

        public SourceId Id { get; } = SourceId.From("upwork-mock");
        public string DisplayNameAr => "أبوورك";
        public string DisplayNameLatin => "UpworkMock";
        public string Domain => "upwork.example.invalid";
        public string RailGlyph => "أ";
        public string RailIconImageName => "icon_upwork_mock";
        public string ToastBannerImageName => "banner_upwork_mock";
        public BrandTokenSet Brands { get; } = new("#14A800", "#108A00", "#EEF9EC", "#ffffff", "#14A800", "#4ADE80", "#4ADE80", "#4ADE80", "#244ADE80", "#052E16");
        public int DefaultRequestsPerMinute => 4;
        public string CurrencySuffix => "$";
        public string CurrencyIsoCode => "USD";
        public string? OwnerFallbackMeta => null;
        public SourceCapabilities Capabilities { get; } = new(false, false, false, HasBidderRows: true);
        public ParseProfile Profile => MostaqlSource.Instance.Profile;
        public SelectorMap Selectors => MostaqlSource.Instance.Selectors;
        public IReadOnlyList<FieldSpec> SchemaMap { get; } = [];
        public string CookieSecretKey => "cookie_upwork_mock";
        public string? SessionCookieName => null;
        public string LegacyCookieSecretKey => string.Empty;
        public string LegacyCookieEnvInlineVar => "MOSTAQLK_COOKIE_UPWORK_MOCK";
        public string LegacyCookieEnvFileVar => "MOSTAQLK_COOKIE_UPWORK_MOCK_FILE";
        public string SettingsContainerId => "upwork-mock";
        public string UserAgent => MostaqlSource.Instance.UserAgent;
        public string AcceptHeader => MostaqlSource.Instance.AcceptHeader;
        public string AcceptLanguageHeader => MostaqlSource.Instance.AcceptLanguageHeader;
        public long InternalIdBand => 2_000_000_000_000;
        public IReadOnlyList<FilterFacetSpec> FilterFacets => [];

        public SourceCapabilityManifest CapabilityManifest { get; } = new(
        [
            CapabilityCatalog.ForSource(CapabilityCatalog.MarketPulse, CapabilityAvailability.Public),
            CapabilityCatalog.ForSource(CapabilityCatalog.BidderProfiles, CapabilityAvailability.Public),
            CapabilityCatalog.ForSource(CapabilityCatalog.BidderPriceAndDuration, CapabilityAvailability.Public),
            new CapabilityDeclaration(
                ConnectsCost,
                "Connects Bid Cost",
                "تكلفة نقاط التقديم",
                CapabilityGranularity.Column,
                CapabilityAvailability.Exclusive,
                SchemaTable: "upwork_meta",
                SchemaColumn: "connects_required",
                AdminRoute: "/admin/scoring"),
        ]);

        public SourceLexicon Lexicon { get; } = new(
            new Dictionary<SemanticTerm, TermForm>
            {
                [SemanticTerm.Performer] = new("موهبة", "مواهب", "Talent", "Talents"),
                [SemanticTerm.WorkItem] = new("وظيفة", "وظائف", "Job Post", "Job Posts"),
            });

        public string BuildQueryFromFacets(IReadOnlyDictionary<string, IReadOnlyList<string>> selections) => string.Empty;

        public IReadOnlyDictionary<string, IReadOnlyList<string>> ParseFacetSelection(string? queryParams) =>
            new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);

        public string BuildListingUrl(string? queryParams) => "https://upwork.example.invalid/jobs";

        public string BuildProjectUrl(long siteProjectId) => $"https://upwork.example.invalid/jobs/{siteProjectId}";

        public string BuildAbsoluteUrl(string pathOrUrl) => pathOrUrl;

        public bool IsSameSiteUrl(string url) => url.Contains(Domain, StringComparison.OrdinalIgnoreCase);
    }
}
