using MostaqlK.Core.Business;
using MostaqlK.Core.Capabilities;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Core.Languages;
using MostaqlK.Core.Parsing;
using MostaqlK.Core.Sources;
using MostaqlK.Core.Terminology;
using MostaqlK.Features.Projects.ViewModels;
using MostaqlK.Models;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Sources.Nafezly;
using MostaqlK.TestSupport.Generators;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.Types.Shapes;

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

        Assert.Equal("bidder_profiles", feature.ToString());
        Assert.Equal("bidder_profiles.price_and_duration", micro.ToString());
        Assert.Equal("award_outcomes.executor_name", column.ToString());

        Assert.Null(feature.Parent);
        Assert.Equal(feature, micro.Parent);
        Assert.True(micro.IsChildOf(feature).Value);
        Assert.False(feature.IsChildOf(micro).Value);
        Assert.Equal(parentAward, column.Parent);
        Assert.True(column.IsChildOf(parentAward).Value);

        CapabilityId mixedCase = CapabilityId.From(PlainString.From("  Bidder_Profiles.Price_And_Duration  "));
        Assert.Equal(micro, mixedCase);
        Assert.True(CapabilityId.TryFrom(PlainString.From("  MARKET_PULSE "), out CapabilityId parsed));
        Assert.Equal(CapabilityCatalog.MarketPulse, parsed);

        Assert.False(CapabilityId.TryFrom(PlainString.From(null), out _));
        Assert.False(CapabilityId.TryFrom(PlainString.From("   "), out _));
        Assert.Throws<ArgumentException>(() => CapabilityId.From(PlainString.From("   ")));
        Assert.Equal(string.Empty, default(CapabilityId).ToString());
        Assert.Null(default(CapabilityId).Parent);
        Assert.False(default(CapabilityId).IsChildOf(feature).Value);
    }

    [Fact]
    public void Capability_id_supports_arbitrary_depth_and_never_confuses_underscores_with_dots()
    {
        // Ring 1: the dot-path grammar is depth-unbounded — 1/2/4/6 segments all parse.
        CapabilityId d1 = CapabilityId.From(PlainString.From("orders"));
        CapabilityId d2 = CapabilityId.From(PlainString.From("orders.list"));
        CapabilityId d4 = CapabilityId.From(PlainString.From("orders.list.fulfillment.ship"));
        CapabilityId d6 = CapabilityId.From(PlainString.From("a.b.c.d.e.f"));

        Assert.Equal("orders", d1.ToString());
        Assert.Equal("orders.list", d2.ToString());
        Assert.Equal("orders.list.fulfillment.ship", d4.ToString());
        Assert.Equal("a.b.c.d.e.f", d6.ToString());

        // Parent chains walk one segment at a time at ANY depth.
        Assert.Equal(d2, d4.Parent?.Parent);
        Assert.True(d6.IsChildOf(CapabilityId.From(PlainString.From("a.b"))).Value);
        Assert.False(d6.IsChildOf(CapabilityId.From(PlainString.From("a.b.c.d.e.f.g"))).Value);
        Assert.False(d1.IsChildOf(d1).Value); // strict descendant only

        // Boundary: 'order' is NOT an ancestor of 'order_fulfillment' — the
        // underscore is inside one segment; only '.' delimits hierarchy.
        CapabilityId order = CapabilityId.From(PlainString.From("order"));
        CapabilityId orderFulfillment = CapabilityId.From(PlainString.From("order_fulfillment"));
        CapabilityId orderFulfillmentDetail = CapabilityId.From(PlainString.From("order_fulfillment.detail"));

        Assert.NotEqual(order, orderFulfillment);
        Assert.False(orderFulfillment.IsChildOf(order).Value);
        Assert.False(orderFulfillmentDetail.IsChildOf(order).Value);
        Assert.Equal(orderFulfillment, orderFulfillmentDetail.Parent);

        // Mixed case normalizes to lowercase before the grammar check.
        Assert.True(CapabilityId.TryFrom(PlainString.From("Orders.List"), out CapabilityId cased));
        Assert.Equal("orders.list", cased.ToString());

        // Malformed depths still fail the grammar.
        Assert.False(CapabilityId.TryFrom(PlainString.From("orders..list"), out _));
        Assert.False(CapabilityId.TryFrom(PlainString.From(".orders"), out _));
        Assert.False(CapabilityId.TryFrom(PlainString.From("orders list"), out _));
        Assert.False(CapabilityId.TryFrom(PlainString.From("orders-list"), out _));
    }

    [Fact]
    public void Source_capability_manifest_enforces_uniqueness_and_resolves_by_id_and_schema_column()
    {
        Assert.Empty(SourceCapabilityManifest.Empty.Declarations);
        Assert.False(SourceCapabilityManifest.Empty.IsSupported(CapabilityCatalog.MarketPulse).Value);

        Assert.Throws<ArgumentException>(() => new SourceCapabilityManifest(
        [
            CapabilityCatalog.ForSource(CapabilityCatalog.MarketPulse, CapabilityAvailability.Public),
            CapabilityCatalog.ForSource(CapabilityCatalog.MarketPulse, CapabilityAvailability.Unsupported),
        ]));

        Assert.Throws<ArgumentException>(() => new SourceCapabilityManifest(
        [
            new CapabilityDeclaration(
                CapabilityId.From(PlainString.From("custom.one")),
                NonEmptyString.From(PlainString.From("One")),
                NonEmptyString.From(PlainString.From("واحد")),
                CapabilityGranularity.Column,
                CapabilityAvailability.Public,
                columnRef: new SchemaColumnRef(
                    TableName.From(PlainString.From("projects")),
                    ColumnName.From(PlainString.From("executor_name")))),
            new CapabilityDeclaration(
                CapabilityId.From(PlainString.From("custom.two")),
                NonEmptyString.From(PlainString.From("Two")),
                NonEmptyString.From(PlainString.From("اثنان")),
                CapabilityGranularity.Column,
                CapabilityAvailability.Public,
                columnRef: new SchemaColumnRef(
                    TableName.From(PlainString.From("PROJECTS")),
                    ColumnName.From(PlainString.From("  Executor_Name ")))),
        ]));

        Assert.True(NafezlySource.Instance.CapabilityManifest.TryGetForColumn(
            new SchemaColumnRef(TableName.From(PlainString.From("projects")), ColumnName.From(PlainString.From("executor_name"))),
            out CapabilityDeclaration? executorDecl).Value);
        Assert.NotNull(executorDecl);
        Assert.Equal(CapabilityCatalog.ColumnExecutorName, executorDecl.Id);
        Assert.Equal(CapabilityAvailability.Exclusive, executorDecl.Availability);

        Assert.True(MostaqlSource.Instance.CapabilityManifest.TryGetForColumn(
            new SchemaColumnRef(TableName.From(PlainString.From("OWNERS")), ColumnName.From(PlainString.From("  HIRING_RATE_PERCENT "))),
            out CapabilityDeclaration? hireRateDecl).Value);
        Assert.NotNull(hireRateDecl);
        Assert.Equal(CapabilityCatalog.ColumnOwnerHireRate, hireRateDecl.Id);
        Assert.Equal(CapabilityAvailability.Public, hireRateDecl.Availability);

        Assert.True(NafezlySource.Instance.CapabilityManifest.TryGetForColumn(
            new SchemaColumnRef(TableName.From(PlainString.From("projects")), ColumnName.From(PlainString.From("client_meta"))),
            out CapabilityDeclaration? countryDecl).Value);
        Assert.NotNull(countryDecl);
        Assert.Equal(CapabilityCatalog.ColumnOwnerCountry, countryDecl.Id);
        Assert.Equal(CapabilityAvailability.Public, countryDecl.Availability);

        Assert.False(MostaqlSource.Instance.CapabilityManifest.TryGetForColumn(
            new SchemaColumnRef(TableName.From(PlainString.From("projects")), ColumnName.From(PlainString.From("nonexistent_col"))),
            out _).Value);
    }

    [Fact]
    public void Mostaql_and_nafezly_descriptors_expose_verified_capabilities_currency_and_schema_links()
    {
        MostaqlSource mostaql = MostaqlSource.Instance;
        NafezlySource nafezly = NafezlySource.Instance;

        Assert.Equal("USD", mostaql.CurrencyIsoCode.Value);
        Assert.Equal("USD", nafezly.CurrencyIsoCode.Value);
        Assert.Equal(20, CapabilityCatalog.BaselineDefinitions.Count);

        // Mostaql specifics
        Assert.False(mostaql.CapabilityManifest.IsSupported(CapabilityCatalog.BidderProfiles).Value);
        Assert.False(mostaql.CapabilityManifest.IsSupported(CapabilityCatalog.BidderPriceAndDuration).Value);
        Assert.False(mostaql.CapabilityManifest.IsSupported(CapabilityCatalog.ColumnExecutorName).Value);
        Assert.False(mostaql.CapabilityManifest.IsSupported(CapabilityCatalog.CatalogServices).Value);
        Assert.False(mostaql.CapabilityManifest.IsSupported(CapabilityCatalog.ColumnOwnerCountry).Value);
        Assert.True(mostaql.CapabilityManifest.IsSupported(CapabilityCatalog.Attachments).Value);
        Assert.True(mostaql.CapabilityManifest.IsSupported(CapabilityCatalog.ColumnOwnerHireRate).Value);
        Assert.Contains(mostaql.CapabilityManifest.ExclusiveDeclarations, d => d.Id == CapabilityCatalog.ColumnProjectType);
        Assert.Contains(mostaql.CapabilityManifest.ExclusiveDeclarations, d => d.Id == CapabilityCatalog.ColumnRenewalPeriod);
        Assert.Contains(mostaql.CapabilityManifest.ExclusiveDeclarations, d => d.Id == CapabilityCatalog.LifecycleAutoClose21d);

        // Nafezly specifics
        Assert.True(nafezly.CapabilityManifest.IsSupported(CapabilityCatalog.BidderProfiles).Value);
        Assert.Equal(
            CapabilityAvailability.AuthenticatedOnly,
            nafezly.CapabilityManifest.Find(CapabilityCatalog.BidderPriceAndDuration)?.Availability);
        Assert.True(nafezly.CapabilityManifest.IsSupported(CapabilityCatalog.BidderPriceAndDuration).Value);
        Assert.True(nafezly.CapabilityManifest.IsSupported(CapabilityCatalog.Attachments).Value);
        Assert.False(nafezly.CapabilityManifest.IsSupported(CapabilityCatalog.ColumnProjectType).Value);
        Assert.False(nafezly.CapabilityManifest.IsSupported(CapabilityCatalog.ColumnRenewalPeriod).Value);
        Assert.False(nafezly.CapabilityManifest.IsSupported(CapabilityCatalog.ColumnOwnerHireRate).Value);
        Assert.True(nafezly.CapabilityManifest.IsSupported(CapabilityCatalog.ColumnOwnerCountry).Value);
        Assert.Contains(nafezly.CapabilityManifest.ExclusiveDeclarations, d => d.Id == CapabilityCatalog.ColumnExecutorName);
        Assert.Contains(nafezly.CapabilityManifest.ExclusiveDeclarations, d => d.Id == CapabilityCatalog.CatalogServices);

        // SchemaMap linkage
        Assert.Contains(mostaql.SchemaMap, s => s.Key == FieldKey.ProjectType && s.RequiredCapability == CapabilityCatalog.ColumnProjectType);
        Assert.Contains(nafezly.SchemaMap, s => s.Key == FieldKey.ExecutorName && s.RequiredCapability == CapabilityCatalog.ColumnExecutorName);
    }

    [Fact]
    public void Manifest_resolve_walks_ancestors_with_restrictive_ceiling_and_fail_closed_baseline()
    {
        SourceCapabilityManifest manifest = MostaqlSource.Instance.CapabilityManifest;

        // Exact declaration wins.
        CapabilityResolution exact = manifest.Resolve(CapabilityCatalog.Attachments);
        Assert.True(exact.IsExactMatch.Value);
        Assert.False(exact.IsInherited.Value);
        Assert.Equal(CapabilityAvailability.AuthenticatedOnly, exact.EffectiveAvailability);
        Assert.Equal(CapabilityCatalog.Attachments, exact.ResolvedFromId);

        // Undeclared leaf inherits the nearest declared ancestor.
        CapabilityId child = CapabilityId.From(PlainString.From("content_briefs.attachments.download"));
        CapabilityResolution inherited = manifest.Resolve(child);
        Assert.False(inherited.IsExactMatch.Value);
        Assert.True(inherited.IsInherited.Value);
        Assert.Equal(CapabilityAvailability.AuthenticatedOnly, inherited.EffectiveAvailability);
        Assert.Equal(CapabilityCatalog.Attachments, inherited.ResolvedFromId);

        // Restrictive ceiling: a descendant of an Unsupported declaration stays Unsupported.
        CapabilityId underUnsupported = CapabilityId.From(PlainString.From("bidder_profiles.price_and_duration.history"));
        CapabilityResolution capped = manifest.Resolve(underUnsupported);
        Assert.Equal(CapabilityAvailability.Unsupported, capped.EffectiveAvailability);
        Assert.Equal(CapabilityCatalog.BidderPriceAndDuration, capped.ResolvedFromId);

        // Fail-closed baseline: nothing declared in the chain → Unsupported, no declaration.
        CapabilityId undeclared = CapabilityId.From(PlainString.From("totally.unknown.capability"));
        CapabilityResolution failClosed = manifest.Resolve(undeclared);
        Assert.Equal(CapabilityAvailability.Unsupported, failClosed.EffectiveAvailability);
        Assert.Null(failClosed.Declaration);
        Assert.Null(failClosed.ResolvedFromId);
        Assert.False(failClosed.IsSupported.Value);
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
        Assert.Contains("bidder", unsupportedMostaql.Reason.Value, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(unsupportedMostaql.Workaround);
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

        // Attachments are now public on BOTH sources (nafezly CDN chips, verified live), so
        // the unavailable-coverage scenario moved to a capability nafezly still lacks:
        // ColumnProjectType is exclusive to mostaql.
        CapabilityEvaluation unavailableProjectTypeOnNafezly = CapabilityEvaluator.Evaluate(
            [NafezlySource.Instance],
            CapabilityCatalog.ColumnProjectType,
            allSources);
        Assert.Equal(CapabilityCoverageMode.Unavailable, unavailableProjectTypeOnNafezly.CoverageMode);
        ISourceDescriptor suggestedMostaql = Assert.Single(unavailableProjectTypeOnNafezly.SuggestedSourcesToAdd);
        Assert.Equal(MostaqlSource.Instance.Id, suggestedMostaql.Id);
    }

    [Theory]
    [InlineData(FeatureSurface.MauiDesktop)]
    [InlineData(FeatureSurface.MauiAndroid)]
    [InlineData(FeatureSurface.AdminWeb)]
    public void Evaluator_with_flag_honors_feature_flag_state_across_surfaces(FeatureSurface surface)
    {
        ISourceDescriptor[] allSources = [MostaqlSource.Instance, NafezlySource.Instance];

        var enabledEvaluator = TestFlags.Create(
            surface,
            runtimeOverrides: new Dictionary<FeatureFlagKey, PlainBool>
            {
                [TestFlags.CoreBidHistory] = PlainBool.True,
            },
            readEnv: static _ => null);

        CapabilityEvaluation whenEnabled = CapabilityEvaluator.EvaluateWithFlag(
            allSources,
            CapabilityCatalog.BidderProfiles,
            allSources,
            enabledEvaluator,
            TestFlags.CoreBidHistory,
            surface);
        Assert.Equal(CapabilityCoverageMode.Partial, whenEnabled.CoverageMode);
        Assert.Single(whenEnabled.SupportedSources);

        var disabledEvaluator = TestFlags.Create(
            surface,
            runtimeOverrides: new Dictionary<FeatureFlagKey, PlainBool>
            {
                [TestFlags.CoreBidHistory] = PlainBool.False,
            },
            readEnv: static _ => null);

        CapabilityEvaluation whenDisabled = CapabilityEvaluator.EvaluateWithFlag(
            allSources,
            CapabilityCatalog.BidderProfiles,
            allSources,
            disabledEvaluator,
            TestFlags.CoreBidHistory,
            surface);
        Assert.Equal(CapabilityCoverageMode.Unavailable, whenDisabled.CoverageMode);
        Assert.Empty(whenDisabled.SupportedSources);
        Assert.Empty(whenDisabled.UnsupportedSources);
        Assert.Empty(whenDisabled.SuggestedSourcesToAdd);

        CapabilityEvaluation whenNullKey = CapabilityEvaluator.EvaluateWithFlag(
            allSources,
            CapabilityCatalog.MarketPulse,
            allSources,
            disabledEvaluator,
            null,
            surface);
        Assert.Equal(CapabilityCoverageMode.Full, whenNullKey.CoverageMode);
    }

    [Fact]
    public void Build_parity_report_computes_dynamic_summaries_and_rows()
    {
        ParityReport report = CapabilityEvaluator.BuildParityReport(
            [MostaqlSource.Instance, NafezlySource.Instance]);

        Assert.Equal(2, report.Sources.Count);
        Assert.Equal(CapabilityCatalog.BaselineDefinitions.Count, report.Rows.Count);
        Assert.All(report.Rows, row => Assert.True(row.IsBaseline.Value));

        ParitySourceSummary mostaqlSummary = Assert.Single(report.Sources, s => s.SourceId == MostaqlSource.Instance.Id);
        ParitySourceSummary nafezlySummary = Assert.Single(report.Sources, s => s.SourceId == NafezlySource.Instance.Id);

        Assert.Equal(report.Rows.Count, mostaqlSummary.HaveCount.Value + mostaqlSummary.HaveMoreCount.Value + mostaqlSummary.HaveNotCount.Value);
        Assert.Equal(report.Rows.Count, nafezlySummary.HaveCount.Value + nafezlySummary.HaveMoreCount.Value + nafezlySummary.HaveNotCount.Value);
        Assert.Equal(3, mostaqlSummary.HaveMoreCount.Value); // project_type, renewal_period, auto_close_21d
        Assert.Equal(5, mostaqlSummary.HaveNotCount.Value);  // bidder_profiles, price_and_duration, catalog_services, executor_name, owner_country
        Assert.Equal(75, mostaqlSummary.BaselineCoveragePercent.Value); // 15 / 20 = 75%

        Assert.Equal(2, nafezlySummary.HaveMoreCount.Value); // catalog_services, executor_name
        Assert.Equal(4, nafezlySummary.HaveNotCount.Value);  // project_type, renewal_period, owner_hire_rate, auto_close_21d (attachments public since 2026-12-12)
        Assert.Equal(80, nafezlySummary.BaselineCoveragePercent.Value); // 16 / 20 = 80%

        ParityMatrixRow marketPulseRow = Assert.Single(report.Rows, r => r.Id == CapabilityCatalog.MarketPulse);
        Assert.True(marketPulseRow.IsFullParity.Value);
        Assert.False(marketPulseRow.HasGap.Value);
        Assert.False(marketPulseRow.IsExclusive.Value);
        Assert.Equal(AdminPageKey.Overview, marketPulseRow.PageKey);

        ParityMatrixRow projectTypeRow = Assert.Single(report.Rows, r => r.Id == CapabilityCatalog.ColumnProjectType);
        Assert.False(projectTypeRow.IsFullParity.Value);
        Assert.True(projectTypeRow.HasGap.Value);
        Assert.True(projectTypeRow.IsExclusive.Value);
        Assert.Equal(CapabilityGranularity.Column, projectTypeRow.Granularity);
    }

    [Fact]
    public void Lexicon_resolver_returns_native_single_source_terms_and_neutral_multi_source_terms()
    {
        ResolvedTerm mostaqlPerformer = LexiconResolver.Resolve(SemanticTerm.Performer, [MostaqlSource.Instance]);
        Assert.True(mostaqlPerformer.IsNative.Value);
        Assert.Equal(MostaqlSource.Instance.Id, mostaqlPerformer.NativeSourceId);
        Assert.Equal("مستقل", mostaqlPerformer.Form.SingularAr.Value);
        Assert.Equal("Freelancer", mostaqlPerformer.Form.SingularEn.Value);

        ResolvedTerm nafezlyPerformer = LexiconResolver.Resolve(SemanticTerm.Performer, [NafezlySource.Instance]);
        Assert.True(nafezlyPerformer.IsNative.Value);
        Assert.Equal(NafezlySource.Instance.Id, nafezlyPerformer.NativeSourceId);
        Assert.Equal("منفّذ", nafezlyPerformer.Form.SingularAr.Value);
        Assert.Equal("Executor", nafezlyPerformer.Form.SingularEn.Value);

        ResolvedTerm combinedPerformer = LexiconResolver.Resolve(
            SemanticTerm.Performer,
            [MostaqlSource.Instance, NafezlySource.Instance]);
        Assert.False(combinedPerformer.IsNative.Value);
        Assert.Null(combinedPerformer.NativeSourceId);
        Assert.Equal(SourceLexicon.Neutral.Resolve(SemanticTerm.Performer), combinedPerformer.Form);
        Assert.Equal("مستقل", combinedPerformer.PerSourceForms[MostaqlSource.Instance.Id].SingularAr.Value);
        Assert.Equal("منفّذ", combinedPerformer.PerSourceForms[NafezlySource.Instance.Id].SingularAr.Value);

        ResolvedTerm emptySelection = LexiconResolver.Resolve(SemanticTerm.WorkItem, []);
        Assert.False(emptySelection.IsNative.Value);
        Assert.Null(emptySelection.NativeSourceId);
        Assert.Equal(SourceLexicon.Neutral.Resolve(SemanticTerm.WorkItem), emptySelection.Form);
        Assert.Empty(emptySelection.PerSourceForms);

        // Partial lexicon falls back to Neutral for omitted terms
        var partialLexicon = new SourceLexicon(
            new Dictionary<SemanticTerm, TermForm>
            {
                [SemanticTerm.Offer] = new(PlainString.From("مقترح"), PlainString.From("مقترحات"), PlainString.From("Proposal"), PlainString.From("Proposals")),
            });
        Assert.Equal("مقترح", partialLexicon.Resolve(SemanticTerm.Offer).SingularAr.Value);
        Assert.Equal(SourceLexicon.Neutral.Resolve(SemanticTerm.Budget), partialLexicon.Resolve(SemanticTerm.Budget));
    }

    [Fact]
    public void Third_mock_platform_plugs_into_capabilities_parity_and_lexicon_with_zero_engine_edits()
    {
        var thirdSource = new FakeUpworkStyleSource();
        ISourceDescriptor[] allThree = [MostaqlSource.Instance, NafezlySource.Instance, thirdSource];

        // Default ISourceDescriptor properties work, and overridden CurrencyIsoCode/Manifest/Lexicon take effect
        Assert.Equal("USD", thirdSource.CurrencyIsoCode.Value);
        Assert.True(thirdSource.CapabilityManifest.IsSupported(CapabilityCatalog.BidderProfiles).Value);
        Assert.True(thirdSource.CapabilityManifest.IsSupported(FakeUpworkStyleSource.ConnectsCost).Value);
        Assert.True(thirdSource.CapabilityManifest.TryGetForColumn(
            new SchemaColumnRef(TableName.From(PlainString.From("upwork_meta")), ColumnName.From(PlainString.From("connects_required"))),
            out CapabilityDeclaration? customCol).Value);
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
        Assert.False(customRow.IsBaseline.Value);
        Assert.True(customRow.IsExclusive.Value);
        Assert.False(customRow.IsFullParity.Value);
        Assert.True(customRow.HasGap.Value);
        Assert.Equal(CapabilityAvailability.Exclusive, customRow.AvailabilityBySource[thirdSource.Id]);
        Assert.Equal(CapabilityAvailability.Unsupported, customRow.AvailabilityBySource[MostaqlSource.Instance.Id]);
        Assert.Equal(CapabilityAvailability.Unsupported, customRow.AvailabilityBySource[NafezlySource.Instance.Id]);

        ParitySourceSummary thirdSummary = Assert.Single(report.Sources, s => s.SourceId == thirdSource.Id);
        Assert.Equal(report.Rows.Count, thirdSummary.HaveCount.Value + thirdSummary.HaveMoreCount.Value + thirdSummary.HaveNotCount.Value);
        Assert.Equal(1, thirdSummary.HaveMoreCount.Value);

        // LexiconResolver picks up thirdSource's native terms when alone and falls back to Neutral when combined
        ResolvedTerm nativeThird = LexiconResolver.Resolve(SemanticTerm.Performer, [thirdSource]);
        Assert.True(nativeThird.IsNative.Value);
        Assert.Equal(thirdSource.Id, nativeThird.NativeSourceId);
        Assert.Equal("Talent", nativeThird.Form.SingularEn.Value);

        ResolvedTerm omittedTerm = LexiconResolver.Resolve(SemanticTerm.AwardedStatus, [thirdSource]);
        Assert.False(omittedTerm.IsNative.Value);
        Assert.Equal(SourceLexicon.Neutral.Resolve(SemanticTerm.AwardedStatus), omittedTerm.Form);

        ResolvedTerm multiWithThird = LexiconResolver.Resolve(SemanticTerm.Performer, allThree);
        Assert.False(multiWithThird.IsNative.Value);
        Assert.Equal("Talent", multiWithThird.PerSourceForms[thirdSource.Id].SingularEn.Value);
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
            FieldSpec spec = FieldCatalog.Standard(key, NonNegativeInt.From(PlainInt.From(i)));

            Assert.Equal(key, spec.TypedKey);
            Assert.Equal(key.ToString(), spec.Key.ToString());
            Assert.Equal(i, spec.Order.Value);
            Assert.Equal(key == FieldKey.Budget, spec.IsMoney.Value);
            Assert.Equal(key == FieldKey.ExecutorName, spec.RequiresExecutorInfo.Value);

            if (structuralKeys.Contains(key))
            {
                Assert.Null(spec.LabelKey);
                Assert.Null(spec.LabelAr);
                Assert.Null(spec.Resolve);
                Assert.Equal(key.ToString(), spec.ResolveLabel(LanguageTag.English).Value);
            }
            else
            {
                LabelKey expectedLabelKey = LabelKey.From(PlainString.From($"field.{key.ToString()}"));
                Assert.Equal(expectedLabelKey, spec.LabelKey);
                Assert.NotNull(spec.Resolve);
                Assert.Equal(
                    LanguageDictionaryService.Default.ResolveLabel(expectedLabelKey, LanguageTag.Arabic).Value,
                    spec.LabelAr?.Value);
                Assert.Equal(
                    LanguageDictionaryService.Default.ResolveLabel(expectedLabelKey, LanguageTag.English).Value,
                    spec.ResolveLabel(LanguageTag.English).Value);
            }
        }

        FieldSpec overridden = FieldCatalog.Standard(
            FieldKey.Budget,
            order: NonNegativeInt.From(PlainInt.From(3)),
            labelKeyOverride: LabelKey.From(PlainString.From("cap.economics")));
        Assert.Equal("الاقتصاد والتسعير", overridden.LabelAr?.Value);
        Assert.Equal("Economics & Pricing", overridden.ResolveLabel(LanguageTag.English).Value);
        Assert.Throws<ArgumentException>(() => FieldCatalog.Standard(FieldKey.From(PlainString.From("unknown_field")), NonNegativeInt.From(PlainInt.From(0))));

        // Mostaql and Nafezly SchemaMaps preserve exact field order and extractors via FieldCatalog
        Assert.Equal(17, MostaqlSource.Instance.SchemaMap.Count);
        Assert.Equal(11, NafezlySource.Instance.SchemaMap.Count);
        Assert.Equal(FieldKey.Budget, MostaqlSource.Instance.SchemaMap[5].Key);
        Assert.True(MostaqlSource.Instance.SchemaMap[5].IsMoney.Value);
        Assert.Equal(FieldKey.Attachments, NafezlySource.Instance.SchemaMap[8].Key);
        Assert.Equal(FieldKey.ExecutorName, NafezlySource.Instance.SchemaMap[10].Key);
        Assert.True(NafezlySource.Instance.SchemaMap[10].RequiresExecutorInfo.Value);
        Assert.Equal(CapabilityCatalog.ColumnExecutorName, NafezlySource.Instance.SchemaMap[10].RequiredCapability);

        var sampleDetails = new ProjectDetails
        {
            ProjectStatus = ProjectStatusText.From(PlainString.From("مفتوح")),
            Budget = BudgetText.From(PlainString.From("$100 - $200")),
            DeliveryDays = DurationDays.From(PlainInt.From(5)),
            ProposalCount = ProposalCount.From(PlainInt.From(3)),
            ExecutorName = PersonName.From(PlainString.From("المنفذ التجريبي")),
            Owner = new Owner
            {
                Name = PlainString.From("صاحب"),
                HiringRatePercent = PercentageDecimal.From(PlainDecimal.From(85)),
            },
        };
        Assert.Equal("$100 - $200", MostaqlSource.Instance.SchemaMap[5].Resolve!(sampleDetails)?.Value);
        Assert.Equal("85%", MostaqlSource.Instance.SchemaMap[13].Resolve!(sampleDetails)?.Value);
        Assert.Equal("المنفذ التجريبي", NafezlySource.Instance.SchemaMap[10].Resolve!(sampleDetails)?.Value);
    }

    [Fact]
    public void Term_form_and_lexicon_resolver_support_multi_language_fallback_chains()
    {
        var baseForm = new TermForm(
            PlainString.From("مستقل"),
            PlainString.From("مستقلون"),
            PlainString.From("Freelancer"),
            PlainString.From("Freelancers"));
        TermForm extended = baseForm
            .WithTranslation(LanguageTag.From(PlainString.From("cs")), new LocalizedTerm(PlainString.From("Odborník"), PlainString.From("Odborníci")))
            .WithTranslation(LanguageTag.From(PlainString.From("fr-ca")), new LocalizedTerm(PlainString.From("Pigiste CA"), PlainString.From("Pigistes CA")));

        // Original remains unchanged and value equality holds across identical maps
        Assert.Equal(2, baseForm.Translations.Count);
        Assert.Equal(4, extended.Translations.Count);
        Assert.Equal(baseForm, new TermForm(PlainString.From("مستقل"), PlainString.From("مستقلون"), PlainString.From("Freelancer"), PlainString.From("Freelancers")));
        Assert.Equal(baseForm.GetHashCode(), new TermForm(PlainString.From("مستقل"), PlainString.From("مستقلون"), PlainString.From("Freelancer"), PlainString.From("Freelancers")).GetHashCode());

        // Fallback chain: cs-cz -> cs -> en
        LocalizedTerm czechRegional = extended.ResolveFor(LanguageTag.From(PlainString.From("cs-CZ")));
        Assert.Equal("Odborník", czechRegional.Singular.Value);
        Assert.Equal("Odborníci", czechRegional.Plural.Value);

        LocalizedTerm unknownToEnglish = extended.ResolveFor(LanguageTag.From(PlainString.From("ja-JP")));
        Assert.Equal("Freelancer", unknownToEnglish.Singular.Value);

        // Non-English-first custom dictionary without English falls back to first translation
        var onlyGerman = new TermForm(
            new Dictionary<LanguageTag, LocalizedTerm>
            {
                [LanguageTag.From(PlainString.From("de"))] = new(PlainString.From("Freiberufler"), PlainString.From("Freiberufler")),
            });
        Assert.Equal("Freiberufler", onlyGerman.ResolveFor(LanguageTag.From(PlainString.From("es"))).Singular.Value);

        // LexiconResolver localized overload tracks Matched language, IsNative, and PerSourceForms
        ResolvedLocalizedTerm multiLocalized = LexiconResolver.Resolve(
            SemanticTerm.Performer,
            [MostaqlSource.Instance, NafezlySource.Instance],
            LanguageTag.From(PlainString.From("en-US")));
        Assert.False(multiLocalized.IsNative.Value);
        Assert.Null(multiLocalized.NativeSourceId);
        Assert.Equal(LanguageTag.English, multiLocalized.ResolvedLanguage);
        Assert.Equal("Performer", multiLocalized.Form.Singular.Value);
        Assert.Equal("Freelancer", multiLocalized.PerSourceForms[MostaqlSource.Instance.Id].Singular.Value);
        Assert.Equal("Executor", multiLocalized.PerSourceForms[NafezlySource.Instance.Id].Singular.Value);

        ResolvedLocalizedTerm singleArabic = LexiconResolver.Resolve(
            SemanticTerm.WorkItem,
            [MostaqlSource.Instance],
            LanguageTag.From(PlainString.From("ar-EG")));
        Assert.True(singleArabic.IsNative.Value);
        Assert.Equal(MostaqlSource.Instance.Id, singleArabic.NativeSourceId);
        Assert.Equal(LanguageTag.Arabic, singleArabic.ResolvedLanguage);
        Assert.Equal("مشروع", singleArabic.Form.Singular.Value);
    }

    [Fact]
    public void Schema_column_ref_capability_catalog_and_budget_band_profile_resolve_typed_labels()
    {
        // SchemaColumnRef lookup overload on SourceCapabilityManifest
        var execColRef = new SchemaColumnRef(
            TableName.From(PlainString.From("projects")),
            ColumnName.From(PlainString.From("executor_name")));
        Assert.True(NafezlySource.Instance.CapabilityManifest.TryGetForColumn(execColRef, out CapabilityDeclaration? execDecl).Value);
        Assert.NotNull(execDecl);
        Assert.Equal(execColRef, execDecl.ColumnRef);
        Assert.Equal(AdminPageKey.Lifecycle, execDecl.PageKey);
        Assert.Equal(LabelKey.From(PlainString.From("cap.award_outcomes.executor_name")), execDecl.LabelKey);
        Assert.Equal("Awarded Executor Name", execDecl.ResolveLabel(LanguageTag.English).Value);
        Assert.Equal("اسم المنفّذ الفائز", execDecl.ResolveLabel(LanguageTag.Arabic).Value);
        Assert.False(NafezlySource.Instance.CapabilityManifest.TryGetForColumn(default(SchemaColumnRef), out _).Value);

        // CapabilityCatalog baseline declarations match BuiltInLanguagePacks 1-to-1
        foreach (CapabilityDeclaration baseline in CapabilityCatalog.BaselineDefinitions)
        {
            LabelKey expectedKey = LabelKey.From(PlainString.From($"cap.{baseline.Id.ToString()}"));
            Assert.Equal(expectedKey, baseline.LabelKey);
            Assert.NotNull(baseline.PageKey);
            Assert.Equal(
                LanguageDictionaryService.Default.ResolveLabel(expectedKey, LanguageTag.English).Value,
                baseline.ResolveLabel(LanguageTag.English).Value);
            Assert.Equal(
                LanguageDictionaryService.Default.ResolveLabel(expectedKey, LanguageTag.Arabic).Value,
                baseline.ResolveLabel(LanguageTag.Arabic).Value);
        }

        // BudgetBandProfile.ResolveLabel resolves both PlainString and BudgetBandKey in ar/en
        Assert.Equal("<100", BudgetBandProfile.ResolveLabel(PlainString.From("lt_100"), LanguageTag.English).Value);
        Assert.Equal("أقل من 100", BudgetBandProfile.ResolveLabel(PlainString.From("lt_100"), LanguageTag.Arabic).Value);
        Assert.Equal("100–499", BudgetBandProfile.ResolveLabel(BudgetBandKey.Band100To499, LanguageTag.English).Value);
        Assert.Equal("500 - 999", BudgetBandProfile.ResolveLabel(BudgetBandKey.Band500To999, LanguageTag.Arabic).Value);
        Assert.Equal("1000+", BudgetBandProfile.ResolveLabel(BudgetBandKey.Gte1000, LanguageTag.English).Value);
        Assert.Equal("unknown_band", BudgetBandProfile.ResolveLabel(PlainString.From("unknown_band"), LanguageTag.English).Value);
        Assert.Equal(string.Empty, BudgetBandProfile.ResolveLabel(PlainString.From("   "), LanguageTag.English).Value);

        // DetailSchemaRenderer section localization and ISourceDescriptor typed defaults
        Assert.Equal("Project Card", DetailSchemaRenderer.SectionTitle(PlainString.From("project"), LanguageTag.English).Value);
        Assert.Equal("بطاقة المشروع", DetailSchemaRenderer.SectionTitleAr(PlainString.From("project")).Value);
        Assert.Equal("custom_section", DetailSchemaRenderer.SectionTitle(PlainString.From("custom_section"), LanguageTag.English).Value);

        ISourceDescriptor mostaqlDescriptor = MostaqlSource.Instance;
        Assert.Equal(CurrencyIso.Usd, mostaqlDescriptor.Currency);
        Assert.Equal(LanguageTag.Arabic, mostaqlDescriptor.PrimaryLanguage);
        Assert.Empty(mostaqlDescriptor.LanguagePacks);
    }

    private sealed class FakeUpworkStyleSource : ISourceDescriptor
    {
        // Namespaced under `upwork.*` — a parent no other source declares — so the row stays a
        // true exclusive-with-gaps under the /fc ancestor walk (a `sniper_scoring.*` child would
        // inherit the baseline `sniper_scoring` Public verdict on Mostaql/Nafezly).
        public static CapabilityId ConnectsCost { get; } = CapabilityId.From(PlainString.From("upwork.connects_cost"));

        public SourceId Id { get; } = SourceId.From(PlainString.From("upwork-mock"));
        public NonEmptyString DisplayNameAr { get; } = NonEmptyString.From(PlainString.From("أبوورك"));
        public NonEmptyString DisplayNameLatin { get; } = NonEmptyString.From(PlainString.From("UpworkMock"));
        public DomainName Domain { get; } = DomainName.From(PlainString.From("upwork.example.invalid"));
        public NonEmptyString RailGlyph { get; } = NonEmptyString.From(PlainString.From("أ"));
        public NonEmptyString RailIconImageName { get; } = NonEmptyString.From(PlainString.From("icon_upwork_mock"));
        public NonEmptyString ToastBannerImageName { get; } = NonEmptyString.From(PlainString.From("banner_upwork_mock"));
        public BrandTokenSet Brands { get; } = new(
            HexColor.From(PlainString.From("#14A800")),
            HexColor.From(PlainString.From("#108A00")),
            HexColor.From(PlainString.From("#EEF9EC")),
            HexColor.From(PlainString.From("#ffffff")),
            HexColor.From(PlainString.From("#14A800")),
            HexColor.From(PlainString.From("#4ADE80")),
            HexColor.From(PlainString.From("#4ADE80")),
            HexColor.From(PlainString.From("#4ADE80")),
            HexColor.From(PlainString.From("#244ADE80")),
            HexColor.From(PlainString.From("#052E16")));
        public RateLimitRpm DefaultRequestsPerMinute { get; } = RateLimitRpm.From(PlainInt.From(4));
        public NonEmptyString CurrencySuffix { get; } = NonEmptyString.From(PlainString.From("$"));
        public UppercaseString CurrencyIsoCode => UppercaseString.FromNormalized(PlainString.From("USD"));
        public NonEmptyString? OwnerFallbackMeta => null;
        public SourceCapabilities Capabilities { get; } = new(PlainBool.False, PlainBool.False, PlainBool.False, HasBidderRows: PlainBool.True);
        public ParseProfile Profile => MostaqlSource.Instance.Profile;
        public SelectorMap Selectors => MostaqlSource.Instance.Selectors;
        public IReadOnlyList<FieldSpec> SchemaMap { get; } = [];
        public SecretKey CookieSecretKey { get; } = SecretKey.From(PlainString.From("cookie_upwork_mock"));
        public CookieName? SessionCookieName => null;
        public SecretKey? LegacyCookieSecretKey { get; } = SecretKey.From(PlainString.From("legacy_cookie_upwork_mock"));
        public NonEmptyString LegacyCookieEnvInlineVar { get; } = NonEmptyString.From(PlainString.From("MOSTAQLK_COOKIE_UPWORK_MOCK"));
        public NonEmptyString LegacyCookieEnvFileVar { get; } = NonEmptyString.From(PlainString.From("MOSTAQLK_COOKIE_UPWORK_MOCK_FILE"));
        public NonEmptyString SettingsContainerId { get; } = NonEmptyString.From(PlainString.From("upwork-mock"));
        public NonEmptyString UserAgent => MostaqlSource.Instance.UserAgent;
        public NonEmptyString AcceptHeader => MostaqlSource.Instance.AcceptHeader;
        public NonEmptyString AcceptLanguageHeader => MostaqlSource.Instance.AcceptLanguageHeader;
        public NonNegativeLong InternalIdBand { get; } = NonNegativeLong.From(PlainLong.From(2_000_000_000_000));
        public IReadOnlyList<FilterFacetSpec> FilterFacets => [];

        public SourceCapabilityManifest CapabilityManifest { get; } = new(
        [
            CapabilityCatalog.ForSource(CapabilityCatalog.MarketPulse, CapabilityAvailability.Public),
            CapabilityCatalog.ForSource(CapabilityCatalog.BidderProfiles, CapabilityAvailability.Public),
            CapabilityCatalog.ForSource(CapabilityCatalog.BidderPriceAndDuration, CapabilityAvailability.Public),
            new CapabilityDeclaration(
                ConnectsCost,
                NonEmptyString.From(PlainString.From("Connects Bid Cost")),
                NonEmptyString.From(PlainString.From("تكلفة نقاط التقديم")),
                CapabilityGranularity.Column,
                CapabilityAvailability.Exclusive,
                columnRef: new SchemaColumnRef(
                    TableName.From(PlainString.From("upwork_meta")),
                    ColumnName.From(PlainString.From("connects_required"))),
                pageKey: AdminPageKey.Scoring),
        ]);

        public SourceLexicon Lexicon { get; } = new(
            new Dictionary<SemanticTerm, TermForm>
            {
                [SemanticTerm.Performer] = new(PlainString.From("موهبة"), PlainString.From("مواهب"), PlainString.From("Talent"), PlainString.From("Talents")),
                [SemanticTerm.WorkItem] = new(PlainString.From("وظيفة"), PlainString.From("وظائف"), PlainString.From("Job Post"), PlainString.From("Job Posts")),
            });

        public QueryString BuildQueryFromFacets(IReadOnlyDictionary<FilterFacetKey, IReadOnlyList<FilterFacetValue>> selections) => QueryString.Empty;

        public IReadOnlyDictionary<FilterFacetKey, IReadOnlyList<FilterFacetValue>> ParseFacetSelection(QueryString? queryParams) =>
            new Dictionary<FilterFacetKey, IReadOnlyList<FilterFacetValue>>();

        public HttpUrl BuildListingUrl(QueryString? queryParams) => HttpUrl.From(PlainString.From(UrlFixtureGenerator.UpworkJobsUrl));

        public ProjectUrl BuildProjectUrl(SiteProjectId siteProjectId) => ProjectUrl.From(PlainString.From(UrlFixtureGenerator.UpworkProjectUrl(siteProjectId.Primitive.Value)));

        public CanonicalProjectUrl BuildCanonicalProjectUrl(SiteProjectId siteProjectId, ProjectTitle title) =>
            CanonicalProjectUrl.From(PlainString.From(UrlFixtureGenerator.UpworkCanonicalProjectUrl(siteProjectId.Primitive.Value)));

        public HttpUrl BuildAbsoluteUrl(PlainString pathOrUrl) => HttpUrl.From(pathOrUrl);

        public PlainBool IsSameSiteUrl(HttpUrl url) => PlainBool.From(url.Primitive.Value.Contains(Domain.Primitive.Value, StringComparison.OrdinalIgnoreCase));
    }
}
