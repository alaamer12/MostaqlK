using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using HtmlAgilityPack;
using MostaqlK.Core;
using MostaqlK.Core.Formatting;
using MostaqlK.Core.Layers;
using MostaqlK.Core.Notifications;
using MostaqlK.Core.Platform;
using MostaqlK.Core.Sources;
using MostaqlK.Features.Projects.ViewModels;
using MostaqlK.Features.Settings;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Models;
using MostaqlK.Services;
using MostaqlK.Services.Pipeline;
using MostaqlK.Services.Pipeline.DiffEngine;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Sources.Mostaql.Parsing;
using MostaqlK.Sources.Nafezly;
using MostaqlK.Sources.Nafezly.Contributions;
using MostaqlK.Sources.Nafezly.Parsing;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace ParserTests;

/// <summary>
/// Focused, self-contained test harness for the Mostaql HTML parsers - the C# counterpart of
/// the Python prototype's <c>test_analyzer.py</c>
/// (.repertoire/progress/python/parser/scratch/test_analyzer.py), and deliberately stricter
/// than it: where the Python tests only asserted "the field was found", these assert the
/// exact parsed values, and they run the same project data through four fixtures - the
/// current markup, a fully renamed redesign, the Python prototype's adversarial page, and a
/// listing page - so a regression in ANY single extraction strategy fails the run.
///
/// Run:      dotnet run --project tools\ParserTests
/// Live:     dotnet run --project tools\ParserTests -- --live https://mostaql.com/project/1268113-...
/// Exits non-zero if any check fails, so it can be wired into CI or scripts\test.ps1.
/// </summary>
public static class Program
{
    private static readonly List<string> Passed = [];
    private static readonly List<(string Name, string Detail)> Failed = [];

    public static int Main(string[] args) // boundary: process entry-point argv is raw string[]
    {
        Console.OutputEncoding = Encoding.UTF8;

        if (args.Length >= 1 && args[0] == "--audit-live")
        {
            var limit = args.Length >= 2 && int.TryParse(args[1], out var l) ? l : 10;
            var cookiePath = args.Length >= 3 ? args[2] : null;
            return RunAuditLive(limit, cookiePath).GetAwaiter().GetResult();
        }

        if (args.Length >= 2 && args[0] == "--live")
        {
            // Optional 3rd arg: path to a cookies file (Netscape or "name=value" per line).
            // Defaults to the repo-root cookies.txt when present, so a logged-in fetch is the
            // norm rather than the exception - anonymous fetches hide attachment URLs behind
            // a /register stub and cannot be used to verify the download path at all.
            var cookiePath = args.Length >= 3 ? args[2] : null;
            return RunLive(args[1], cookiePath).GetAwaiter().GetResult();
        }

        Console.WriteLine("Running MostaqlK parser tests...\n");

        Run(nameof(TestCurrentMarkupHappyPath), TestCurrentMarkupHappyPath);
        Run(nameof(TestRenamedMarkupSurvivesFullRedesign), TestRenamedMarkupSurvivesFullRedesign);
        Run(nameof(TestBothFixturesAgreeOnTheSameProject), TestBothFixturesAgreeOnTheSameProject);
        Run(nameof(TestAdversarialPageStillParses), TestAdversarialPageStillParses);
        Run(nameof(TestListingPageIdExtraction), TestListingPageIdExtraction);
        Run(nameof(TestNormalizationPrimitives), TestNormalizationPrimitives);
        Run(nameof(TestArabicNameFormatter), TestArabicNameFormatter);
        Run(nameof(TestArabicProposalFormatting), TestArabicProposalFormatting);
        Run(nameof(TestTextTruncator), TestTextTruncator);
        Run(nameof(TestPipelineTelemetryFormatter), TestPipelineTelemetryFormatter);
        Run(nameof(TestArabicRelativeTimeParsing), TestArabicRelativeTimeParsing);
        Run(nameof(TestProposalCountForms), TestProposalCountForms);
        Run(nameof(TestProposalCountAdversarial), TestProposalCountAdversarial);
        Run(nameof(TestProposalCountJsonRoundTrip), TestProposalCountJsonRoundTrip);
        Run(nameof(TestDegenerateInputs), TestDegenerateInputs);
        Run(nameof(TestCookieJarParsing), TestCookieJarParsing);
        Run(nameof(TestHeadlessPlatformIdentity), TestHeadlessPlatformIdentity);
        Run(nameof(TestSourceReadinessGatesNetwork), TestSourceReadinessGatesNetwork);
        Run(nameof(TestDiffEngineQueriesOnlyCandidates), TestDiffEngineQueriesOnlyCandidates);
        Run(nameof(TestDeferredPreferencesSurfacesWriteFailure), TestDeferredPreferencesSurfacesWriteFailure);
        Run(nameof(TestAttachmentRejectsUnapprovedHost), TestAttachmentRejectsUnapprovedHost);
        Run(nameof(TestAttachmentStreamsSanitizedFile), TestAttachmentStreamsSanitizedFile);
        Run(nameof(TestAttachmentRejectsCrossHostRedirect), TestAttachmentRejectsCrossHostRedirect);
        Run(nameof(TestAttachmentEnforcesStreamingLimit), TestAttachmentEnforcesStreamingLimit);
        Run(nameof(TestPublicNetworkPolicy), TestPublicNetworkPolicy);

        // Nafezly source module (A3) — offline fixture suite against the A2 capture-manifest truth,
        // plus the descriptor/contribution seam checks. None touch the 135 Mostaql checks above.
        Console.WriteLine("\n--- Nafezly (A3) ---\n");
        Run(nameof(TestNafezlyDescriptorIdentity), TestNafezlyDescriptorIdentity);
        Run(nameof(TestV4DescriptorCorrections), TestV4DescriptorCorrections);
        Run(nameof(TestMostaqlRealMarkupOwnerStats), TestMostaqlRealMarkupOwnerStats);
        Run(nameof(TestMostaqlRecurringContractFields), TestMostaqlRecurringContractFields);
        Run(nameof(TestMostaqlRealFixturesPresent), TestMostaqlRealFixturesPresent);
        Run(nameof(TestMostaqlCatalogPerformers), TestMostaqlCatalogPerformers);
        Run(nameof(TestV4SchemaInvariants), TestV4SchemaInvariants);
        Run(nameof(TestV4ProfilePageContributions), TestV4ProfilePageContributions);
        Run(nameof(TestV4SchemaFieldSelfDescription), TestV4SchemaFieldSelfDescription);
        Run(nameof(TestV4ProfileCanonIsFieldData), TestV4ProfileCanonIsFieldData);
        Run(nameof(TestV4CompletenessDenominatorsArePerSource), TestV4CompletenessDenominatorsArePerSource);
        Run(nameof(TestV4ScrapedFieldParsingIsStrict), TestV4ScrapedFieldParsingIsStrict);
        Run(nameof(TestV4PortraitControlsApplyTheirDefaultState), TestV4PortraitControlsApplyTheirDefaultState);
        Run(nameof(TestV4ShownFactsAreReadSlots), TestV4ShownFactsAreReadSlots);
        Run(nameof(TestV4ProfileRenderDoesNotWaitOnNetwork), TestV4ProfileRenderDoesNotWaitOnNetwork);
        Run(nameof(TestSessionProbeContractPerSite), TestSessionProbeContractPerSite);
        Run(nameof(TestNafezlyBidderRows), TestNafezlyBidderRows);
        Run(nameof(TestV4CapabilityNeedsExtractor), TestV4CapabilityNeedsExtractor);
        Run(nameof(TestV4AvatarLivesInTheCopySet), TestV4AvatarLivesInTheCopySet);
        Run(nameof(TestV4NoSecretsAndNoTokenVocabularyInSharedCode), TestV4NoSecretsAndNoTokenVocabularyInSharedCode);
        Run(nameof(TestMostaqlSessionProbeDiscriminatesByBodyNotStatus), TestMostaqlSessionProbeDiscriminatesByBodyNotStatus);
        Run(nameof(TestNafezlyListingPage1), TestNafezlyListingPage1);
        Run(nameof(TestNafezlyListingFilteredAndPagination), TestNafezlyListingFilteredAndPagination);
        Run(nameof(TestNafezlyDetailOpen56540), TestNafezlyDetailOpen56540);
        Run(nameof(TestNafezlyDetailInProgress56515), TestNafezlyDetailInProgress56515);
        Run(nameof(TestNafezlyDetailExtra56573), TestNafezlyDetailExtra56573);
        Run(nameof(TestNafezlyNullableAbsentFields), TestNafezlyNullableAbsentFields);
        Run(nameof(TestNafezlyDegenerateInputs), TestNafezlyDegenerateInputs);
        Run(nameof(TestEnrichmentContractGate), TestEnrichmentContractGate);
        Run(nameof(TestNafezlyContributionRegistry), TestNafezlyContributionRegistry);

        // B4 — executor extraction + schema-driven details composition (contract §1/§7 UI-read gates).
        Console.WriteLine("\n--- B4 (executor + schema renderer) ---\n");
        Run(nameof(TestB4ExecutorExtraction), TestB4ExecutorExtraction);
        Run(nameof(TestNafezlyAttachments), TestNafezlyAttachments);
        Run(nameof(TestB4DetailSchemaRenderer), TestB4DetailSchemaRenderer);

        // B3 — typed facet vocabulary on the descriptor + module-side query round-trips (contract §8).
        Console.WriteLine("\n--- B3 (facet vocabulary + round-trips) ---\n");
        Run(nameof(TestB3NafezlyFacetVocabulary), TestB3NafezlyFacetVocabulary);
        Run(nameof(TestB3NafezlyQueryRoundTrip), TestB3NafezlyQueryRoundTrip);
        Run(nameof(TestB3MostaqlLegacyPassthrough), TestB3MostaqlLegacyPassthrough);
        Run(nameof(TestB3MostaqlTypedCategoryRoundTrip), TestB3MostaqlTypedCategoryRoundTrip);
        Run(nameof(TestMostaqlCategoryVocabularyMatchesSite), TestMostaqlCategoryVocabularyMatchesSite);
        Run(nameof(TestSharedCategoryIntersection), TestSharedCategoryIntersection);
        Run(nameof(TestOnboardingQueryComposition), TestOnboardingQueryComposition);

        // v3 Step 1 — SourceFeedStore read model: burst coalescing, generation-checked drop,
        // Provisional→Confirmed/Stale/Broken state machine, warm-peer prefetch supersession,
        // optimistic-read overlay. Pure logic against a fake provider (DetailSchemaRenderer precedent).
        Console.WriteLine("\n--- SourceFeedStore (v3 read model) ---\n");
        Run(nameof(TestStoreCoalescingWindow), TestStoreCoalescingWindow);
        Run(nameof(TestStoreGenerationCancelDrop), TestStoreGenerationCancelDrop);
        Run(nameof(TestStoreRowStateMachine), TestStoreRowStateMachine);
        Run(nameof(TestStoreWarmPeerPrefetch), TestStoreWarmPeerPrefetch);
        Run(nameof(TestStoreOptimisticReadOverlay), TestStoreOptimisticReadOverlay);

        // Step 0 (layered isolability): the resolver's rules (most-coordinates wins, equal-
        // specificity collisions fail loudly, duplicate cells and missing bases throw) and the
        // identity-literals lint that makes channel isolation a build error, not a testing
        // discovery. Pure logic + filesystem scan, no app stack needed.
        Console.WriteLine("\n--- Layers (Step 0) ---\n");
        Run(nameof(TestLayerResolverSingleWinner), TestLayerResolverSingleWinner);
        Run(nameof(TestLayerResolverAmbiguityThrows), TestLayerResolverAmbiguityThrows);
        Run(nameof(TestLayerResolverDuplicateCellThrows), TestLayerResolverDuplicateCellThrows);
        Run(nameof(TestLayerResolverMissingBaseThrows), TestLayerResolverMissingBaseThrows);
        Run(nameof(TestLayerChainAscendingSpecificity), TestLayerChainAscendingSpecificity);
        Run(nameof(TestIdentityLiterals), TestIdentityLiterals);

        // Step 2: the settings catalog — base-layer integrity, partial override merge,
        // full replace, unknown-key tolerance, and visibility flags, all against the real
        // mostaql/nafezly descriptors.
        Console.WriteLine("\n--- SettingsCatalog (Step 2) ---\n");
        Run(nameof(TestSettingsCatalogBuiltinIntegrity), TestSettingsCatalogBuiltinIntegrity);
        Run(nameof(TestSettingsCatalogPartialOverride), TestSettingsCatalogPartialOverride);
        Run(nameof(TestSettingsCatalogFullReplace), TestSettingsCatalogFullReplace);
        Run(nameof(TestSettingsCatalogUnknownKeyTolerance), TestSettingsCatalogUnknownKeyTolerance);
        Run(nameof(TestSettingsCatalogVisibilityFlags), TestSettingsCatalogVisibilityFlags);
        Run(nameof(TestSettingsValidatorRules), TestSettingsValidatorRules);
        Run(nameof(TestSettingsDefaultsAgreeWithServices), TestSettingsDefaultsAgreeWithServices);
        Run(nameof(TestNafezlyDescriptorContribution), TestNafezlyDescriptorContribution);

        // System/Platform split step 0: scope decides the container, in exactly one place, and every
        // call site that names a settings key must agree with what the catalog says about it.
        Console.WriteLine("\n--- SettingsScope routing (System/Platform split) ---\n");
        Run(nameof(TestScopedSettingsRoutesByScope), TestScopedSettingsRoutesByScope);
        Run(nameof(TestSettingsCallSiteScopesMatchCatalog), TestSettingsCallSiteScopesMatchCatalog);
        Run(nameof(TestSettingsScopeHarvestPrecedence), TestSettingsScopeHarvestPrecedence);
        Run(nameof(TestSettingsScopeClassification), TestSettingsScopeClassification);
        Run(nameof(TestSettingsSectionRanking), TestSettingsSectionRanking);
        Run(nameof(TestPollIntervalIsClampedPerSite), TestPollIntervalIsClampedPerSite);
        Run(nameof(TestPlatformNotificationMute), TestPlatformNotificationMute);
        Run(nameof(TestPlatformEnablementKeepsAtLeastOne), TestPlatformEnablementKeepsAtLeastOne);
        Run(nameof(TestRendererCoversEveryShape), TestRendererCoversEveryShape);
        Run(nameof(TestTickerCallbacksAreGuarded), TestTickerCallbacksAreGuarded);
        Run(nameof(TestToastBrandingXmlShape), TestToastBrandingXmlShape);
        Run(nameof(TestBrandImageEncoderPng), TestBrandImageEncoderPng);
        Run(nameof(TestToastFileUriIsAlwaysAbsolute), TestToastFileUriIsAlwaysAbsolute);
        Run(nameof(TestBrandImageDecoderRoundTrip), TestBrandImageDecoderRoundTrip);
        Run(nameof(TestBrandBadgeComposition), TestBrandBadgeComposition);
        Run(nameof(TestToastAssetsBrandArt), TestToastAssetsBrandArt);
        Run(nameof(TestToastGroupsArePerSource), TestToastGroupsArePerSource);
        Run(nameof(TestGroupedToastCopyIsShared), TestGroupedToastCopyIsShared);
        Run(nameof(TestBrandIconContract), TestBrandIconContract);
        Run(nameof(TestCurrencyPlacementContract), TestCurrencyPlacementContract);
        Run(nameof(TestWafMintContract), TestWafMintContract);
        Run(nameof(TestMostaqlProfileParserAgainstFixture), TestMostaqlProfileParserAgainstFixture);
        Run(nameof(TestProfileCrawlContract), TestProfileCrawlContract);
        Run(nameof(TestEnrichmentQueueContract), TestEnrichmentQueueContract);
        Run(nameof(TestNoHardcodedToastImages), TestNoHardcodedToastImages);
        Run(nameof(TestVersionNumbersAgree), TestVersionNumbersAgree);
        Run(nameof(TestNoSourceIdStringLiteralsInSharedCode), TestNoSourceIdStringLiteralsInSharedCode);
        Run(nameof(TestNoInlineBrandHexesOutsideTheirOwners), TestNoInlineBrandHexesOutsideTheirOwners);
        Run(nameof(TestNoAppThemeBindingInXaml), TestNoAppThemeBindingInXaml);
        Run(nameof(TestNoInlineColorLiteralsInXaml), TestNoInlineColorLiteralsInXaml);
        Run(nameof(TestNoInlineColorLiteralsInSharedCode), TestNoInlineColorLiteralsInSharedCode);
        Run(nameof(TestRetiredLegacyKeysAreGone), TestRetiredLegacyKeysAreGone);
        Run(nameof(TestDynamicResourceKeysResolveToTokens), TestDynamicResourceKeysResolveToTokens);
        Run(nameof(TestTokenTableIsComplete), TestTokenTableIsComplete);
        Run(nameof(TestConfigurationReferenceMatchesCatalog), TestConfigurationReferenceMatchesCatalog);
        Run(nameof(TestNoNegativeCompositionIterationCount), TestNoNegativeCompositionIterationCount);
        Run(nameof(TestNativeObjectCatchesAreBoundAndLogged), TestNativeObjectCatchesAreBoundAndLogged);
        Run(nameof(TestFeedDiagnosticsAreGatedOutOfRelease), TestFeedDiagnosticsAreGatedOutOfRelease);
        Run(nameof(TestCaughtFaultsReachSentryThroughOneFunnel), TestCaughtFaultsReachSentryThroughOneFunnel);
        Run(nameof(TestFaultDigestFormatMatchesTheSink), TestFaultDigestFormatMatchesTheSink);
        Run(nameof(TestSchemaParityGate), TestSchemaParityGate);
        Run(nameof(TestRepositoryOwnershipGate), TestRepositoryOwnershipGate);
        Run(nameof(TestBugfreeLayerAndGuardGate), TestBugfreeLayerAndGuardGate);
        Run(nameof(TestFeatureFlagGate), TestFeatureFlagGate);
        Run(nameof(TestAccessVesselGate), TestAccessVesselGate);
        Run(nameof(TestFoundationPurityGate), TestFoundationPurityGate);
        Run(nameof(TestFacadeBoundaryGate), TestFacadeBoundaryGate);
        Run(nameof(TestProviderLiteralGate), TestProviderLiteralGate);
        Run(nameof(TestDocsIntegrityGate), TestDocsIntegrityGate);
        Run(nameof(TestCapabilityAndLexiconGate), TestCapabilityAndLexiconGate);
        Run(nameof(TestTypingTiersGate), TestTypingTiersGate);
        Run(nameof(TestTopologyBoundaryGate), TestTopologyBoundaryGate);
        Run(nameof(TestMedallionBoundaryGate), TestMedallionBoundaryGate);
        Run(nameof(TestTestDataLiteralGate), TestTestDataLiteralGate);
        Run(nameof(TestDatabaseIsolationGate), TestDatabaseIsolationGate);
        Run(nameof(TestRingBudgetGate), TestRingBudgetGate);
        Run(nameof(TestMockFreeCoreGate), TestMockFreeCoreGate);
        Run(nameof(TestFakeDriftGate), TestFakeDriftGate);
        Run(nameof(TestOrphanFakeGate), TestOrphanFakeGate);
        Run(nameof(TestLiveLaneGate), TestLiveLaneGate);
        Run(nameof(TestPreprocessorDirectiveGate), TestPreprocessorDirectiveGate);
        Run(nameof(TestRuntimePlatformCheckGate), TestRuntimePlatformCheckGate);
        Run(nameof(TestSingleAxisFilenameGate), TestSingleAxisFilenameGate);
        Run(nameof(TestNativeSdkWallGate), TestNativeSdkWallGate);
        Run(nameof(TestVendorImportWallGate), TestVendorImportWallGate);
        Run(nameof(TestTransportPluginGate), TestTransportPluginGate);
        Run(nameof(TestTransportVendorImportWallGate), TestTransportVendorImportWallGate);
        Run(nameof(TestMarkupWallGate), TestMarkupWallGate);
        Run(nameof(TestMobileContractsGate), TestMobileContractsGate);
        Run(nameof(TestFaGlyphCmapGate), TestFaGlyphCmapGate);
        Run(nameof(TestTelegramSdkImportWallGate), TestTelegramSdkImportWallGate);
        Run(nameof(TestTelegramEnvSeamGate), TestTelegramEnvSeamGate);
        Run(nameof(TestTelegramWireFormatGate), TestTelegramWireFormatGate);
        Run(nameof(TestEnvironmentSeamGate), TestEnvironmentSeamGate);
        Run(nameof(TestEnvironmentHygieneGate), TestEnvironmentHygieneGate);
Run(nameof(TestFlowControlGate), TestFlowControlGate);
Run(nameof(TestMobileStoreComplianceGate), TestMobileStoreComplianceGate);

        Console.WriteLine();
        Console.WriteLine(new string('=', 60));
        Console.WriteLine($"TOTAL: {Passed.Count} passed, {Failed.Count} failed");
        if (Failed.Count == 0)
        {
            Console.WriteLine("All checks passed.");
            return 0;
        }

        Console.WriteLine("\nFailed checks:");
        foreach (var (name, detail) in Failed)
        {
            Console.WriteLine($"  - {name}: {detail}");
        }
        return 1;
    }

    // -----------------------------------------------------------------
    // Tests
    // -----------------------------------------------------------------

    /// <summary>The structural (class/id) fast path against today's real Mostaql markup.</summary>
    private static void TestCurrentMarkupHappyPath()
    {
        var details = DetailParser.Parse(SiteProjectId.From(PlainLong.From(1268113)), PlainString.From(LoadFixture("project_current_markup.html")));

        Check("title parsed from h1", details.Title.Primitive.Value == "مصمم مبدع ومحترف في Canva", details.Title.Primitive.Value);
        Check("budget parsed", details.Budget?.Primitive.Value == "$50.00 - $100.00", details.Budget?.Primitive.Value);
        Check("delivery days parsed", details.DeliveryDays?.Primitive.Value == 10, $"{details.DeliveryDays}");
        Check("owner name parsed", details.Owner.Name.Value == "Abdulrhman S.", details.Owner.Name.Value);
        Check("hire rate 36.36% parsed exactly", details.Owner.HiringRatePercent?.Value == 36.36m, $"{details.Owner.HiringRatePercent}");
        Check("all three skills parsed", details.Skills.Count == 3, string.Join("/", details.Skills.Select(s => s.Name.Primitive.Value)));

        // The description-newlines regression: paragraph structure must survive.
        Check("description keeps paragraph breaks", details.Description.Value.Contains('\n'), Preview(details.Description.Value));
        Check("description keeps the 'المهام:' section header on its own line",
            details.Description.Value.Contains("\nالمهام:\n", StringComparison.Ordinal), Preview(details.Description.Value));
        Check("description is not a run-on single line",
            details.Description.Value.Split('\n').Length >= 5, $"{details.Description.Value.Split('\n').Length} lines");

        var asset = details.Attachments.FirstOrDefault();
        Check("attachment discovered", asset is not null, $"{details.Attachments.Count} attachments");
        Check("attachment extension resolved", asset?.Extension?.Primitive.Value == "docx", asset?.Extension?.Primitive.Value);
        Check("attachment anonymous link requiring auth",
            asset?.RequiresAuth.Value == true && asset.Url is null, asset?.RawUrl?.Value);

        Check("proposal count parsed structurally", details.ProposalCount.Primitive.Value == 5, $"{details.ProposalCount}");
        Check("proposal count source is structural",
            details.FieldProvenance.GetValueOrDefault(FieldKey.ProposalCount)?.Source == ExtractionPath.Structural,
            details.FieldProvenance.GetValueOrDefault(FieldKey.ProposalCount)?.Source.ToString());
    }

    /// <summary>
    /// The core robustness claim: identical data, zero recognizable class/id names, labels
    /// with colons and spelling variants, values in Arabic-Indic numerals.
    /// </summary>
    private static void TestRenamedMarkupSurvivesFullRedesign()
    {
        var details = DetailParser.Parse(SiteProjectId.From(PlainLong.From(1268113)), PlainString.From(LoadFixture("project_renamed_markup.html")));

        Check("title recovered without any h1", details.Title.Primitive.Value == "مصمم مبدع ومحترف في Canva", details.Title.Primitive.Value);
        Check("budget recovered via label-driven walk", details.Budget?.Primitive.Value == "$50.00 - $100.00", details.Budget?.Primitive.Value);
        Check("Arabic-Indic '١٠ أيام' parsed as 10 days", details.DeliveryDays?.Primitive.Value == 10, $"{details.DeliveryDays}");
        Check("owner name recovered from the /u/ profile link", details.Owner.Name.Value == "Abdulrhman S.", details.Owner.Name.Value);
        Check("hire rate recovered from a renamed stat list", details.Owner.HiringRatePercent?.Value == 36.36m, $"{details.Owner.HiringRatePercent}");
        Check("skills recovered by href shape, pagination link excluded",
            details.Skills.Count == 3 && details.Skills.All(s => s.Url?.Primitive.Value.Contains("/skills/") == true),
            string.Join("/", details.Skills.Select(s => s.Name.Primitive.Value)));
        Check("description recovered without .text-wrapper-div",
            details.Description.Value.Contains("المهام:", StringComparison.Ordinal), Preview(details.Description.Value));
        Check("recovered description still keeps its line breaks", details.Description.Value.Contains('\n'), Preview(details.Description.Value));
        Check("attachment recovered with no data-file-type attribute",
            details.Attachments.FirstOrDefault()?.Extension?.Primitive.Value == "docx",
            details.Attachments.FirstOrDefault()?.Extension?.Primitive.Value);

        Check("proposal count inferred from renamed label + Arabic-Indic numeral",
            details.ProposalCount.Primitive.Value == 5, $"{details.ProposalCount}");
        Check("proposal count source is inference",
            details.FieldProvenance.GetValueOrDefault(FieldKey.ProposalCount)?.Source == ExtractionPath.Inference,
            details.FieldProvenance.GetValueOrDefault(FieldKey.ProposalCount)?.Source.ToString());
    }

    /// <summary>
    /// Cross-fixture invariant: a redesign must not change WHAT we extract, only HOW. Any
    /// divergence between the two fixtures is a robustness hole regardless of which one is
    /// "correct", so assert them against each other rather than only against constants.
    /// </summary>
    private static void TestBothFixturesAgreeOnTheSameProject()
    {
        var current = DetailParser.Parse(SiteProjectId.From(PlainLong.From(1268113)), PlainString.From(LoadFixture("project_current_markup.html")));
        var renamed = DetailParser.Parse(SiteProjectId.From(PlainLong.From(1268113)), PlainString.From(LoadFixture("project_renamed_markup.html")));

        Check("title identical across markups", current.Title == renamed.Title, $"{current.Title} vs {renamed.Title}");
        Check("budget identical across markups", current.Budget == renamed.Budget, $"{current.Budget} vs {renamed.Budget}");
        Check("delivery days identical across markups", current.DeliveryDays == renamed.DeliveryDays,
            $"{current.DeliveryDays} vs {renamed.DeliveryDays}");
        Check("owner name identical across markups", current.Owner.Name == renamed.Owner.Name,
            $"{current.Owner.Name} vs {renamed.Owner.Name}");
        Check("hire rate identical across markups", current.Owner.HiringRatePercent == renamed.Owner.HiringRatePercent,
            $"{current.Owner.HiringRatePercent} vs {renamed.Owner.HiringRatePercent}");
        Check("skill names identical across markups",
            current.Skills.Select(s => s.Name).SequenceEqual(renamed.Skills.Select(s => s.Name)),
            string.Join("/", current.Skills.Select(s => s.Name)) + " vs " + string.Join("/", renamed.Skills.Select(s => s.Name)));
    }

    /// <summary>
    /// The Python prototype's adversarial fixture (synonym labels, words split across spans,
    /// deeply nested wrappers, reordered DOM, decoy numbers) - here it must reach the
    /// inference engine rather than throwing, and must not invent completed-only fields.
    /// </summary>
    private static void TestAdversarialPageStillParses()
    {
        var html = LoadFixture("project_adversarial_redesign.html");

        ProjectDetails? details = null;
        try
        {
            details = DetailParser.Parse(SiteProjectId.From(PlainLong.From(1)), PlainString.From(html));
        }
        catch (Exception ex)
        {
            Check("adversarial page does not throw", false, ex.Message);
            return;
        }

        Check("adversarial page does not throw", true);
        Check("title falls back to <title> when the page has no h1",
            details.Title.Primitive.Value == "مشروع جديد بتصميم مختلف تماما", details.Title.Primitive.Value);

        // Duration is a contractual (RequiredDetailFields) key: bare inference can latch onto
        // lookalike numbers, so an inference-only resolution is downgraded to absent — the
        // honest outcome on a page with no anchored duration label. Optional fields like
        // hire_rate still accept inference (asserted below).
        var duration = details.FieldProvenance.GetValueOrDefault(FieldKey.Duration);
        Check("required field duration rejects inference-only resolution",
            duration?.Value is null || duration.Source != ExtractionPath.Inference,
            $"{duration?.Source} '{duration?.Value?.Value}'");

        var hireRate = details.FieldProvenance.GetValueOrDefault(FieldKey.HireRate)?.Value?.Value;
        Check("hire rate inferred from the '%'-adjacent 30, not the contextless one",
            hireRate is not null && hireRate.Contains("30", StringComparison.Ordinal), hireRate);

        Check("hire rate percent value parses to 30", details.Owner.HiringRatePercent?.Value == 30,
            $"{details.Owner.HiringRatePercent}");

        // The page's status is not "مكتمل", so the completed-only fields must stay null even
        // though plausible-looking numbers exist nearby.
        foreach (var field in new[] { "started_since", "deal_date", "delivery_date" })
        {
            var fieldKey = FieldKey.From(PlainString.From(field));
            Check($"completed-only field '{field}' stays null on a non-completed project",
                details.FieldProvenance.GetValueOrDefault(fieldKey)?.Value is null,
                details.FieldProvenance.GetValueOrDefault(fieldKey)?.Value?.Value);
        }
    }

    private static void TestListingPageIdExtraction()
    {
        var summaries = ListingParser.Parse(PlainString.From(LoadFixture("projects_list.html")));

        Check("all three listing rows parsed", summaries.Count == 3, $"{summaries.Count}");
        Check("plain project id extracted", summaries.ElementAtOrDefault(0)?.ProjectId.Primitive.Value == 1268113,
            $"{summaries.ElementAtOrDefault(0)?.ProjectId}");
        Check("numeric slug suffix does not hijack the id", summaries.ElementAtOrDefault(1)?.ProjectId.Primitive.Value == 999001,
            $"{summaries.ElementAtOrDefault(1)?.ProjectId}");
        Check("absolute url with trailing slash parsed", summaries.ElementAtOrDefault(2)?.ProjectId.Primitive.Value == 555222,
            $"{summaries.ElementAtOrDefault(2)?.ProjectId}");
        Check("listing title parsed", summaries.ElementAtOrDefault(0)?.Title.Primitive.Value == "مصمم مبدع ومحترف في Canva",
            summaries.ElementAtOrDefault(0)?.Title.ToString());
        Check("listing proposal number parsed", summaries.ElementAtOrDefault(0)?.ProposalCount.Primitive.Value == 7,
            $"{summaries.ElementAtOrDefault(0)?.ProposalCount}");
        Check("listing proposal count text parsed", summaries.ElementAtOrDefault(0)?.ProposalCountText.Value == "7 عروض",
            $"{summaries.ElementAtOrDefault(0)?.ProposalCountText}");
        Check("listing publish time number parsed", summaries.ElementAtOrDefault(0)?.PublishTimeNumber.Value == 4,
            $"{summaries.ElementAtOrDefault(0)?.PublishTimeNumber}");
        Check("listing publish time text parsed", summaries.ElementAtOrDefault(0)?.PublishTimeText.Value == "منذ 4 ساعات",
            $"{summaries.ElementAtOrDefault(0)?.PublishTimeText}");
        Check("listing proposal number handles singular form", summaries.ElementAtOrDefault(1)?.ProposalCount.Primitive.Value == 12,
            $"{summaries.ElementAtOrDefault(1)?.ProposalCount}");
        Check("listing description parsed",
            summaries.ElementAtOrDefault(0)?.Description.Value == "اريد تصميم علبه كرتون 5 كيلو تمر عجوه",
            $"{summaries.ElementAtOrDefault(0)?.Description}");
    }

    private static void TestNormalizationPrimitives()
    {
        Check("ToAsciiDigits converts Arabic-Indic digits",
            StructuralExtractor.ToAsciiDigits(PlainString.From("١٥ يوما")).Value == "15 يوما",
            StructuralExtractor.ToAsciiDigits(PlainString.From("١٥ يوما")).Value);
        Check("ToAsciiDigits converts extended/Persian digits",
            StructuralExtractor.ToAsciiDigits(PlainString.From("۲۰۲۴")).Value == "2024",
            StructuralExtractor.ToAsciiDigits(PlainString.From("۲۰۲۴")).Value);

        var canonical = StructuralExtractor.NormalizeLabel(PlainString.From("الميزانية"));
        foreach (var variant in new[] { "الميزانية:", " الميزانية ", "الميزانيه", "الميزانية ", "الميزانيّة:" })
        {
            Check($"NormalizeLabel folds '{variant}' onto the canonical label",
                StructuralExtractor.NormalizeLabel(PlainString.From(variant)) == canonical,
                StructuralExtractor.NormalizeLabel(PlainString.From(variant)).Value);
        }

        Check("NormalizeLabel keeps genuinely different labels distinct",
            StructuralExtractor.NormalizeLabel(PlainString.From("الميزانية")) != StructuralExtractor.NormalizeLabel(PlainString.From("مدة التنفيذ")));

        var doc = new HtmlDocument();
        doc.LoadHtml("<div><p>سطر أول</p><p>سطر ثان<br>سطر ثالث</p></div>");
        var multiline = StructuralExtractor.NormalizeMultiline(doc.DocumentNode.SelectSingleNode("//div"));
        Check("NormalizeMultiline turns block boundaries into real line breaks",
            multiline.Value == "سطر أول\nسطر ثان\nسطر ثالث", multiline.Value.Replace("\n", "\\n"));
    }

    private static void TestArabicNameFormatter()
    {
        Check("single word > 2 chars", ArabicNameFormatter.GetInitials(PlainString.From("عميل")).Value == "عم", ArabicNameFormatter.GetInitials(PlainString.From("عميل")).Value);
        Check("single word 1 char", ArabicNameFormatter.GetInitials(PlainString.From("أ")).Value == "أ", ArabicNameFormatter.GetInitials(PlainString.From("أ")).Value);
        Check("null/empty returns fallback", ArabicNameFormatter.GetInitials(null).Value == "؟", ArabicNameFormatter.GetInitials(null).Value);
        Check("strips 'ال' from compound name", ArabicNameFormatter.GetInitials(PlainString.From("أحمد العتيبي")).Value == "أع", ArabicNameFormatter.GetInitials(PlainString.From("أحمد العتيبي")).Value);
        Check("strips 'ال' from both names if present", ArabicNameFormatter.GetInitials(PlainString.From("المهندس المطيري")).Value == "مم", ArabicNameFormatter.GetInitials(PlainString.From("المهندس المطيري")).Value);
        Check("preserves pure 'ال' word if not prefix", ArabicNameFormatter.StripArticle(PlainString.From("ال")).Value == "ال", ArabicNameFormatter.StripArticle(PlainString.From("ال")).Value);
        Check("StripArticle strips 'ال' prefix", ArabicNameFormatter.StripArticle(PlainString.From("العتيبي")).Value == "عتيبي", ArabicNameFormatter.StripArticle(PlainString.From("العتيبي")).Value);
    }

    private static void TestArabicProposalFormatting()
    {
        Check("format 0", ArabicProposalParser.Format(ProposalCount.From(PlainInt.From(0))).Value == "0 عرض", ArabicProposalParser.Format(ProposalCount.From(PlainInt.From(0))).Value);
        Check("format 1", ArabicProposalParser.Format(ProposalCount.From(PlainInt.From(1))).Value == "عرض واحد", ArabicProposalParser.Format(ProposalCount.From(PlainInt.From(1))).Value);
        Check("format 2", ArabicProposalParser.Format(ProposalCount.From(PlainInt.From(2))).Value == "عرضان", ArabicProposalParser.Format(ProposalCount.From(PlainInt.From(2))).Value);
        Check("format 3", ArabicProposalParser.Format(ProposalCount.From(PlainInt.From(3))).Value == "3 عروض", ArabicProposalParser.Format(ProposalCount.From(PlainInt.From(3))).Value);
        Check("format 10", ArabicProposalParser.Format(ProposalCount.From(PlainInt.From(10))).Value == "10 عروض", ArabicProposalParser.Format(ProposalCount.From(PlainInt.From(10))).Value);
        Check("format 11", ArabicProposalParser.Format(ProposalCount.From(PlainInt.From(11))).Value == "11 عرضاً", ArabicProposalParser.Format(ProposalCount.From(PlainInt.From(11))).Value);
        Check("format 25", ArabicProposalParser.Format(ProposalCount.From(PlainInt.From(25))).Value == "25 عرضاً", ArabicProposalParser.Format(ProposalCount.From(PlainInt.From(25))).Value);
    }

    private static void TestTextTruncator()
    {
        Check("no truncation needed", TextTruncator.Truncate(PlainString.From("Hello"), PositiveInt.From(PlainInt.From(10))).Value == "Hello", TextTruncator.Truncate(PlainString.From("Hello"), PositiveInt.From(PlainInt.From(10))).Value);
        Check("truncate with ellipsis", TextTruncator.Truncate(PlainString.From("Hello World"), PositiveInt.From(PlainInt.From(8))).Value == "Hello...", TextTruncator.Truncate(PlainString.From("Hello World"), PositiveInt.From(PlainInt.From(8))).Value);
        Check("truncate null", TextTruncator.Truncate(null, PositiveInt.From(PlainInt.From(5))).Value == "", TextTruncator.Truncate(null, PositiveInt.From(PlainInt.From(5))).Value);
        Check("truncateWords splits nicely", TextTruncator.TruncateWords(PlainString.From("Hello Beautiful World"), PositiveInt.From(PlainInt.From(14))).Value == "Hello...", TextTruncator.TruncateWords(PlainString.From("Hello Beautiful World"), PositiveInt.From(PlainInt.From(14))).Value);
    }

    private static void TestPipelineTelemetryFormatter()
    {
        Check("processing state", PipelineTelemetryFormatter.FormatWorkerState(PlainString.From("Processing")).Value == "يعالج", PipelineTelemetryFormatter.FormatWorkerState(PlainString.From("Processing")).Value);
        Check("completed state", PipelineTelemetryFormatter.FormatWorkerState(PlainString.From("Completed")).Value == "مكتمل", PipelineTelemetryFormatter.FormatWorkerState(PlainString.From("Completed")).Value);
        Check("error state", PipelineTelemetryFormatter.FormatWorkerState(PlainString.From("Error")).Value == "خطأ", PipelineTelemetryFormatter.FormatWorkerState(PlainString.From("Error")).Value);
        Check("idle state", PipelineTelemetryFormatter.FormatWorkerState(PlainString.From("Idle")).Value == "خامل", PipelineTelemetryFormatter.FormatWorkerState(PlainString.From("Idle")).Value);
        Check("format seconds normal", PipelineTelemetryFormatter.FormatSeconds(NonNegativeDouble.From(PlainDouble.From(12.36))).Value == "12.4", PipelineTelemetryFormatter.FormatSeconds(NonNegativeDouble.From(PlainDouble.From(12.36))).Value);
        Check("format seconds >= 100", PipelineTelemetryFormatter.FormatSeconds(NonNegativeDouble.From(PlainDouble.From(120.4))).Value == "120", PipelineTelemetryFormatter.FormatSeconds(NonNegativeDouble.From(PlainDouble.From(120.4))).Value);
        Check("format seconds suffix", PipelineTelemetryFormatter.FormatSecondsSuffix(NonNegativeDouble.From(PlainDouble.From(12.36))).Value == "12.4 ث", PipelineTelemetryFormatter.FormatSecondsSuffix(NonNegativeDouble.From(PlainDouble.From(12.36))).Value);
    }

    private static void TestArabicRelativeTimeParsing()
    {
        Check("parse 'منذ لحظات'", ArabicRelativeTime.ParseRelativeNumber(PlainString.From("منذ لحظات")).Value == 0);
        Check("parse 'منذ دقيقة'", ArabicRelativeTime.ParseRelativeNumber(PlainString.From("منذ دقيقة")).Value == 1);
        Check("parse 'منذ دقيقتين'", ArabicRelativeTime.ParseRelativeNumber(PlainString.From("منذ دقيقتين")).Value == 2);
        Check("parse 'منذ 7 دقائق'", ArabicRelativeTime.ParseRelativeNumber(PlainString.From("منذ 7 دقائق")).Value == 7);
        Check("parse 'منذ ٧ دقائق'", ArabicRelativeTime.ParseRelativeNumber(PlainString.From("منذ ٧ دقائق")).Value == 7);
        Check("parse 'منذ ساعتين'", ArabicRelativeTime.ParseRelativeNumber(PlainString.From("منذ ساعتين")).Value == 2);
        Check("parse 'منذ ساعة'", ArabicRelativeTime.ParseRelativeNumber(PlainString.From("منذ ساعة")).Value == 1);
        Check("parse 'منذ 3 ساعات'", ArabicRelativeTime.ParseRelativeNumber(PlainString.From("منذ 3 ساعات")).Value == 3);
        Check("parse 'منذ يوم'", ArabicRelativeTime.ParseRelativeNumber(PlainString.From("منذ يوم")).Value == 1);
        Check("parse 'منذ يومين'", ArabicRelativeTime.ParseRelativeNumber(PlainString.From("منذ يومين")).Value == 2);
        Check("parse 'منذ 15 يوما'", ArabicRelativeTime.ParseRelativeNumber(PlainString.From("منذ 15 يوما")).Value == 15);
    }

    private static void TestProposalCountForms()
    {
        var cases = new Dictionary<string, int>
        {
            ["عرض واحد"] = 1,
            ["عرضان"] = 2,
            ["عرضين"] = 2,
            ["2 عرض"] = 2,
            ["2 عروض"] = 2,
            ["٣ عروض"] = 3,
            ["أضف أول عرض"] = 0,
        };

        foreach (var (text, expected) in cases)
        {
            var parsed = ArabicProposalParser.Parse(PlainString.From(text));
            Check($"proposal '{text}' numeric value", parsed.Number.Primitive.Value == expected, $"{parsed.Number}");
            Check($"proposal '{text}' display text preserved", parsed.Text.Value == text, parsed.Text.Value);
        }
    }

    private static void TestProposalCountAdversarial()
    {
        var cases = new Dictionary<string, int>
        {
            ["\"25\""] = 25,
            ["'7'"] = 7,
            ["<span>12</span> عروض"] = 12,
            ["&quot;3&quot;"] = 3,
            ["<b>1</b>"] = 1,
            ["عدد المقترحات: ٥"] = 5,
        };

        foreach (var (input, expected) in cases)
        {
            var parsed = ArabicProposalParser.Parse(PlainString.From(input));
            Check($"adversarial proposal '{input}' numeric value", parsed.Number.Primitive.Value == expected, $"{parsed.Number}");

            // Display text should be cleaned of quotes and HTML tags
            var cleanText = input.Replace("\"", "").Replace("'", "").Replace("<span>", "").Replace("</span>", "").Replace("&quot;", "").Replace("<b>", "").Replace("</b>", "");
            Check($"adversarial proposal '{input}' display text cleaned", parsed.Text.Value == cleanText, parsed.Text.Value);
        }
    }

    private static void TestProposalCountJsonRoundTrip()
    {
        var original = new ProjectSummary
        {
            ProjectId = SiteProjectId.From(PlainLong.From(123)),
            Title = ProjectTitle.From(PlainString.From("اختبار JSON")),
            Url = ProjectUrl.From(PlainString.From("https://mostaql.com/project/123")),
            ProposalCount = ProposalCount.From(PlainInt.From(7)),
        };

        var json = System.Text.Json.JsonSerializer.Serialize(original);
        var restored = System.Text.Json.JsonSerializer.Deserialize<ProjectSummary>(json);

        Check("JSON keeps proposal number", restored?.ProposalCount.Primitive.Value == 7,
            restored?.ProposalCount.ToString() ?? "null");
        Check("ArabicProposalParser formats proposal count", ArabicProposalParser.Format(restored?.ProposalCount ?? ProposalCount.From(PlainInt.From(0))).Value == "7 عروض",
            ArabicProposalParser.Format(restored?.ProposalCount ?? ProposalCount.From(PlainInt.From(0))).Value);
    }

    /// <summary>Degenerate inputs must fail loudly and predictably, never silently.</summary>
    private static void TestDegenerateInputs()
    {
        Check("empty html throws ParseException", Throws(() => DetailParser.Parse(SiteProjectId.From(PlainLong.From(1)), PlainString.From(string.Empty))));
        Check("whitespace-only html throws ParseException", Throws(() => DetailParser.Parse(SiteProjectId.From(PlainLong.From(1)), PlainString.From("   "))));
        Check("a page with no title at all throws ParseException",
            Throws(() => DetailParser.Parse(SiteProjectId.From(PlainLong.From(1)), PlainString.From("<html><body><div>لا شيء</div></body></html>"))));
        Check("a non-listing page throws rather than returning an empty feed",
            Throws(() => ListingParser.Parse(PlainString.From("<html><body><p>لا مشاريع</p></body></html>"))));
    }

    /// <summary>
    /// The cookie header is what turns an attachment from a "/register" stub into a real,
    /// downloadable /file/... URL, so its parsing is load-bearing and must survive both export
    /// formats. Uses no real session values.
    /// </summary>
    private static void TestCookieJarParsing()
    {
        var devTools = CookieParser.ParseFile(PlainString.From("mostaqlweb=\"abc%3D\"\nXSRF-TOKEN=\"def\"\n_ga=\"noise\""));
        Check("quoted name=value lines parse and unquote", devTools?.Value == "mostaqlweb=abc%3D; XSRF-TOKEN=def", devTools?.Value);
        Check("analytics cookies are dropped", devTools?.Value.Contains("_ga") == false, devTools?.Value);

        var oneLine = CookieParser.ParseFile(PlainString.From("a=1; b=2; c=3"));
        Check("a single copied Cookie header line parses", oneLine?.Value == "a=1; b=2; c=3", oneLine?.Value);

        var netscape = CookieParser.ParseFile(
            PlainString.From(
                "# Netscape HTTP Cookie File\n" +
                ".mostaql.com\tTRUE\t/\tTRUE\t1799999999\tmostaqlweb\tabc%3D\n" +
                ".mostaql.com\tTRUE\t/\tTRUE\t1799999999\tXSRF-TOKEN\tdef\n"));
        Check("Netscape/curl 7-column export parses", netscape?.Value == "mostaqlweb=abc%3D; XSRF-TOKEN=def", netscape?.Value);
        Check("comment lines are ignored", netscape?.Value.Contains('#') == false, netscape?.Value);

        var duplicated = CookieParser.ParseFile(PlainString.From("mostaqlweb=old\nmostaqlweb=new"));
        Check("a re-login duplicate keeps the last value only", duplicated?.Value == "mostaqlweb=new", duplicated?.Value);

        Check("empty input yields null rather than an empty header", CookieParser.ParseFile(PlainString.From("   ")) is null);
        Check("a file with only analytics yields null", CookieParser.ParseFile(PlainString.From("_gid=x\n_ga=y")) is null);
    }

    // -----------------------------------------------------------------
    // Nafezly (A3) — offline fixture suite
    // -----------------------------------------------------------------

    private static string LoadNafezlyFixture(string filename) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "nafezly", filename));

    // v4: real captured Mostaql markup lives under Fixtures/mostaql (a structure-only excerpt, see the
    // .meta.json), loaded exactly like the nafezly fixtures so the gate proves selectors against real DOM.
    private static string LoadMostaqlFixture(string filename) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "mostaql", filename));

    private static bool ThrowsNafezly(Action action)
    {
        try
        {
            action();
            return false;
        }
        catch (NafezlyParseException)
        {
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void TestSourceReadinessGatesNetwork()
    {
        var uninitialized = new SourceReadiness();
        var threw = false;
        try { uninitialized.WaitAsync().GetAwaiter().GetResult(); }
        catch (InvalidOperationException) { threw = true; }
        Check("uninitialized readiness fails closed", threw);

        var readiness = new SourceReadiness();
        var initialization = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        readiness.Initialize(() => initialization.Task);
        var waiting = readiness.WaitAsync();
        Check("network wait remains blocked until initialization completes", !waiting.IsCompleted);
        initialization.SetResult();
        waiting.GetAwaiter().GetResult();
        Check("network wait completes after initialization", waiting.IsCompletedSuccessfully);
    }

    private static void TestDeferredPreferencesSurfacesWriteFailure()
    {
        DeferredPreferences.FlushAsync().GetAwaiter().GetResult();
        var reported = 0;
        DeferredPreferences.FaultSink = (_, _) => reported++;
        try
        {
            DeferredPreferences.Enqueue(
                NonEmptyString.From(PlainString.From("synthetic-failure")),
                () => Task.FromException(new IOException("synthetic write failure")));
            var threw = false;
            try { DeferredPreferences.FlushAsync().GetAwaiter().GetResult(); }
            catch (IOException) { threw = true; }
            Check("deferred write failure reaches the fault sink", reported == 1, reported.ToString());
            Check("deferred write failure is retained until flush", DeferredPreferences.LastFailure is IOException);
            Check("flush surfaces deferred write failure", threw);
            DeferredPreferences.FlushAsync().GetAwaiter().GetResult();
            Check("flush retains the last failure for diagnostics", DeferredPreferences.LastFailure is IOException);
        }
        finally
        {
            DeferredPreferences.FaultSink = null;
        }
    }

    private static void TestAttachmentRejectsUnapprovedHost()
    {
        var descriptor = MostaqlSource.Instance;
        var registry = new SourceRegistry([descriptor]);
        var jars = new CookieJarProvider([descriptor]);
        var cookieLoads = 0;
        jars.For(descriptor.Id).SecureProvider = () => { cookieLoads++; return SecretCookie.From(PlainString.From("session=secret")); };
        var handler = new StubHttpHandler((_, _) => throw new InvalidOperationException("Network must not be called."));
        var factory = new StubHttpClientFactory(handler);
        var readiness = ReadyReadiness();
        var service = new AssetDownloadService(factory, registry, jars, readiness);
        var asset = new Asset { FileName = PlainString.From("brief.pdf"), RawUrl = NonEmptyString.From(PlainString.From("https://mostaql.com.attacker.example/brief.pdf")), RequiresAuth = PlainBool.True };

        var result = service.ResolveAsync(descriptor.Id, asset).GetAwaiter().GetResult();

        Check("cross-host attachment is rejected", result.Status == AttachmentStatus.ManualDownloadRequired, result.Status.ToString());
        Check("cross-host attachment sends no request", factory.CreateCount == 0 && handler.RequestCount == 0);
        Check("cross-host attachment does not load a cookie", cookieLoads == 0);
    }

    private static void TestAttachmentStreamsSanitizedFile()
    {
        var descriptor = MostaqlSource.Instance;
        var registry = new SourceRegistry([descriptor]);
        var jars = new CookieJarProvider([descriptor]);
        jars.For(descriptor.Id).SecureProvider = () => SecretCookie.From(PlainString.From("session=secret"));
        string? capturedCookie = null;
        Version? capturedVersion = null;
        var handler = new StubHttpHandler((request, _) =>
        {
            capturedCookie = request.Headers.TryGetValues("Cookie", out var values) ? string.Join(";", values) : null;
            capturedVersion = request.Version;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent("hello"u8.ToArray()) });
        });
        var factory = new StubHttpClientFactory(handler);
        var temp = Path.Combine(Path.GetTempPath(), "mostaqlk-attachment-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            var service = new AssetDownloadService(factory, registry, jars, ReadyReadiness(),
                new AssetDownloadOptions { AttachmentDirectory = FilePathBrand.From(PlainString.From(temp)) });
            var asset = new Asset { FileName = PlainString.From("../../brief.pdf"), RawUrl = NonEmptyString.From(PlainString.From("https://mostaql.com/file/1")), RequiresAuth = PlainBool.True };
            var result = service.ResolveAsync(descriptor.Id, asset).GetAwaiter().GetResult();
            Check("approved attachment downloads", result.Status == AttachmentStatus.Downloaded, result.Status.ToString());
            Check("attachment stays in its destination directory", result.LocalPath is not null
                && Path.GetDirectoryName(result.LocalPath.Value.Primitive.Value) == temp, result.LocalPath?.Primitive.Value ?? "null");
            Check("sanitized attachment contains streamed bytes", result.LocalPath is not null
                && File.ReadAllText(result.LocalPath.Value.Primitive.Value) == "hello");
            Check("approved attachment receives only its source cookie", capturedCookie == "session=secret", capturedCookie ?? "null");
            Check("attachment uses exact HTTP/1.1 for ConnectCallback coverage", capturedVersion == HttpVersion.Version11);
            Check("attachment disables redirects and private destinations",
                factory.LastOptions is { AllowAutoRedirect: { Value: false }, RejectPrivateDestinations: { Value: true } });
            Check("attachment leaves no temporary file", Directory.GetFiles(temp, "*.part").Length == 0);
        }
        finally
        {
            Directory.Delete(temp, true);
        }
    }

    private static void TestAttachmentRejectsCrossHostRedirect()
    {
        var descriptor = MostaqlSource.Instance;
        var registry = new SourceRegistry([descriptor]);
        var jars = new CookieJarProvider([descriptor]);
        jars.For(descriptor.Id).SecureProvider = () => SecretCookie.From(PlainString.From("session=secret"));
        var handler = new StubHttpHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Found)
        {
            Headers = { Location = new Uri("https://attacker.example/brief.pdf") },
        }));
        var factory = new StubHttpClientFactory(handler);
        var service = new AssetDownloadService(factory, registry, jars, ReadyReadiness());
        var asset = new Asset { FileName = PlainString.From("brief.pdf"), RawUrl = NonEmptyString.From(PlainString.From("https://mostaql.com/file/1")), RequiresAuth = PlainBool.True };

        var result = service.ResolveAsync(descriptor.Id, asset).GetAwaiter().GetResult();

        Check("cross-host redirect is rejected", result.Status == AttachmentStatus.ManualDownloadRequired, result.Status.ToString());
        Check("cross-host redirect is never requested", handler.RequestCount == 1);
    }

    private static void TestAttachmentEnforcesStreamingLimit()
    {
        var descriptor = MostaqlSource.Instance;
        var registry = new SourceRegistry([descriptor]);
        var jars = new CookieJarProvider([descriptor]);
        var content = new ByteArrayContent("0123456789"u8.ToArray());
        content.Headers.ContentLength = null;
        var handler = new StubHttpHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content }));
        var factory = new StubHttpClientFactory(handler);
        var temp = Path.Combine(Path.GetTempPath(), "mostaqlk-attachment-limit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            var service = new AssetDownloadService(factory, registry, jars, ReadyReadiness(),
                new AssetDownloadOptions { MaxBytes = PositiveLong.From(PlainLong.From(5)), AttachmentDirectory = FilePathBrand.From(PlainString.From(temp)) });
            var asset = new Asset { FileName = PlainString.From("large.pdf"), RawUrl = NonEmptyString.From(PlainString.From("https://mostaql.com/file/large")) };
            var result = service.ResolveAsync(descriptor.Id, asset).GetAwaiter().GetResult();
            Check("stream larger than the cap is rejected", result.Status == AttachmentStatus.ManualDownloadRequired, result.Status.ToString());
            Check("oversized stream leaves no final or temporary file", Directory.GetFiles(temp).Length == 0);
        }
        finally
        {
            Directory.Delete(temp, true);
        }
    }

    private static void TestPublicNetworkPolicy()
    {
        Check("public IPv4 is allowed", PublicNetworkPolicy.IsPublicAddress(IPAddress.Parse("8.8.8.8")).Value);
        Check("public IPv6 is allowed", PublicNetworkPolicy.IsPublicAddress(IPAddress.Parse("2606:4700:4700::1111")).Value);
        string[] blocked =
        [
            "127.0.0.1", "10.0.0.1", "172.16.0.1", "192.168.1.1", "169.254.1.1", "100.64.0.1",
            "::1", "fc00::1", "fe80::1", "2001:db8::1", "::ffff:127.0.0.1",
        ];
        foreach (var value in blocked)
        {
            Check($"non-public address {value} is blocked", !PublicNetworkPolicy.IsPublicAddress(IPAddress.Parse(value)).Value);
        }
    }

    private static void TestDiffEngineQueriesOnlyCandidates()
    {
        var source = SourceId.Mostaql;
        var first = new SourceProjectId(source, SiteProjectId.From(PlainLong.From(1)));
        var second = new SourceProjectId(source, SiteProjectId.From(PlainLong.From(2)));
        var third = new SourceProjectId(source, SiteProjectId.From(PlainLong.From(3)));
        var tracker = new InFlightTracker();
        tracker.TryMarkInFlight(first);
        var committed = new StubKnownStateProvider(new HashSet<SourceProjectId> { second });
        var engine = new DiffEngine(committed, new InFlightSetProvider(tracker));
        var polled = new List<ProjectSummary>
        {
            new() { Source = source, ProjectId = SiteProjectId.From(PlainLong.From(1)), Title = ProjectTitle.From(PlainString.From("one")), Url = ProjectUrl.From(PlainString.From("https://mostaql.com/project/1")), DiscoveredAt = UtcTimestamp.Now() },
            new() { Source = source, ProjectId = SiteProjectId.From(PlainLong.From(2)), Title = ProjectTitle.From(PlainString.From("two")), Url = ProjectUrl.From(PlainString.From("https://mostaql.com/project/2")), DiscoveredAt = UtcTimestamp.Now() },
            new() { Source = source, ProjectId = SiteProjectId.From(PlainLong.From(3)), Title = ProjectTitle.From(PlainString.From("three")), Url = ProjectUrl.From(PlainString.From("https://mostaql.com/project/3")), DiscoveredAt = UtcTimestamp.Now() },
        };

        var result = engine.DiffAsync(polled).GetAwaiter().GetResult();

        Check("candidate-scoped diff succeeds", result.IsOk.Value, result.IsError.Value ? result.Error.ToString() : null);
        Check("committed provider receives only polled candidates", committed.Candidates.SequenceEqual([first, second, third]));
        Check("in-flight candidate is already known", result.Value.AlreadyKnownProjectIds.Contains(first));
        Check("committed candidate is already known", result.Value.AlreadyKnownProjectIds.Contains(second));
        Check("unknown candidate is new", result.Value.NewProjectIds.Count == 1 && result.Value.NewProjectIds.Contains(third));
    }

    private static SourceReadiness ReadyReadiness()
    {
        var readiness = new SourceReadiness();
        readiness.Initialize(() => Task.CompletedTask);
        return readiness;
    }

    private static void TestHeadlessPlatformIdentity()
    {
        Check("headless identity is explicit", CurrentPlatform.Current == AppPlatform.Headless, CurrentPlatform.Current.ToString());
        Check("headless is not Windows or mobile",
            CurrentPlatform.IsHeadless.Value && !CurrentPlatform.IsWindows.Value && !CurrentPlatform.IsMobile.Value);
        Check("headless capability resolves only its own factory",
            PlatformCapability<object>.Resolve(headless: () => new object()) is not null
            && PlatformCapability<object>.WindowsOnly(() => new object()) is null);
    }

    /// <summary>The A3 identity block asserted EXACTLY (brief's fixed inputs), straight off the descriptor.</summary>
    private static void TestNafezlyDescriptorIdentity()
    {
        var d = NafezlySource.Instance;
        Check("nafezly id", d.Id == SourceId.From(PlainString.From("nafezly")), d.Id.ToString());
        Check("DisplayNameAr تنفيذلي", d.DisplayNameAr.Value == "نفذلي", d.DisplayNameAr.Value);
        Check("DisplayNameLatin Nafezly", d.DisplayNameLatin.Value == "Nafezly", d.DisplayNameLatin.Value);
        Check("RailGlyph ن", d.RailGlyph.Value == "ن", d.RailGlyph.Value);
        Check("RailIconImageName icon_nafezly", d.RailIconImageName.Value == "icon_nafezly", d.RailIconImageName.Value);
        Check("Domain nafezly.com", d.Domain.Primitive.Value == "nafezly.com", d.Domain.Primitive.Value);
        Check("currency suffix $", d.CurrencySuffix.Value == "$", d.CurrencySuffix.Value);
        Check("min safe poll 60s", d.MinSafePollIntervalSeconds.Primitive.Value == 60, $"{d.MinSafePollIntervalSeconds}");
        // Nafezly answers a burst above ~6 requests/minute with Cloudflare 429/1015, so its default
        // sits at its own ceiling instead of relying on the clamp to pull an optimistic default down.
        Check("rpm 6", d.DefaultRequestsPerMinute.Primitive.Value == 6, $"{d.DefaultRequestsPerMinute}");
        Check("default rpm within ceiling", d.DefaultRequestsPerMinute.Primitive.Value <= d.MaxRequestsPerMinute.Primitive.Value,
            $"{d.DefaultRequestsPerMinute}>{d.MaxRequestsPerMinute}");
        Check("internal id window fits its band", d.InternalIdBand.Value + d.InternalIdCapacity.Value <= long.MaxValue && d.InternalIdCapacity.Value > 0,
            $"{d.InternalIdBand}+{d.InternalIdCapacity}");
        Check("internal id band 1_000_000_000_000", d.InternalIdBand.Value == 1_000_000_000_000, $"{d.InternalIdBand}");
        Check("cookie key cookie_nafezly", d.CookieSecretKey.Primitive.Value == "cookie_nafezly", d.CookieSecretKey.Primitive.Value);
        Check("legacy cookie key empty (no pre-namespacing history)", d.LegacyCookieSecretKey is null, d.LegacyCookieSecretKey?.ToString() ?? "(null)");
        Check("settings container nafezly", d.SettingsContainerId.Value == "nafezly", d.SettingsContainerId.Value);

        Check("brand light #FFA200", d.Brands.Brand.Primitive.Value == "#FFA200", d.Brands.Brand.Primitive.Value);
        Check("brand ink #9A6100", d.Brands.BrandInk.Primitive.Value == "#9A6100", d.Brands.BrandInk.Primitive.Value);
        Check("brand soft #FFF4DE", d.Brands.BrandSoft.Primitive.Value == "#FFF4DE", d.Brands.BrandSoft.Primitive.Value);
        Check("on-brand #3a2a00", d.Brands.OnBrand.Primitive.Value == "#3a2a00", d.Brands.OnBrand.Primitive.Value);
        Check("link light #9A6100", d.Brands.LinkLight.Primitive.Value == "#9A6100", d.Brands.LinkLight.Primitive.Value);
        Check("link dark #FFB84D", d.Brands.LinkDark.Primitive.Value == "#FFB84D", d.Brands.LinkDark.Primitive.Value);

        Check("capabilities: executor yes", d.Capabilities.HasExecutorInfo.Value, $"{d.Capabilities.HasExecutorInfo}");
        Check("capabilities: supervised no (JS-only facet)", !d.Capabilities.HasSupervisedFlag.Value, $"{d.Capabilities.HasSupervisedFlag}");
        Check("capabilities: session not required", !d.Capabilities.NeedsSessionForFullEnrichment.Value, $"{d.Capabilities.NeedsSessionForFullEnrichment}");

        // BuildListingUrl appends the opaque settings query nafezly expects and defaults the path.
        Check("listing url base", d.BuildListingUrl(null).Primitive.Value == "https://nafezly.com/projects", d.BuildListingUrl(null).Primitive.Value);
        Check("listing url appends opaque query", d.BuildListingUrl(QueryString.From(PlainString.From("specialize=design&page=2"))).Primitive.Value
              == "https://nafezly.com/projects?specialize=design&page=2", d.BuildListingUrl(QueryString.From(PlainString.From("specialize=design&page=2"))).Primitive.Value);
        Check("listing url normalizes leading ?", d.BuildListingUrl(QueryString.From(PlainString.From("?page=1"))).Primitive.Value == "https://nafezly.com/projects?page=1", d.BuildListingUrl(QueryString.From(PlainString.From("?page=1"))).Primitive.Value);
        Check("project url", d.BuildProjectUrl(SiteProjectId.From(PlainLong.From(56540))).Primitive.Value == "https://nafezly.com/project/56540", d.BuildProjectUrl(SiteProjectId.From(PlainLong.From(56540))).Primitive.Value);
        Check("canonical project url carries id-slug shape",
            d.BuildCanonicalProjectUrl(SiteProjectId.From(PlainLong.From(56540)), ProjectTitle.From(PlainString.From("تصميم شعار"))).Primitive.Value
                .StartsWith("https://nafezly.com/project/56540-", StringComparison.Ordinal),
            d.BuildCanonicalProjectUrl(SiteProjectId.From(PlainLong.From(56540)), ProjectTitle.From(PlainString.From("تصميم شعار"))).Primitive.Value);
        Check("absolute url roots a path", d.BuildAbsoluteUrl(PlainString.From("/x")).Primitive.Value == "https://nafezly.com/x", d.BuildAbsoluteUrl(PlainString.From("/x")).Primitive.Value);
        Check("same-site sniff", d.IsSameSiteUrl(HttpUrl.From(PlainString.From("https://nafezly.com/project/1-a"))).Value && !d.IsSameSiteUrl(HttpUrl.From(PlainString.From("https://mostaql.com/x"))).Value);
        Check("same-site rejects deceptive hosts and user info",
            !d.IsSameSiteUrl(HttpUrl.From(PlainString.From("https://nafezly.com.attacker.example/project/1-a"))).Value
            && !d.IsSameSiteUrl(HttpUrl.From(PlainString.From("https://nafezly.com@attacker.example/project/1-a"))).Value);
        Check("same-site rejects non-HTTP schemes", !HttpUrl.TryFrom(PlainString.From("file:///nafezly.com/project/1-a"), out _));
        // Attachment bytes live on nafezly's own Spaces CDN — declared as an attachment-content
        // host (exact match) so downloads approve it without widening same-site page/redirect gates.
        Check("nafezly declares its CDN attachment host",
            d.AttachmentContentHosts.Any(h => h.ToString() == "nafezly-production.fra1.cdn.digitaloceanspaces.com"),
            string.Join(",", d.AttachmentContentHosts.Select(h => h.ToString())));
        Check("nafezly CDN host is NOT same-site (page/redirect gates unaffected)",
            !d.IsSameSiteUrl(HttpUrl.From(PlainString.From("https://nafezly-production.fra1.cdn.digitaloceanspaces.com/uploads/projects/x.jpg"))).Value);

        // The seven specialize facets (query vocabulary as module data).
        Check("seven specialize facets", NafezlyQueryVocabulary.SpecializeFacets.Count == 7, $"{NafezlyQueryVocabulary.SpecializeFacets.Count}");
        Check("development facet label", NafezlyQueryVocabulary.SpecializeFacets.Any(f => f.Slug.Primitive.Value == "development" && f.LabelAr.Value == "برمجة، تطوير المواقع والتطبيقات"));

        // The four defensive state strings (three observed + مغلق) are all mapped.
        Check("state vocabulary has all four", NafezlyStates.All.Count == 4 &&
              NafezlyStates.All.Select(s => s.Value).SequenceEqual(["مفتوح", "تحت التنفيذ", "مكتمل", "مغلق"]),
              string.Join(",", NafezlyStates.All));
    }

    /// <summary>v4 (competitor analysis) §9.5 / D49 / C9 / C10: the descriptor corrections are pinned
    /// here so a later edit cannot silently reintroduce a fabricated currency, invented owner meta,
    /// or a session cookie named something the site ignores.</summary>
    private static void TestV4DescriptorCorrections()
    {
        var mostaql = MostaqlSource.Instance;
        var nafezly = NafezlySource.Instance;

        // C9: Mostaql budgets are USD, not the fabricated riyal — card + details render a "$" suffix,
        // and DetailSchemaRenderer.MoneyNeedsLtr("$") is true, so money is LTR-isolated like nafezly.
        Check("mostaql currency is USD, not the fabricated riyal", mostaql.CurrencySuffix.Value == "$", mostaql.CurrencySuffix.Value);

        // C10: no invented country/join-year. Null makes ProjectCardViewModel.ClientMeta fall back to the
        // neutral placeholder instead of presenting a fabricated fact as scraped truth.
        Check("mostaql owner fallback meta is null (no invented country/year)", mostaql.OwnerFallbackMeta is null, mostaql.OwnerFallbackMeta?.Value ?? "null");

        // R1.3 / §9.5: the site issues mostaqlweb, not mostaql_session; a bare paste must be wrapped
        // under the name the site actually honors, or a live session is stored under an ignored name.
        Check("mostaql session cookie name is mostaqlweb", mostaql.SessionCookieName?.Primitive.Value == "mostaqlweb", mostaql.SessionCookieName?.Primitive.Value ?? "null");

        // §9.5 / D49: nafezly names its real Laravel session cookie (confirmed present in the cookie jar)
        // instead of null, so Settings auto-wraps a bare paste rather than demanding a full export.
        Check("nafezly session cookie name is nfthly_session", nafezly.SessionCookieName?.Primitive.Value == "nfthly_session", nafezly.SessionCookieName?.Primitive.Value ?? "null");
    }

    /// <summary>v4 §4.7 / D48: the shipped parser run against REAL captured Mostaql markup (a
    /// structure-only excerpt, values masked, provenance in the .meta.json). The client on this real
    /// page genuinely has hire-rate 0.00%, 0 open, 0 in-progress, 2 ongoing — so these are the
    /// table-shaped rows §4.7 says must resolve. If they come back null, that is the selector defect.</summary>
    private static void TestMostaqlRealMarkupOwnerStats()
    {
        var details = DetailParser.Parse(SiteProjectId.From(PlainLong.From(1271465)), PlainString.From(LoadMostaqlFixture("detail_anon_1271465.html")));

        Check("real markup parses (owner present)", details.Owner is not null);
        if (details.Owner is not null)
        {
            Check("hire rate resolved from real table row (0.00%)", details.Owner.HiringRatePercent?.Value == 0.0m,
                  $"{details.Owner.HiringRatePercent}");
            Check("open projects count resolved (0)", details.Owner.OpenProjectsCount?.Value == 0,
                  $"{details.Owner.OpenProjectsCount}");
            Check("in-progress count resolved (0)", details.Owner.InProgressProjectsCount?.Value == 0,
                  $"{details.Owner.InProgressProjectsCount}");
            Check("ongoing communications resolved (2)", details.Owner.OngoingCommunicationsCount?.Value == 2,
                  $"{details.Owner.OngoingCommunicationsCount}");
        }
        Check("skills parsed from the real skills block", details.Skills.Count >= 1, $"{details.Skills.Count}");
        Check("owner profession parsed as client_meta (مدير أعمال)", details.ClientMeta?.Primitive.Value == "مدير أعمال", details.ClientMeta?.Primitive.Value);

        // v9: the «نوع المشروع» row the site added with recurring contracts resolves on this
        // fixed-price page; «يتجدد كل» is recurring-only, so it must stay null here.
        Check("project type resolved from real meta row (مبلغ ثابت)", details.ProjectType?.Primitive.Value == "مبلغ ثابت", details.ProjectType?.Primitive.Value);
        Check("renewal period absent on a fixed-price project", details.RenewalPeriod is null, details.RenewalPeriod?.Primitive.Value);
    }

    /// <summary>v9 recurring contracts: the «نوع المشروع» = «عقد متجدد» + «يتجدد كل» = «شهر»
    /// meta rows resolve from the recurring-contract markup shape (structure-only excerpt,
    /// provenance in its .meta.json), and the SchemaMap surfaces both as details rows.</summary>
    private static void TestMostaqlRecurringContractFields()
    {
        var details = DetailParser.Parse(SiteProjectId.From(PlainLong.From(1297604)), PlainString.From(LoadMostaqlFixture("detail_recurring_contract.html")));

        Check("recurring project type resolved (عقد متجدد)", details.ProjectType?.Primitive.Value == "عقد متجدد", details.ProjectType?.Primitive.Value);
        Check("renewal period resolved (شهر)", details.RenewalPeriod?.Primitive.Value == "شهر", details.RenewalPeriod?.Primitive.Value);
        Check("recurring project has no delivery-day count", details.DeliveryDays is null, $"{details.DeliveryDays}");
        Check("budget still resolves alongside the new rows", details.Budget?.Primitive.Value == "$250.00", details.Budget?.Primitive.Value);

        var rows = DetailSchemaRenderer.Render(MostaqlSource.Instance, details)
            .Where(r => r.Section.ToString() == "project")
            .ToList();
        var typeRow = rows.FirstOrDefault(r => r.Key.ToString() == "project_type");
        var renewalRow = rows.FirstOrDefault(r => r.Key.ToString() == "renewal_period");
        Check("schema renders نوع المشروع row", typeRow is not null && typeRow.Value.Value == "عقد متجدد", typeRow?.Value.Value);
        Check("schema renders يتجدد كل row", renewalRow is not null && renewalRow.Value.Value == "شهر", renewalRow?.Value.Value);
        Check("نوع المشروع sits before الميزانية in render order",
            typeRow is not null && rows.FindIndex(r => r.Key.ToString() == "budget") > rows.IndexOf(typeRow),
            string.Join(",", rows.Select(r => r.Key)));
    }

    /// <summary>v4 D48: the gate must prove selectors against REAL captured markup, not only the
    /// hand-authored fixtures authored to match the parser. This asserts the real Mostaql fixture and
    /// its provenance sidecar exist, so silently reverting to synthetic-only proof fails the build.</summary>
    /// <summary>v4 R1.2/§4.6: the anonymous /freelancers catalog parsed from a REAL masked capture
    /// (structure-only excerpt, provenance in its .meta.json). Proves the catalog performer fields —
    /// username identity, star rating, live-presence indicator, completion percent — extract from the
    /// site's actual markup, with no session and no WAF token.</summary>
    private static void TestMostaqlCatalogPerformers()
    {
        var performers = MostaqlCatalogParser.Parse(PlainString.From(LoadMostaqlFixture("catalog_freelancers_excerpt.html")));

        Check("catalog: both real cards parsed", performers.Count == 2, $"{performers.Count}");
        var a = performers.FirstOrDefault(p => p.PerformerKey.Primitive.Value == "fixture-user-A");
        var b = performers.FirstOrDefault(p => p.PerformerKey.Primitive.Value == "fixture-user-B");
        Check("catalog: username slug is the identity key", a is not null && b is not null);
        Check("catalog: source stamped Mostaql", performers.All(p => p.Source == SourceId.From(PlainString.From("mostaql"))));
        Check("catalog: star count becomes the rating", a is not null && a.Rating?.Primitive.Value == 5.0, $"{a?.Rating}");
        Check("catalog: online card carries live presence", a is not null && a.LivePresence is not null, a?.LivePresence?.Value ?? "null");
        Check("catalog: offline card carries NO presence", b is not null && b.LivePresence is null, b?.LivePresence?.Value ?? "null");
        Check("catalog: completion percent parsed (66.67 / 92.86)",
            a is not null && Math.Abs(a.CompletionRate!.Value.Value - 66.67m) < 0.01m
            && b is not null && Math.Abs(b.CompletionRate!.Value.Value - 92.86m) < 0.01m,
            $"{a?.CompletionRate}/{b?.CompletionRate}");
        Check("catalog: profile url kept", a is not null && a.ProfileUrl!.Value.Primitive.Value.Contains("/u/fixture-user-A", StringComparison.Ordinal));

        // Degenerate: empty html throws (honest failure, never an empty-but-success parse).
        Check("catalog: empty html throws", Throws(() => MostaqlCatalogParser.Parse(PlainString.From("   "))));
    }

    private static void TestMostaqlRealFixturesPresent()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "Fixtures", "mostaql");
        var html = Directory.Exists(dir) ? Directory.GetFiles(dir, "*.html") : Array.Empty<string>();
        Check("at least one real Mostaql fixture exists", html.Length >= 1, $"{html.Length} files");
        // every real page ships a .meta.json provenance record (anti-vacuity: a scan that finds none must fail)
        var missingMeta = html.Where(h => !File.Exists(h + ".meta.json")).ToArray();
        Check("every real Mostaql fixture has a .meta.json", missingMeta.Length == 0, string.Join(",", missingMeta));
        Check("scanned at least 1 real fixture file", html.Length >= 1, $"{html.Length}");
    }

    /// <summary>v4 Phase 3 schema invariants over migration 0006 (source isolation, no secret column,
    /// no stored score). Each has an anti-vacuity floor so a scan that matches nothing cannot pass.</summary>
    private static void TestV4SchemaInvariants()
    {
        var root = FindRepoRoot();
        var sql = File.ReadAllText(RepoPaths.RuntimePath(root, "Infrastructure", "Database", "Migrations", "0008_add_competitor_analysis.sql"));

        // G-iso: every v4 table declares an explicit source_id (band disjointness is not the only guard, 0003's rule).
        var tables = System.Text.RegularExpressions.Regex.Matches(
            sql, @"CREATE TABLE IF NOT EXISTS (\w+) \((.*?)\);",
            System.Text.RegularExpressions.RegexOptions.Singleline);
        var withSource = 0;
        var offenders = new List<string>();
        foreach (System.Text.RegularExpressions.Match m in tables)
        {
            if (m.Groups[2].Value.Contains("source_id", StringComparison.Ordinal))
            {
                withSource++;
            }
            else
            {
                offenders.Add(m.Groups[1].Value);
            }
        }
        Check("schema: at least 5 v4 tables are declared", tables.Count >= 5, $"count={tables.Count}");
        Check("G-iso: every v4 table carries source_id", offenders.Count == 0, string.Join(",", offenders));

        // G-nosecret: no cookie/token/secret COLUMN (comments mentioning them are fine; a stored value is not).
        var secretCol = System.Text.RegularExpressions.Regex.Matches(
            sql, @"^\s*(cookie|token|secret|password)\w*\s+(TEXT|INTEGER|REAL)",
            System.Text.RegularExpressions.RegexOptions.Multiline | System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        Check("G-nosecret: no secret-bearing column in migration 0008", secretCol.Count == 0, $"count={secretCol.Count}");

        // G-nostoredscore: the winnability index is derived at read time (R4.12), never a column anywhere.
        var bootstrap = File.ReadAllText(RepoPaths.RuntimePath(root, "Infrastructure", "Database", "Migrations", "0000_bootstrap_v10.sql"));
        var scoreCol = System.Text.RegularExpressions.Regex.Matches(
            sql + "\n" + bootstrap, @"^\s*(score|winnability|win_rate|win_chance|chance)\w*\s+(INTEGER|REAL|TEXT)",
            System.Text.RegularExpressions.RegexOptions.Multiline | System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        Check("G-nostoredscore: no score/winnability column in schema or bootstrap", scoreCol.Count == 0, $"count={scoreCol.Count}");
    }

    private static void TestNafezlyListingPage1()
    {
        var summaries = NafezlyListingParser.Parse(PlainString.From(LoadNafezlyFixture("listing-page1.html")));

        Check("20 nafezly rows parsed", summaries.Count == 20, $"{summaries.Count}");
        var first = summaries[0];
        Check("slug-id 56609", first.ProjectId.Primitive.Value == 56609, $"{first.ProjectId}");
        Check("title present (truncated Arabic)", first.Title.Primitive.Value.Contains("مسوّق", StringComparison.Ordinal), first.Title.Primitive.Value);
        Check("owner name parsed", first.ClientName.Value == "Nasser Alanzi", first.ClientName.Value);
        Check("owner country meta parsed", first.ClientMeta?.Primitive.Value == "السعودية", first.ClientMeta?.Primitive.Value);
        Check("state text raw مفتوح", first.ProjectStatus?.Primitive.Value == "مفتوح", first.ProjectStatus?.Primitive.Value);
        Check("budget text '10 - 25 $'", first.Budget?.Primitive.Value == "10 - 25 $", first.Budget?.Primitive.Value);
        Check("proposals count 2", first.ProposalCount.Primitive.Value == 2, $"{first.ProposalCount}");
        Check("proposals text preserved", first.ProposalCountText.Value == "2 عروض", first.ProposalCountText.Value);
        Check("publish relative 'منذ ساعة' -> 1", first.PublishTimeNumber.Value == 1, $"{first.PublishTimeNumber}");
        // Listing intentionally leaves DeliveryDays null — the authoritative day count is the detail
        // page's JSON-LD workHours (see NafezlyListingParser.ParseRow).
        Check("listing duration not resolved into a day count (detail-owned)", first.DeliveryDays is null, $"{first.DeliveryDays}");
        Check("url is absolute nafezly project", first.Url.Primitive.Value.StartsWith("https://nafezly.com/project/56609-", StringComparison.Ordinal), first.Url.Primitive.Value);

        var ids = summaries.Select(s => s.ProjectId.Primitive.Value).ToList();
        Check("all ids positive", ids.All(id => id > 0));
        Check("ids distinct", ids.Distinct().Count() == ids.Count);
        Check("newest-first ordering", ids.SequenceEqual(ids.OrderByDescending(x => x)), string.Join(",", ids));
        Check("every row has a state + budget", summaries.All(s => s.ProjectStatus is not null && s.Budget is not null));
    }

    private static void TestNafezlyListingFilteredAndPagination()
    {
        var filtered = NafezlyListingParser.Parse(PlainString.From(LoadNafezlyFixture("listing-filtered.html")));
        Check("filtered page still 20 rows (identical grammar)", filtered.Count == 20, $"{filtered.Count}");
        Check("filtered budgets shifted to the 100-250/250-500 ladder",
            filtered.Any(s => s.Budget?.Primitive.Value == "100 - 250 $" || s.Budget?.Primitive.Value == "250 - 500 $"),
            string.Join("|", filtered.Select(s => s.Budget?.Primitive.Value).Distinct()));

        var (prev1, next1) = NafezlyListingParser.ParsePagination(PlainString.From(LoadNafezlyFixture("listing-page1.html")));
        Check("page1 has no prev (disabled)", prev1 is null, prev1?.AsPlain().Value);
        Check("page1 next -> page=2", next1?.AsPlain().Value == "https://nafezly.com/projects?page=2", next1?.AsPlain().Value);

        var (prev2, next2) = NafezlyListingParser.ParsePagination(PlainString.From(LoadNafezlyFixture("listing-page2.html")));
        Check("page2 prev -> page=1", prev2?.AsPlain().Value == "https://nafezly.com/projects?page=1", prev2?.AsPlain().Value);
        Check("page2 next -> page=3", next2?.AsPlain().Value == "https://nafezly.com/projects?page=3", next2?.AsPlain().Value);
    }

    private static void TestNafezlyDetailOpen56540()
    {
        var d = NafezlyDetailParser.Parse(SiteProjectId.From(PlainLong.From(56540)), PlainString.From(LoadNafezlyFixture("detail-open.html")));
        Check("title from JSON-LD contains Cisco Packet Tracer", d.Title.Primitive.Value.Contains("Cisco Packet Tracer", StringComparison.Ordinal), d.Title.Primitive.Value);
        Check("state تحت التنفيذ (fixture name lies: it is in-progress)", d.ProjectStatus?.Primitive.Value == "تحت التنفيذ", d.ProjectStatus?.Primitive.Value);
        Check("budget '10 - 25 $'", d.Budget?.Primitive.Value == "10 - 25 $", d.Budget?.Primitive.Value);
        Check("proposals 72", d.ProposalCount.Primitive.Value == 72, $"{d.ProposalCount}");
        Check("publish 'منذ 23 ساعة' -> 23", d.PublishTimeNumber.Value == 23, $"{d.PublishTimeNumber}");
        Check("duration 3 days (JSON-LD workHours)", d.DeliveryDays?.Primitive.Value == 3, $"{d.DeliveryDays}");
        Check("3 skills from JSON-LD CSV", d.Skills.Count == 3, string.Join("/", d.Skills.Select(s => s.Name.Primitive.Value)));
        Check("skills include Cisco + Arabic labels",
            d.Skills.Any(s => s.Name.Primitive.Value == "Cisco") && d.Skills.Any(s => s.Name.Primitive.Value == "إدارة الشبكات"),
            string.Join("/", d.Skills.Select(s => s.Name.Primitive.Value)));
        Check("owner Anas Osama (app-gate anchor text)", d.Owner.Name.Value == "Anas Osama", d.Owner.Name.Value);
        Check("owner country parsed as client_meta (مصر)", d.ClientMeta?.Primitive.Value == "مصر", d.ClientMeta?.Primitive.Value);
        Check("description keeps section structure", d.Description.Value.Contains("المهام", StringComparison.Ordinal), Preview(d.Description.Value));
        Check("budget field provenance recorded", d.FieldProvenance.TryGetValue(FieldKey.Budget, out var bProv) && bProv.Source is ExtractionPath.Structural or ExtractionPath.JsonLd, d.FieldProvenance.GetValueOrDefault(FieldKey.Budget)?.Source.ToString());
        Check("duration field provenance recorded", d.FieldProvenance.ContainsKey(FieldKey.Duration), d.FieldProvenance.GetValueOrDefault(FieldKey.Duration)?.Source.ToString());
    }

    private static void TestNafezlyDetailInProgress56515()
    {
        var d = NafezlyDetailParser.Parse(SiteProjectId.From(PlainLong.From(56515)), PlainString.From(LoadNafezlyFixture("detail-in-progress.html")));
        Check("state مكتمل (fixture name lies: it is completed)", d.ProjectStatus?.Primitive.Value == "مكتمل", d.ProjectStatus?.Primitive.Value);
        Check("proposals 43", d.ProposalCount.Primitive.Value == 43, $"{d.ProposalCount}");
        Check("budget '10 - 25 $'", d.Budget?.Primitive.Value == "10 - 25 $", d.Budget?.Primitive.Value);
        Check("publish 'منذ يوم' -> 1", d.PublishTimeNumber.Value == 1, $"{d.PublishTimeNumber}");
        Check("duration 1 day", d.DeliveryDays?.Primitive.Value == 1, $"{d.DeliveryDays}");
        Check("skills deduped (HTML/CSS repeated in CSV)", d.Skills.Count == d.Skills.Select(s => s.Name).Distinct().Count() && d.Skills.Count > 0,
            string.Join("/", d.Skills.Select(s => s.Name.Primitive.Value)));
        Check("owner دليل الخير", d.Owner.Name.Value == "دليل الخير", d.Owner.Name.Value);
    }

    private static void TestNafezlyDetailExtra56573()
    {
        var d = NafezlyDetailParser.Parse(SiteProjectId.From(PlainLong.From(56573)), PlainString.From(LoadNafezlyFixture("detail-extra.html")));
        Check("state مفتوح", d.ProjectStatus?.Primitive.Value == "مفتوح", d.ProjectStatus?.Primitive.Value);
        Check("budget '50 - 100 $'", d.Budget?.Primitive.Value == "50 - 100 $", d.Budget?.Primitive.Value);
        Check("proposals 30", d.ProposalCount.Primitive.Value == 30, $"{d.ProposalCount}");
        Check("duration 7 days", d.DeliveryDays?.Primitive.Value == 7, $"{d.DeliveryDays}");
        Check("Laravel/PHP skills present", d.Skills.Any(s => s.Name.Primitive.Value == "Laravel") && d.Skills.Any(s => s.Name.Primitive.Value == "PHP"),
            string.Join("/", d.Skills.Select(s => s.Name.Primitive.Value)));
        Check("owner Saudisader Sader", d.Owner.Name.Value == "Saudisader Sader", d.Owner.Name.Value);
    }

    /// <summary>Fields the anonymous HTML never shows stay null/empty — never guessed.</summary>
    private static void TestNafezlyNullableAbsentFields()
    {
        var d = NafezlyDetailParser.Parse(SiteProjectId.From(PlainLong.From(56540)), PlainString.From(LoadNafezlyFixture("detail-open.html")));
        Check("attachments absent-by-default (no public list)", d.Attachments.Count == 0, $"{d.Attachments.Count}");
        Check("owner rating null (app-gated)", d.Owner.Rating is null, $"{d.Owner.Rating}");
        Check("owner hiring rate null (absent on nafezly)", d.Owner.HiringRatePercent is null, $"{d.Owner.HiringRatePercent}");
        Check("owner completed count null (absent)", d.Owner.CompletedProjectsCount is null, $"{d.Owner.CompletedProjectsCount}");
        Check("owner profile url null (js app-gate, no real url)", d.Owner.ProfileUrl is null, d.Owner.ProfileUrl?.Primitive.Value);
        Check("owner avatar captured", d.Owner.AvatarUrl?.Primitive.Value.Contains("digitaloceanspaces.com") == true, d.Owner.AvatarUrl?.Primitive.Value);
        Check("enrichment status Enriched on a good page", d.EnrichmentStatus == EnrichmentStatus.Enriched, d.EnrichmentStatus.ToString());
    }

    private static void TestNafezlyDegenerateInputs()
    {
        Check("nafezly empty html throws", ThrowsNafezly(() => NafezlyDetailParser.Parse(SiteProjectId.From(PlainLong.From(1)), PlainString.From(string.Empty))));
        Check("nafezly whitespace html throws", ThrowsNafezly(() => NafezlyDetailParser.Parse(SiteProjectId.From(PlainLong.From(1)), PlainString.From("   "))));
        Check("nafezly non-listing page throws", ThrowsNafezly(() => NafezlyListingParser.Parse(PlainString.From("<html><body><p>لا مشاريع</p></body></html>"))));
        Check("nafezly listing empty html throws", ThrowsNafezly(() => NafezlyListingParser.Parse(PlainString.From(string.Empty))));
    }

    /// <summary>
    /// Required-field contract gate: a detail page that yields a title but loses a contractual
    /// card row (budget/status/duration) is gated or drifted — it must surface EnrichmentStatus.Failed,
    /// never Enriched-with-nulls. Recurring contracts are exempt from duration by site design.
    /// </summary>
    private static void TestEnrichmentContractGate()
    {
        // --- Mostaql: intact fixture stays Enriched; budget row removed -> Failed. ---
        var goodMostaql = DetailParser.Parse(
            SiteProjectId.From(PlainLong.From(1271465)),
            PlainString.From(LoadMostaqlFixture("detail_anon_1271465.html")));
        Check("mostaql intact page is Enriched", goodMostaql.EnrichmentStatus == EnrichmentStatus.Enriched,
            goodMostaql.EnrichmentStatus.ToString());

        var noBudgetMostaql = Regex.Replace(
            LoadMostaqlFixture("detail_anon_1271465.html"),
            @"<div\s+class=""meta-row[^""]*"">\s*<div class=""meta-label""[^>]*>\s*الميزانية\s*</div>.*?</div>\s*</div>",
            string.Empty,
            RegexOptions.Singleline);
        Check("mostaql fixture actually lost the budget row", !noBudgetMostaql.Contains("الميزانية"));
        var gatedMostaql = DetailParser.Parse(SiteProjectId.From(PlainLong.From(1271465)), PlainString.From(noBudgetMostaql));
        Check("mostaql page missing budget is Failed, not Enriched-with-nulls",
            gatedMostaql.EnrichmentStatus == EnrichmentStatus.Failed,
            $"{gatedMostaql.EnrichmentStatus} budget={gatedMostaql.Budget?.Primitive.Value} prov={Prov(gatedMostaql, FieldKey.Budget)}");
        Check("gated mostaql page keeps enriched_at empty", gatedMostaql.EnrichedAt is null, $"{gatedMostaql.EnrichedAt}");

        // Recurring contract: «يتجدد كل» replaces «مدة التنفيذ», so null delivery days is legal.
        var recurring = DetailParser.Parse(
            SiteProjectId.From(PlainLong.From(1297604)),
            PlainString.From(LoadMostaqlFixture("detail_recurring_contract.html")));
        Check("mostaql recurring contract stays Enriched without duration",
            recurring.EnrichmentStatus == EnrichmentStatus.Enriched && recurring.DeliveryDays is null,
            $"{recurring.EnrichmentStatus} days={recurring.DeliveryDays}");

        // --- Nafezly: intact fixture stays Enriched; budget row removed -> Failed. ---
        var goodNafezly = NafezlyDetailParser.Parse(
            SiteProjectId.From(PlainLong.From(56540)),
            PlainString.From(LoadNafezlyFixture("detail-open.html")));
        Check("nafezly intact page is Enriched", goodNafezly.EnrichmentStatus == EnrichmentStatus.Enriched,
            goodNafezly.EnrichmentStatus.ToString());

        var noBudgetNafezly = Regex.Replace(
            LoadNafezlyFixture("detail-open.html"),
            @"<div class=""col-6 col-md-7 col-lg-6 col-xl-5 text-right\s+p-1""[^>]*>\s*الميزانية\s*</div>\s*<div class=""col-6 col-md-5 col-lg-6 col-xl-7 px-0 text-right p-1 font-1""[^>]*>.*?</div>",
            string.Empty,
            RegexOptions.Singleline);
        Check("nafezly fixture actually lost the budget row", !noBudgetNafezly.Contains("الميزانية"));
        var gatedNafezly = NafezlyDetailParser.Parse(SiteProjectId.From(PlainLong.From(56540)), PlainString.From(noBudgetNafezly));
        Check("nafezly page missing budget is Failed, not Enriched-with-nulls",
            gatedNafezly.EnrichmentStatus == EnrichmentStatus.Failed,
            $"{gatedNafezly.EnrichmentStatus} budget={gatedNafezly.Budget?.Primitive.Value} prov={Prov(gatedNafezly, FieldKey.Budget)}");
        Check("gated nafezly page keeps enriched_at empty", gatedNafezly.EnrichedAt is null, $"{gatedNafezly.EnrichedAt}");
    }

    private static string Prov(ProjectDetails d, FieldKey field) =>
        d.FieldProvenance.TryGetValue(field, out var r)
            ? $"{r.Source}/{r.Confidence.Value:F2} '{r.Value?.Value}'"
            : "none";

    /// <summary>
    /// v4 R2.2 / plan §3: the profile page is the FIRST real consumer of <c>ISourcePageContribution</c>
    /// (the seam existed with no implementer since v3). The invariant that matters is not that the page
    /// exists — it is that a per-source entry needs ZERO shared-code edits, so a scan of the modules'
    /// contributions plus the two registration lines is the whole proof. The <c>scanned &gt;= 2</c> floor
    /// is here because a directory-wide scan that matches nothing has passed vacuously in this repo once.
    /// </summary>
    private static void TestV4ProfilePageContributions()
    {
        var root = FindRepoRoot();
        var contributions = new List<string>();
        var sourcesDir = Path.Combine(root, RepoPaths.SourcesRoot);
        if (Directory.Exists(sourcesDir))
        {
            foreach (var file in Directory.EnumerateFiles(sourcesDir, "*.cs", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (rel.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
                    || rel.Contains("/obj/", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (File.ReadAllText(file).Contains(": ISourcePageContribution", StringComparison.Ordinal))
                {
                    contributions.Add(file);
                }
            }
        }

        Check("every registered source contributes its own profile entry",
            contributions.Count >= 2, $"scanned={contributions.Count}");

        foreach (var file in contributions)
        {
            var text = File.ReadAllText(file);
            var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            Check($"profile entry {rel} routes the shared profile page",
                text.Contains("AppRouteNames.ProfilePageName", StringComparison.Ordinal)
                && text.Contains("SourceId", StringComparison.Ordinal)
                && text.Contains("ملفي", StringComparison.Ordinal), rel);
        }

        // The route the contributions name must actually resolve, or the rail button throws on tap.
        // Desktop registers ProfilePage as a detail route; Mobile exposes it as a Shell TabBar item.
        var desktopShellPath = RepoPaths.DesktopPath(root, "AppShell.xaml.cs");
        var desktopShell = File.Exists(desktopShellPath) ? File.ReadAllText(desktopShellPath) : string.Empty;
        Check("the profile route is registered as a detail route (apps/desktop)",
            desktopShell.Contains("Routing.RegisterRoute(AppRoutes.ProfilePageName, typeof(MostaqlK.Features.Profile.Views.ProfilePage))",
                StringComparison.Ordinal), desktopShellPath);

        foreach (var appRoot in new[] { RepoPaths.DesktopRoot, RepoPaths.MobileRoot })
        {
            var mauiPath = RepoPaths.TierPath(root, appRoot, "MauiProgram.cs");
            var maui = File.Exists(mauiPath) ? File.ReadAllText(mauiPath) : string.Empty;
            Check($"the profile page and its view-model are container-registered ({appRoot})",
                maui.Contains("AddTransient<ProfilePage>()", StringComparison.Ordinal)
                && maui.Contains("AddTransient<ProfileEntryViewModel>()", StringComparison.Ordinal), mauiPath);
        }

        // The view surface: Desktop keeps its XAML platform layout; Mobile uses its single canonical
        // C# ProfilePage (the legacy ProfileMobileLayout.xaml duplicate was retired).
        Check("both platform views exist for the profile page",
            File.Exists(RepoPaths.DesktopPath(root, "Features", "Profile", "Views", "Layouts", "ProfileWindowsLayout.xaml"))
            && File.Exists(RepoPaths.MobilePath(root, "Features", "Profile", "Views", "ProfilePage.cs")));

        // R2.1: the query string is now an OUTPUT of the stored model, so the wizard that used to be
        // its only writer must go through the profile repository — otherwise the two writers disagree.
        var onboarding = File.ReadAllText(RepoPaths.MauiSharedPath(root, "Services", "Onboarding", "OnboardingStateService.cs"));
        Check("onboarding writes the same profile model the page edits (R2.2)",
            onboarding.Contains("IUserProfileRepository", StringComparison.Ordinal)
            && onboarding.Contains("UpsertAsync(", StringComparison.Ordinal));
    }

    /// <summary>
    /// v4 R3.4 / §4.2: the offer rows were always in the page and the shipped parser counted them and
    /// threw the identities away (NafezlyDetailParser only ever produced a number). Driven against the
    /// REAL captured detail fixtures, not authored markup, so the class names and the avatar-URL shape
    /// are the site's.
    /// </summary>
    private static void TestNafezlyBidderRows()
    {
        static HtmlNode Load(string fixture)
        {
            var doc = new HtmlDocument();
            doc.LoadHtml(LoadNafezlyFixture(fixture));
            return doc.DocumentNode;
        }

        var open = MostaqlK.Sources.Nafezly.Parsing.NafezlyBidderParser.Parse(Load("detail-open.html"), SiteProjectId.From(PlainLong.From(56540)));
        var inProgress = MostaqlK.Sources.Nafezly.Parsing.NafezlyBidderParser.Parse(Load("detail-in-progress.html"), SiteProjectId.From(PlainLong.From(56515)));

        Check("bidders are read off the real offer rows", open.Count > 0, $"count={open.Count}");
        Check("every bidder row carries the site's project number and this source",
            open.All(b => b.SiteProjectId.Primitive.Value == 56540 && b.Source == SourceId.From(PlainString.From("nafezly"))));
        Check("identity is the numeric avatar id (R3.2)",
            open.Count(b => b.IsResolvedIdentity.Value) == open.Count - 1
            && open.Where(b => b.IsResolvedIdentity.Value).All(b => b.PerformerKey.Primitive.Value.All(char.IsDigit) && b.PerformerKey.Primitive.Value.Length >= 5),
            $"{open.Count(b => b.IsResolvedIdentity.Value)}/{open.Count} resolved");
        Check("the one row whose page carries no avatar is kept and marked unresolved, never dropped",
            open.Count(b => !b.IsResolvedIdentity.Value) == 1
            && open.Single(b => !b.IsResolvedIdentity.Value).PerformerKey.Primitive.Value.StartsWith("offer:", StringComparison.Ordinal)
            && open.Single(b => !b.IsResolvedIdentity.Value).DisplayName is not null);
        Check("keys are unique per project",
            open.Select(b => b.PerformerKey.Primitive.Value).Distinct(StringComparer.Ordinal).Count() == open.Count);
        Check("the offer's opening text is stored verbatim including the site's own cut (R3.1)",
            open.Any(b => b.BidText is not null && b.BidText.Value.Value.Contains("السلام عليكم", StringComparison.Ordinal)),
            open.FirstOrDefault()?.BidText is { } t ? t.Value[..Math.Min(40, t.Value.Length)] : "(null)");
        Check("the display name is read without the star markup riding along",
            open.Any(b => b.DisplayName is not null && !b.DisplayName.Value.Value.Contains("fa-star", StringComparison.Ordinal))
            && open.All(b => b.DisplayName is null || !b.DisplayName.Value.Value.Contains("\n", StringComparison.Ordinal)));
        Check("an anonymous offer row states no price and no delivery days, so none is invented (§4.3)",
            open.All(b => b.BidAmount is null && b.DeliveredDays is null && b.State is null));
        Check("the server offer id is read from data-type_id even though it is not a storage column",
            open.Any(b => b.OfferId is not null && b.OfferId.Value.Value.All(char.IsDigit)),
            open.FirstOrDefault()?.OfferId?.Value ?? "(null)");

        // The count the shipped parser already shows and the number of identities found must agree,
        // or the feed's «عدد المتقدمين» and the bidder list are two different truths about one page.
        var detail = NafezlyDetailParser.Parse(SiteProjectId.From(PlainLong.From(56540)), PlainString.From(LoadNafezlyFixture("detail-open.html")));
        Check("bidder identities found == the proposal count the card already shows",
            open.Count == detail.ProposalCount.Primitive.Value, $"bidders={open.Count} proposals={detail.ProposalCount}");
        Check("the detail model carries the rows into the pipeline (R3.5 capture-with-detail)",
            detail.Bidders.Count == open.Count
            && detail.Bidders.All(b => b.Source == SourceId.From(PlainString.From("nafezly")) && b.SiteProjectId.Primitive.Value == 56540),
            $"on model={detail.Bidders.Count}");

        var scanned = open.Count + inProgress.Count;
        Check("both real detail fixtures yield rows", scanned >= 2, $"scanned={scanned}");
    }

    /// <summary>
    /// The rule <see cref="SourceCapabilities"/> states but nothing enforced until now: a source may
    /// claim a capability only once the extraction that yields it exists in that same module. A claim
    /// without an extractor is exactly the empty section the record was built to prevent, and it is
    /// invisible in a screenshot review because "nothing here" looks like "nothing there".
    /// Mostaql's bidder claim is checked in the other direction too: R4.9 says its pill does not ship
    /// until one real page proves the bid count is extractable, so claiming it early is a failure.
    /// </summary>
    private static void TestV4CapabilityNeedsExtractor()
    {
        var root = FindRepoRoot();
        var claims = 0;

        foreach (var (module, dir) in new[]
        {
            ("Mostaql", RepoPaths.SourceMostaqlPath(root)),
            ("Nafezly", RepoPaths.SourceNafezlyPath(root)),
        })
        {
            if (!Directory.Exists(dir))
            {
                continue;
            }

            var descriptorText = string.Join('\n',
                Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories)
                    .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                        && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
                    .Select(f => File.ReadAllText(f)));
            var moduleHasBidderExtractor = descriptorText.Contains("NafezlyBidderParser", StringComparison.Ordinal)
                || descriptorText.Contains("MostaqlBidderParser", StringComparison.Ordinal);

            if (descriptorText.Contains("HasBidderRows: PlainBool.True", StringComparison.Ordinal))
            {
                claims++;
                Check($"{module} may claim HasBidderRows only with an extractor in its own module",
                    moduleHasBidderExtractor);
            }
        }

        Check("at least one source claims the bidder capability", claims >= 1, $"claims={claims}");

        // R4.9, stated as a fact rather than a comment: Mostaql's offer count has never been shown
        // extractable on a real page, so its surface must not light up.
        var mostaqlText = File.ReadAllText(RepoPaths.SourceMostaqlPath(root, "MostaqlSource.cs"));
        Check("Mostaql does NOT claim bidder rows (R4.9 — no real page has proven it)",
            !mostaqlText.Contains("HasBidderRows: PlainBool.True", StringComparison.Ordinal));

        // And the shared UI must reach the section through the capability, never through a source name.
        var detailsVm = File.ReadAllText(
            RepoPaths.MauiSharedPath(root, "Features", "Projects", "ViewModels", "ProjectDetailsViewModel.cs"));
        Check("the bidder section is capability-gated in shared code",
            detailsVm.Contains("Capabilities.HasBidderRows", StringComparison.Ordinal));
    }

    /// <summary>
    /// D52's one hard requirement, expressed as a scan: the avatar file must live UNDER the Data
    /// folder, because the first-launch migration recurses <c>Data</c> and <c>Settings</c> and
    /// nothing else. A prettier sibling directory would work exactly until the next version bump,
    /// where it would silently drop the user's picture — the failure mode <c>AppPaths</c> exists to
    /// prevent, and the kind no test catches by running, only by reading.
    /// </summary>
    private static void TestV4AvatarLivesInTheCopySet()
    {
        var root = FindRepoRoot();
        var appPaths = File.ReadAllText(RepoPaths.MauiSharedPath(root, "Core", "Platform", "AppPaths.cs"));
        var avatarGetter = appPaths.IndexOf("public static string AvatarDirectory", StringComparison.Ordinal);
        Check("the avatar directory exists", avatarGetter >= 0);
        if (avatarGetter < 0)
        {
            return;
        }

        var body = appPaths[avatarGetter..Math.Min(appPaths.Length, avatarGetter + 700)];
        Check("the avatar directory is built from DataDirectory, so the version-migration copy set carries it",
            body.Contains("Path.Combine(DataDirectory", StringComparison.Ordinal),
            body[..Math.Min(200, body.Length)].Replace('\n', ' '));

        var store = File.ReadAllText(RepoPaths.RuntimePath(root, "Services", "ProfileAvatarStore.cs"));
        foreach (var appRoot in new[] { RepoPaths.DesktopRoot, RepoPaths.MobileRoot })
        {
            var mauiProgramPath = RepoPaths.TierPath(root, appRoot, "MauiProgram.cs");
            var mauiProgram = File.Exists(mauiProgramPath) ? File.ReadAllText(mauiProgramPath) : string.Empty;
            Check($"the avatar store writes through AppPaths.AvatarDirectory and nowhere else ({appRoot})",
                mauiProgram.Contains("new ProfileAvatarStore(FilePathBrand.From(PlainString.From(AppPaths.AvatarDirectory)))", StringComparison.Ordinal)
                || mauiProgram.Contains("new ProfileAvatarStore(AppPaths.AvatarDirectory)", StringComparison.Ordinal), mauiProgramPath);
        }
        Check("an avatar write lands through a temp name, never straight onto the live file",
            store.Contains(".part", StringComparison.Ordinal));
        Check("the picked file is copied, never moved — it belongs to another app",
            store.Contains("File.Copy(", StringComparison.Ordinal)
            && !store.Contains("File.Move(picked", StringComparison.Ordinal));
    }

    /// <summary>
    /// G-nosecret (plan §6). Two rules the v4 record states and nothing enforced: secret material
    /// never reaches a snapshot row or a <c>fields_json</c> writer, and the bot-filter vocabulary
    /// stays inside the two places that may know it. The second rule is the isolation one — if
    /// <c>aws-waf-token</c> or a token provider type appears in shared Services/UI, then shared code
    /// has learned an origin's name, which is §1 I1 broken by a different door than a source string.
    /// Floor: the scan must actually read the shared directories it claims to cover.
    /// </summary>
    private static void TestV4NoSecretsAndNoTokenVocabularyInSharedCode()
    {
        var root = FindRepoRoot();
        string[] bannedDirs =
        [
            $"{RepoPaths.CapabilitiesRoot}/Core/Analysis",
            $"{RepoPaths.RuntimeRoot}/Services",
            $"{RepoPaths.RuntimeRoot}/Infrastructure/Database",
            .. RepoPaths.AllMauiClientRoots.SelectMany(r => new[] { $"{r}/Features", $"{r}/UI", $"{r}/Services" }),
        ];
        var tokenVocabulary = new[] { "aws-waf-token", "IWafTokenProvider", "ITokenMint", "WafToken", "gokuProps" };
        var scanned = 0;
        var hits = new List<string>();

        foreach (var dir in bannedDirs)
        {
            var path = Path.Combine(root, dir);
            if (!Directory.Exists(path))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(path, "*.cs", SearchOption.AllDirectories))
            {
                scanned++;
                var text = File.ReadAllText(file);
                foreach (var needle in tokenVocabulary)
                {
                    if (text.Contains(needle, StringComparison.Ordinal))
                    {
                        hits.Add($"{Path.GetRelativePath(root, file).Replace('\\', '/')} mentions '{needle}'");
                    }
                }
            }
        }

        Check("the shared-code scan actually covered the shared directories", scanned >= 200, $"scanned={scanned}");
        Check("no shared code learns the bot-filter's name", hits.Count == 0, string.Join(" | ", hits));

        // The other half: a snapshot row stores facts, never evidence about the session that read
        // them. Two rules for what counts as a leak, learned the hard way when this gate first ran:
        // SQL *comments* that state the rule ("no cookie/token ever lands here") are not columns, and
        // `cancellationToken` is not a token. A scan that flags its own documentation teaches nobody
        // and gets muted inside a week — so comments go first, in both dialects.
        static string StripComments(string text) => string.Join('\n', text
            .Split('\n')
            .Where(l =>
            {
                var t = l.TrimStart();
                return !t.StartsWith("--", StringComparison.Ordinal)
                    && !t.StartsWith("//", StringComparison.Ordinal)
                    && !t.StartsWith("///", StringComparison.Ordinal);
            }));

        static string StripCancellation(string text) => text
            .Replace("cancellationToken", "ct", StringComparison.OrdinalIgnoreCase);

        var snapshotSql = StripCancellation(StripComments(File.ReadAllText(
            RepoPaths.RuntimePath(root, "Infrastructure", "Database", "ProfileSnapshotRepository.cs"))));
        Check("the snapshot writer never names a cookie or a token",
            !snapshotSql.Contains("cookie", StringComparison.OrdinalIgnoreCase)
            && !snapshotSql.Contains("token", StringComparison.OrdinalIgnoreCase));

        var migrationSql = StripComments(File.ReadAllText(
            RepoPaths.RuntimePath(root, "Infrastructure", "Database", "Migrations", "0008_add_competitor_analysis.sql")));
        Check("no v4 migration declares a cookie/token column",
            !migrationSql.Contains("cookie", StringComparison.OrdinalIgnoreCase)
            && !migrationSql.Contains("token", StringComparison.OrdinalIgnoreCase));

        // And the provider that DOES hold a token must never log the value — only its counters.
        var provider = File.ReadAllText(
            RepoPaths.SourceMostaqlPath(root, "MostaqlWafTokenProvider.cs"));
        var logged = string.Concat(provider.Split('\n')
            .SkipWhile(_ => false)
            .Where(l => l.Contains("InteractionLogger.Mark", StringComparison.Ordinal)
                        || l.Contains("new {", StringComparison.Ordinal)));
        Check("the token provider logs counters only",
            (logged.Contains("attempts = _mintAttempts", StringComparison.Ordinal)
                || (logged.Contains("attempts", StringComparison.Ordinal) && logged.Contains("successes", StringComparison.Ordinal)))
            && !logged.Contains("minted", StringComparison.Ordinal)
            && !logged.Contains("_cachedToken", StringComparison.Ordinal),
            logged.Replace('\n', ' ')[..Math.Min(160, logged.Length)].Trim());
    }

    /// <summary>
    /// v4 D10 / R1.4: a dead Mostaql session is HTTP 200, so the only honest detector is the body.
    /// Driven against the two shapes §2.4 measured — a 2,219-byte accounts.hsoub.com shell and a
    /// ~200 KB bids page titled «العروض الخاصة بي» — plus the third case the same investigation
    /// found, the WAF interstitial, which is neither alive nor expired.
    /// </summary>
    private static void TestMostaqlSessionProbeDiscriminatesByBodyNotStatus()
    {
        const int shellBytes = 2_219;
        const int pageBytes = 200_000;

        var shell = new string('x', shellBytes)
            .Insert(0, "<html><script src=\"https://accounts.hsoub.com/app.js\"></script></html>");
        var alive = new string('x', pageBytes)
            .Insert(0, "<title>العروض الخاصة بي | مستقل</title>");
        var challenge = new string('x', 1_983).Insert(0, "<html>window.gokuProps={token:'t'};</html>");
        var bigButWrong = new string('x', pageBytes).Insert(0, "<title>شيء آخر</title>");

        Check("the logged-out shell reads EXPIRED even though its status was 200",
            MostaqlK.Sources.Mostaql.MostaqlSessionSignal.Classify(PlainString.From(shell)) == SessionProbeState.Expired);
        Check("the real bids page reads ALIVE",
            MostaqlK.Sources.Mostaql.MostaqlSessionSignal.Classify(PlainString.From(alive)) == SessionProbeState.Alive);
        Check("a WAF interstitial reads BLOCKED, never expired — it is not the user's fault",
            MostaqlK.Sources.Mostaql.MostaqlSessionSignal.Classify(PlainString.From(challenge)) == SessionProbeState.Blocked);
        Check("a large page without the alive marker is UNKNOWN, not assumed alive",
            MostaqlK.Sources.Mostaql.MostaqlSessionSignal.Classify(PlainString.From(bigButWrong)) == SessionProbeState.Unknown);
        Check("an empty body is UNKNOWN rather than 'no session'",
            MostaqlK.Sources.Mostaql.MostaqlSessionSignal.Classify(PlainString.From(string.Empty)) == SessionProbeState.Unknown);

        // The threshold is the load-bearing number, so its position between the two measurements is
        // asserted rather than trusted: below both means every page reads expired, above both means
        // every shell reads alive.
        var ceiling = MostaqlK.Sources.Mostaql.MostaqlSessionSignal.ShellBytesCeiling.Value;
        Check("the size threshold sits strictly between the measured shell and the measured page",
            shellBytes < ceiling && ceiling < pageBytes, $"shell={shellBytes} ceiling={ceiling} page={pageBytes}");
    }

    /// <summary>
    /// G-fieldlabel (plan §6, v4 D57): every non-structural SchemaMap key must carry its own Arabic
    /// label AND its own value retrieval, because the shared renderer no longer holds either. This is
    /// the gate that makes the open/closed fix safe rather than hopeful — a source that adds a field
    /// and forgets one half now fails here instead of rendering a silently missing row.
    /// Floor: both registered sources are scanned.
    /// </summary>
    private static void TestV4SchemaFieldSelfDescription()
    {
        var structural = new HashSet<string>(StringComparer.Ordinal)
            { "title", "description", "skills", "attachments" };
        var descriptors = new ISourceDescriptor[] { MostaqlSource.Instance, NafezlySource.Instance };
        var scanned = 0;

        foreach (var descriptor in descriptors)
        {
            foreach (var spec in descriptor.SchemaMap)
            {
                if (structural.Contains(spec.Key.ToString()))
                {
                    continue;
                }

                scanned++;
                Check($"{descriptor.Id}.{spec.Key} carries its own label",
                    !string.IsNullOrWhiteSpace(spec.LabelAr?.Value), spec.LabelAr?.Value ?? "(null)");
                Check($"{descriptor.Id}.{spec.Key} carries its own retrieval",
                    spec.Resolve is not null);
            }

            Check($"{descriptor.Id} gates the executor row by capability, not by key name",
                descriptor.SchemaMap.Any(s => s.RequiresExecutorInfo.Value) == descriptor.Capabilities.HasExecutorInfo.Value
                || !descriptor.SchemaMap.Any(s => s.RequiresExecutorInfo.Value));
        }

        // 13 mostaql rows + 7 nafezly rows today. The floor is that count, so a source that loses a
        // field entirely cannot pass by scanning nothing.
        Check("every rendered field is self-describing", scanned >= 20, $"scanned={scanned}");

        // What this gate does NOT prove, stated rather than implied: the throw/report path itself is
        // never exercised here, because building a fake ISourceDescriptor means implementing ~30 members
        // for one assertion. The path is covered the first time a source adds a field — which is the
        // event the gate exists to make loud.
    }

    /// <summary>
    /// v4 D62: اكتمال is field data, not a branch. See <see cref="V4Completeness"/>.
    /// </summary>
    private static void TestV4ProfileCanonIsFieldData() => V4Completeness.VerifyCanonIsFieldData(Check);

    private static void TestV4CompletenessDenominatorsArePerSource() =>
        V4Completeness.VerifyDenominatorsArePerSource(Check, FindRepoRoot());

    private static void TestV4ScrapedFieldParsingIsStrict() =>
        V4Completeness.VerifyScrapedFieldParsingIsStrict(Check);

    private static void TestV4PortraitControlsApplyTheirDefaultState() =>
        V4Completeness.VerifyPortraitControlsApplyTheirDefaultState(Check, FindRepoRoot());

    private static void TestV4ShownFactsAreReadSlots() =>
        V4Completeness.VerifyShownFactsAreReadSlots(Check);

    private static void TestV4ProfileRenderDoesNotWaitOnNetwork() =>
        V4Completeness.VerifyProfileRenderDoesNotWaitOnNetwork(Check, FindRepoRoot());

    /// <summary>
    /// D10 per site: Mostaql fails a session as a 2,219-byte shell, Nafezly as a 95,061-byte login page.
    /// One shared threshold would be wrong for one of them, which is why the rule is module data.
    /// </summary>
    private static void TestSessionProbeContractPerSite() =>
        SessionProbeContract.Verify(Check, FindRepoRoot());

    /// <summary>
    /// The contract §10 "growth without branches" proof, in its descriptor form: the registry,
    /// built from DI-style collections, hands nafezly's settings contribution to nafezly and
    /// NOTHING to mostaql — no source-id if-branch anywhere.
    /// </summary>
    private static void TestNafezlyContributionRegistry()
    {
        var registry = new SourceContributionRegistry([], [new NafezlySettingsContribution()]);

        var nafezly = registry.SettingsContribsFor(SourceId.From(PlainString.From("nafezly")));
        var mostaql = registry.SettingsContribsFor(SourceId.Mostaql);

        Check("registry returns nafezly's settings contribution", nafezly.Count == 1, $"{nafezly.Count}");
        Check("registry returns nothing for mostaql", mostaql.Count == 0, $"{mostaql.Count}");
        Check("nafezly section has no page contribution yet (B2)", registry.PagesFor(SourceId.From(PlainString.From("nafezly"))).Count == 0);
        Check("contribution source is nafezly", nafezly[0].Source == SourceId.From(PlainString.From("nafezly")), nafezly[0].Source.ToString());
        Check("contribution adds four rows and overrides exactly one field",
            nafezly[0].Adds.Count == 4
            && nafezly[0].Overrides.Count == 1
            && nafezly[0].Overrides[0].SetFields().Select(f => f.Value).SequenceEqual([nameof(SettingsDescriptorPatch.LabelAr)]),
            $"{nafezly[0].Adds.Count}/{nafezly[0].Overrides.Count}");

        // The acceptance example end to end: nafezly's cookie row reads its own Arabic, mostaql's
        // keeps the shared text, and every OTHER field (shape, validation, ids) is identical.
        var nafezlyCookie = SettingsCatalog.Compose(NafezlySource.Instance, nafezly).Descriptors
            .First(d => d.Key.ToString() == "session-cookie");
        var mostaqlCookie = SettingsCatalog.Compose(MostaqlSource.Instance, [])
            .Descriptors.First(d => d.Key.ToString() == "session-cookie");

        Check("override: nafezly reads the platform-specific label",
            nafezlyCookie.LabelAr.Value == "ارفع ملف ال cookies الخاص بك لموقع نفذلي", nafezlyCookie.LabelAr.Value);
        Check("override: mostaql keeps the global label",
            mostaqlCookie.LabelAr.Value == "ارفع ملف ال cookies الخاص بك", mostaqlCookie.LabelAr.Value);
        Check("override: behavior fields stay global on both",
            nafezlyCookie.Shape == mostaqlCookie.Shape
            && nafezlyCookie.Validation == mostaqlCookie.Validation
            && nafezlyCookie.AutomationId == mostaqlCookie.AutomationId
            && nafezlyCookie.Scope == mostaqlCookie.Scope);
    }

    /// <summary>Minimal IServiceProvider so the contribution's CreateViewModel can be exercised offline.</summary>
    private sealed class EmptyServiceProvider : IServiceProvider
    {
        public object? GetService(Type serviceType) => null;
    }

    /// <summary>
    /// B4 executor end-to-end: the nafezly detail parser lifts منفذ المشروع from the anonymous HTML
    /// (name only), the schema renderer surfaces the executor row iff the capability holds AND a value
    /// is present, and mostaql (no executor capability, no scraped executor) stays null with no row.
    /// </summary>
    private static void TestB4ExecutorExtraction()
    {
        var nafezly = NafezlySource.Instance;

        // Awarded pages (in-progress / completed) carry the freelancer block; open does not.
        var open = NafezlyDetailParser.Parse(SiteProjectId.From(PlainLong.From(56540)), PlainString.From(LoadNafezlyFixture("detail-open.html")));
        Check("nafezly detail-open executor name scraped", open.ExecutorName?.Primitive.Value == "Abdelrahman Moneer", open.ExecutorName?.Primitive.Value);

        var done = NafezlyDetailParser.Parse(SiteProjectId.From(PlainLong.From(56515)), PlainString.From(LoadNafezlyFixture("detail-in-progress.html")));
        Check("nafezly detail-in-progress executor name scraped (Arabic)", done.ExecutorName?.Primitive.Value == "عبدالرحمن الزرقانى", done.ExecutorName?.Primitive.Value);

        var noExec = NafezlyDetailParser.Parse(SiteProjectId.From(PlainLong.From(56573)), PlainString.From(LoadNafezlyFixture("detail-extra.html")));
        Check("nafezly open project has NO executor block → null (not guessed)", noExec.ExecutorName is null, noExec.ExecutorName?.Primitive.Value);

        // Mostaql never carries an executor: its detail parser leaves the field null.
        var mostaql = MostaqlK.Sources.Mostaql.Parsing.DetailParser.Parse(SiteProjectId.From(PlainLong.From(1268113)), PlainString.From(LoadFixture("project_current_markup.html")));
        Check("mostaql executor stays null (behavior-identical)", mostaql.ExecutorName is null, mostaql.ExecutorName?.Primitive.Value);

        Check("nafezly capability HasExecutorInfo true", nafezly.Capabilities.HasExecutorInfo.Value);
        Check("mostaql capability HasExecutorInfo false", !MostaqlSource.Instance.Capabilities.HasExecutorInfo.Value);
        Check("mostaql RailIconImageName icon_mostaql", MostaqlSource.Instance.RailIconImageName.Value == "icon_mostaql",
            MostaqlSource.Instance.RailIconImageName.Value);
    }

    /// <summary>
    /// Nafezly attachments are public CDN links on the project card (thumbnail-nafezly anchors
    /// → /uploads/projects/ objects) — live-verified anonymous on project 60254. The module-local
    /// extractor must capture the file name, CDN URL, extension and size chip; pages without the
    /// widget yield an empty list.
    /// </summary>
    private static void TestNafezlyAttachments()
    {
        var d = NafezlyDetailParser.Parse(SiteProjectId.From(PlainLong.From(60254)), PlainString.From(LoadNafezlyFixture("detail-attachments.html")));
        Check("nafezly detail-attachments has 1 attachment", d.Attachments.Count == 1, $"{d.Attachments.Count}");
        var a = d.Attachments.FirstOrDefault();
        Check("nafezly attachment filename", a?.FileName.Value == "1797089438.jpg", a?.FileName.Value);
        Check("nafezly attachment url is public CDN", a?.Url?.Primitive.Value.Contains("cdn.digitaloceanspaces.com/uploads/projects/", StringComparison.Ordinal) == true,
            a?.Url?.Primitive.Value);
        Check("nafezly attachment not auth-gated", a is { RequiresAuth.Value: false }, $"{a?.RequiresAuth.Value}");
        Check("nafezly attachment extension jpg", a?.Extension?.Primitive.Value == "jpg", a?.Extension?.Primitive.Value);
        Check("nafezly attachment size chip", a?.SizeText?.Value == "0M", a?.SizeText?.Value);

        var none = NafezlyDetailParser.Parse(SiteProjectId.From(PlainLong.From(56540)), PlainString.From(LoadNafezlyFixture("detail-open.html")));
        Check("nafezly detail-open has no attachments", none.Attachments.Count == 0, $"{none.Attachments.Count}");
    }

    /// <summary>
    /// B4 schema-driven details composition: rows come from <c>descriptor.SchemaMap</c> in Section/Order,
    /// absent/null fields are omitted (never an empty label), the executor row is capability+data gated,
    /// and Latin-currency money is flagged for LTR isolation (§7) — which now covers both sources, since Mostaql’s budgets are USD (C9), not the fabricated riyal.
    /// </summary>
    private static void TestB4DetailSchemaRenderer()
    {
        var nafezly = NafezlySource.Instance;
        var mostaql = MostaqlSource.Instance;

        // Money direction is a pure function of the descriptor's currency suffix.
        Check("nafezly '$' money needs LTR isolation", DetailSchemaRenderer.MoneyNeedsLtr(nafezly.CurrencySuffix).Value);
        Check("mostaql '$' money needs LTR isolation (budgets are USD, C9)", DetailSchemaRenderer.MoneyNeedsLtr(mostaql.CurrencySuffix).Value);
        Check("empty suffix needs no isolation", !DetailSchemaRenderer.MoneyNeedsLtr(PlainString.Empty).Value);

        // nafezly awarded page → executor present → executor section row rendered, budget flagged money.
        var awarded = NafezlyDetailParser.Parse(SiteProjectId.From(PlainLong.From(56540)), PlainString.From(LoadNafezlyFixture("detail-open.html")));
        var rowsN = DetailSchemaRenderer.Render(nafezly, awarded);
        var execRow = rowsN.FirstOrDefault(r => r.Key.ToString() == "executor_name");
        Check("nafezly executor row emitted (capability + value)", execRow is not null && execRow.Value.Value == "Abdelrahman Moneer", execRow?.Value.Value);
        var budgetRowN = rowsN.FirstOrDefault(r => r.Key.ToString() == "budget");
        Check("nafezly budget row is money (LTR)", budgetRowN is not null && budgetRowN.IsMoney.Value, budgetRowN?.Value.Value);
        Check("rows ordered ascending by SchemaMap Order",
            rowsN.Select(r => r.Order.Value).SequenceEqual(rowsN.Select(r => r.Order.Value).OrderBy(o => o)),
            string.Join(",", rowsN.Select(r => r.Order.Value)));
        Check("structural keys excluded from meta rows",
            rowsN.All(r => r.Key.ToString() != "title" && r.Key.ToString() != "description" && r.Key.ToString() != "skills"),
            string.Join(",", rowsN.Select(r => r.Key)));

        // nafezly open page → no executor → executor row simply absent (not empty-rendered).
        var openN = NafezlyDetailParser.Parse(SiteProjectId.From(PlainLong.From(56573)), PlainString.From(LoadNafezlyFixture("detail-extra.html")));
        var rowsOpen = DetailSchemaRenderer.Render(nafezly, openN);
        Check("nafezly open project omits executor row entirely",
            rowsOpen.All(r => r.Key.ToString() != "executor_name"), string.Join(",", rowsOpen.Select(r => r.Key)));

        // A null-valued field is omitted: clear budget/duration/status and confirm their rows vanish.
        var bare = new ProjectDetails { Source = nafezly.Id, ProjectId = SiteProjectId.From(PlainLong.From(1)), Owner = new Owner { Name = PlainString.From("x") } };
        var rowsBare = DetailSchemaRenderer.Render(nafezly, bare);
        Check("null fields omitted (only owner row survives)",
            rowsBare.Count == 1 && rowsBare[0].Key.ToString() == "owner_name",
            string.Join(",", rowsBare.Select(r => r.Key)));

        // mostaql: no executor in schema AND no capability — a fabricated executor value still yields no row.
        bare.ExecutorName = PersonName.From(PlainString.From("should-not-appear"));
        bare.Budget = BudgetText.From(PlainString.From("$100.00 - $250.00"));  // USD, per C9; makes the money check non-vacuous
        var rowsM = DetailSchemaRenderer.Render(mostaql, bare);
        Check("mostaql never renders an executor row (no capability, not even present in schema)",
            rowsM.All(r => r.Key.ToString() != "executor_name"), string.Join(",", rowsM.Select(r => r.Key)));
        var budgetRowM = rowsM.FirstOrDefault(r => r.Key.ToString() == "budget");
        Check("mostaql budget row is money (LTR) — budgets are USD ($), corrected by C9", budgetRowM is not null && budgetRowM.IsMoney.Value, budgetRowM?.Value.Value);
    }



    // -----------------------------------------------------------------
    // Live mode - parse a real URL end-to-end (opt-in, needs network)
    // -----------------------------------------------------------------

    /// <summary>
    /// The harness's own cookie resolution: explicit path, then the legacy dev env vars, then a
    /// repo-root <c>cookies.txt</c> walk-up - the same sources the app's per-source
    /// <c>CookieJar</c> uses, but self-contained (no DI/descriptor) and always for mostaql. Parses
    /// through the shared <see cref="CookieParser"/> so both understand identical file formats.
    /// </summary>
    private static (string? Header, string? Source) ResolveHarnessCookie(string? explicitPath)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath) && File.Exists(explicitPath))
        {
            return (CookieParser.ParseFile(PlainString.From(File.ReadAllText(explicitPath)))?.Value, explicitPath);
        }

        var inline = Environment.GetEnvironmentVariable("MOSTAQL_COOKIE");
        if (!string.IsNullOrWhiteSpace(inline))
        {
            return (CookieParser.ParseFile(PlainString.From(inline))?.Value, "MOSTAQL_COOKIE (dev)");
        }

        var envPath = Environment.GetEnvironmentVariable("MOSTAQL_COOKIE_FILE");
        if (!string.IsNullOrWhiteSpace(envPath) && File.Exists(envPath))
        {
            return (CookieParser.ParseFile(PlainString.From(File.ReadAllText(envPath)))?.Value, envPath + " (dev)");
        }

        var discovered = CookieParser.FindUpwards(PlainString.From("cookies.txt"));
        if (discovered is not null)
        {
            var discoveredPath = discovered.Value.Primitive.Value;
            return (CookieParser.ParseFile(PlainString.From(File.ReadAllText(discoveredPath)))?.Value, discoveredPath + " (dev)");
        }

        return (null, null);
    }

    private static async Task<int> RunAuditLive(int limit, string? cookiePath)
    {
        Console.WriteLine($"Live Scrape & Audit starting (limit = {limit} projects)...\n");
        using var http = new HttpClient();
        http.DefaultRequestHeaders.Add("User-Agent", LiveUserAgent);

        var (cookieHeader, cookieSource) = ResolveHarnessCookie(cookiePath);
        if (cookieHeader is not null)
        {
            Console.WriteLine($"Cookie:       loaded ({cookieSource}, {cookieHeader.Split(';').Length} cookies)");
            http.DefaultRequestHeaders.TryAddWithoutValidation("Cookie", cookieHeader);
        }
        else
        {
            Console.WriteLine("Cookie:       none (anonymous fetch)");
        }

        Console.WriteLine("Fetching listing page: https://mostaql.com/projects ...");
        var listingHtml = await http.GetStringAsync("https://mostaql.com/projects");
        var summaries = ListingParser.Parse(PlainString.From(listingHtml));
        Console.WriteLine($"Discovered {summaries.Count} projects on listing page.\n");

        var audited = 0;
        var issues = new List<string>();

        foreach (var summary in summaries.Take(limit))
        {
            audited++;
            var url = summary.Url.Primitive.Value;
            if (string.IsNullOrEmpty(url))
            {
                url = $"https://mostaql.com/project/{summary.ProjectId.Primitive.Value}";
            }

            Console.WriteLine($"[{audited}/{Math.Min(limit, summaries.Count)}] Auditing project {summary.ProjectId}: {summary.Title}");
            try
            {
                var projectHtml = await http.GetStringAsync(url);
                var details = DetailParser.Parse(summary.ProjectId, PlainString.From(projectHtml));

                // Format values through domain formatters and presentation properties
                var budgetFormatted = BudgetFormatter.Format(details.Budget?.AsPlain(), PlainString.From("ر.س"));
                var durationFormatted = details.DeliveryDays is DurationDays days ? ArabicRelativeTime.Days(days).Value : "—";
                var publishFormatted = ArabicRelativeTime.Since(details.DiscoveredAt);
                var proposalFormatted = ArabicProposalParser.Format(details.ProposalCount);
                var hireRateFormatted = details.Owner.HiringRatePercent is PercentageDecimal rate
                    ? $"{rate.Value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}%"
                    : "لم يحسب بعد";

                Console.WriteLine($"  - Owner: '{details.Owner.Name}', Reg: '{details.Owner.RegisteredAt}', Hire: '{hireRateFormatted}', Open: {details.Owner.OpenProjectsCount}, InProg: {details.Owner.InProgressProjectsCount}, Comms: {details.Owner.OngoingCommunicationsCount}, Comp: {details.Owner.CompletedProjectsCount?.ToString() ?? "null"}");
                Console.WriteLine($"  - Budget: '{budgetFormatted}', Duration: '{durationFormatted}', Proposals: '{proposalFormatted}', Skills: {details.Skills.Count}");

                // Integrity Checks
                if (string.IsNullOrWhiteSpace(details.Title.Primitive.Value))
                {
                    issues.Add($"Project {summary.ProjectId}: Title is empty.");
                }
                if (hireRateFormatted == "%")
                {
                    issues.Add($"Project {summary.ProjectId}: Hire rate rendered as broken lone '%'.");
                }
                if (details.Owner.CompletedProjectsCount is NonNegativeInt comp && comp.Value > 1000)
                {
                    issues.Add($"Project {summary.ProjectId}: Owner CompletedProjectsCount appears hallucinated ({comp}).");
                }
            }
            catch (Exception ex)
            {
                issues.Add($"Project {summary.ProjectId} ({url}): Exception during scrape/parse: {ex.Message}");
                Console.WriteLine($"  ERROR: {ex.Message}");
            }
            Console.WriteLine();
        }

        Console.WriteLine(new string('=', 60));
        Console.WriteLine($"AUDIT COMPLETE: Audited {audited} projects. Issues found: {issues.Count}");
        foreach (var issue in issues)
        {
            Console.WriteLine($"  - [ISSUE] {issue}");
        }

        return issues.Count == 0 ? 0 : 1;
    }

    private static async Task<int> RunLive(string url, string? cookiePath)
    {
        Console.WriteLine($"Live parse: {url}\n");
        using var http = new HttpClient();
        http.DefaultRequestHeaders.Add("User-Agent", LiveUserAgent);

        var (cookieHeader, cookieSource) = ResolveHarnessCookie(cookiePath);
        if (cookieHeader is not null)
        {
            Console.WriteLine($"Cookie:       loaded ({cookieSource}, {cookieHeader.Split(';').Length} cookies)");
            http.DefaultRequestHeaders.TryAddWithoutValidation("Cookie", cookieHeader);
        }
        else
        {
            Console.WriteLine("Cookie:       none (anonymous fetch - attachment URLs will be /register stubs)");
        }

        var html = await http.GetStringAsync(url);

        var id = System.Text.RegularExpressions.Regex.Match(url, @"/project/(\d+)");
        var details = DetailParser.Parse(SiteProjectId.From(PlainLong.From(id.Success ? long.Parse(id.Groups[1].Value) : 1)), PlainString.From(html));

        Console.WriteLine($"Title:        {details.Title}");
        Console.WriteLine($"Budget:       {details.Budget}");
        Console.WriteLine($"DeliveryDays: {details.DeliveryDays}");
        Console.WriteLine($"Owner:        '{details.Owner.Name}' hire={details.Owner.HiringRatePercent}% open/inprogress={details.Owner.CompletedProjectsCount}");
        Console.WriteLine($"Skills:       {string.Join(", ", details.Skills.Select(s => s.Name))}");
        Console.WriteLine($"Attachments:  {details.Attachments.Count}");
        foreach (var a in details.Attachments)
        {
            Console.WriteLine($"  - '{a.FileName}' ext={a.Extension} size={a.SizeText} requiresAuth={a.RequiresAuth}");
            Console.WriteLine($"    url={a.RawUrl}");
        }

        if (details.Attachments.Count > 0)
        {
            await DownloadAttachmentsAsync(http, url, details, cookieHeader);
        }
        Console.WriteLine($"Description ({details.Description.Length} chars, {details.Description.Value.Split('\n').Length} lines):");
        Console.WriteLine(Preview(details.Description.Value, 400));
        Console.WriteLine("\n--- provenance ---");
        foreach (var (field, res) in details.FieldProvenance)
        {
            Console.WriteLine($"{field,-24} = '{res.Value}' (source={res.Source}, confidence={res.Confidence})");
        }
        if (details.Mismatches.Count > 0)
        {
            Console.WriteLine("\n--- structural/inference mismatches ---");
            foreach (var m in details.Mismatches)
            {
                Console.WriteLine($"{m.Field}: structural='{m.StructuralValue}' inference='{m.InferenceValue}'");
            }
        }
        return 0;
    }

    private const string LiveUserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0 Safari/537.36";

    /// <summary>
    /// Verifies the cookie-authenticated download path end-to-end (the C# counterpart of the
    /// Python prototype's <c>attachment_downloader.py</c> resolve step): saves each attachment
    /// under <c>scratch/attachments</c> and reports whether the bytes are a real file or an
    /// HTML login page (which is how an expired/invalid session manifests).
    /// </summary>
    private static async Task DownloadAttachmentsAsync(HttpClient http, string pageUrl, ProjectDetails details, string? cookieHeader)
    {
        var destDir = Path.Combine(AppContext.BaseDirectory, "attachments");
        Directory.CreateDirectory(destDir);
        Console.WriteLine($"\n--- attachment download ({destDir}) ---");

        foreach (var asset in details.Attachments)
        {
            if (string.IsNullOrWhiteSpace(asset.RawUrl?.Value))
            {
                Console.WriteLine($"  SKIP  '{asset.FileName}': no URL captured.");
                continue;
            }

            if (asset.RequiresAuth.Value && cookieHeader is null)
            {
                Console.WriteLine($"  MANUAL '{asset.FileName}': requires a logged-in session and no cookie file was supplied.");
                continue;
            }

            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, asset.RawUrl?.Value);
                request.Headers.Referrer = new Uri(pageUrl);
                using var response = await http.SendAsync(request);
                response.EnsureSuccessStatusCode();
                var data = await response.Content.ReadAsByteArrayAsync();

                if (LooksLikeHtml(data))
                {
                    Console.WriteLine($"  AUTHFAIL '{asset.FileName}': got an HTML page ({data.Length} bytes) instead of a file - session rejected.");
                    continue;
                }

                var path = Path.Combine(destDir, SafeFileName(asset.FileName.Value));
                await File.WriteAllBytesAsync(path, data);
                Console.WriteLine($"  OK    '{asset.FileName}' -> {data.Length:N0} bytes ({data.Length / 1024.0:F2} KB) saved to {path}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"  ERROR '{asset.FileName}': {ex.Message}");
            }
        }
    }

    private static bool LooksLikeHtml(byte[] data)
    {
        var head = Encoding.UTF8.GetString(data, 0, Math.Min(512, data.Length));
        return head.Contains("<!DOCTYPE html", StringComparison.OrdinalIgnoreCase)
               || head.Contains("<html", StringComparison.OrdinalIgnoreCase);
    }

    private static string SafeFileName(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars())
        {
            name = name.Replace(c, '_');
        }
        return name;
    }

    // -----------------------------------------------------------------
    // B3 — typed facet vocabulary (contract §8): nafezly's descriptor-driven facets, both-sided
    // Build/Parse round-trips, and mostaql's byte-identical legacy-suffix passthrough.
    // -----------------------------------------------------------------

    private static void TestB3NafezlyFacetVocabulary()
    {
        var nafezly = NafezlySource.Instance;
        var facets = nafezly.FilterFacets;

        Check("nafezly exposes exactly specialize/skills/pricing facets", facets.Count == 3,
            string.Join("/", facets.Select(f => f.Key)));
        Check("facet keys are the vocabulary's own param names (no duplicated literals)",
            facets[0].Key == NafezlyQueryVocabulary.SpecializeParam
            && facets[1].Key == NafezlyQueryVocabulary.SkillsParam
            && facets[2].Key == NafezlyQueryVocabulary.PricingParam,
            string.Join("/", facets.Select(f => f.Key)));
        Check("specialize is MultiChoice, skills is MultiChoice, pricing is Range",
            facets[0].Kind == FilterFacetKind.MultiChoice
            && facets[1].Kind == FilterFacetKind.MultiChoice
            && facets[2].Kind == FilterFacetKind.Range,
            $"{facets[0].Kind}/{facets[1].Kind}/{facets[2].Kind}");

        // Captions are the SITE's own sidebar group headings, verbatim from the fixtures/manifest §3.
        Check("facet captions match the site headings",
            facets[0].LabelAr.Value == "التصنيفات" && facets[1].LabelAr.Value == "المهارات" && facets[2].LabelAr.Value == "الميزانية",
            $"{facets[0].LabelAr}|{facets[1].LabelAr}|{facets[2].LabelAr}");

        var specialize = facets[0].Options;
        Check("specialize carries the seven confirmed category slugs (§3)", specialize.Count == 7,
            $"{specialize.Count}");
        Check("specialize slugs+labels are the SAME data as NafezlyQueryVocabulary.SpecializeFacets (no duplication)",
            specialize.SequenceEqual(NafezlyQueryVocabulary.SpecializeFacets.Select(f => new FilterFacetOption(f.Slug, f.LabelAr, f.LabelEn))),
            string.Join(",", specialize.Select(o => o.Value)));
        Check("specialize slugs match the manifest set",
            string.Join(",", specialize.Select(o => o.Value))
            == "business,development,design,marketing,writing-translation,training,other",
            string.Join(",", specialize.Select(o => o.Value)));

        // skills has no anonymous option vocabulary (capture-manifest §3) — the spec honestly says so.
        Check("skills facet seeds empty options (session/search-driven vocabulary)",
            facets[1].Options.Count == 0, $"{facets[1].Options.Count}");
        Check("pricing range seeds no invented defaults (null = unset)",
            facets[2].MinDefault is null && facets[2].MaxDefault is null,
            $"{facets[2].MinDefault},{facets[2].MaxDefault}");

        // Mostaql now seeds its typed category vocabulary (dev69 onboarding); the legacy preset-suffix
        // flow survives underneath as the byte-identical echo for anything non-canonical (§8).
        var mostaqlFacets = MostaqlK.Sources.Mostaql.MostaqlSource.Instance.FilterFacets;
        Check("mostaql seeds one category facet with the nine site slugs",
            mostaqlFacets.Count == 1 && mostaqlFacets[0].Kind == FilterFacetKind.MultiChoice
            && mostaqlFacets[0].Options.Count == 9,
            $"{mostaqlFacets.Count} facets");
    }

    private static void TestB3NafezlyQueryRoundTrip()
    {
        var nafezly = NafezlySource.Instance;

        // The site's echoed form (capture-manifest §2: commas %2C-encoded, order specialize→skills→pricing→page).
        var echoed = "?specialize=business%2Cdevelopment%2Cdesign%2Cmarketing%2Cwriting-translation%2Ctraining%2Cother"
                   + "&skills=photoshop%2Cillustrator&pricing=100%2C10000&page=1";
        var selection = nafezly.ParseFacetSelection(QueryString.From(PlainString.From(echoed)));
        var specializeKey = FilterFacetKey.From(PlainString.From("specialize"));
        var skillsKey = FilterFacetKey.From(PlainString.From("skills"));
        var pricingKey = FilterFacetKey.From(PlainString.From("pricing"));
        var pageKey = FilterFacetKey.From(PlainString.From("page"));

        Check("parse: specialize splits the %2C-encoded band into 7 slugs",
            selection[specializeKey].Count == 7 && selection[specializeKey][0].Primitive.Value == "business"
            && selection[specializeKey][6].Primitive.Value == "other", string.Join(",", selection[specializeKey]));
        Check("parse: skills yields the two slugs",
            selection[skillsKey].Select(v => v.Primitive.Value).SequenceEqual(["photoshop", "illustrator"]), string.Join(",", selection[skillsKey]));
        Check("parse: pricing yields positional min/max",
            selection[pricingKey].Select(v => v.Primitive.Value).SequenceEqual(["100", "10000"]), string.Join(",", selection[pricingKey]));
        Check("parse: page is preserved (pagination passthrough, never a rendered facet)",
            selection[pageKey].Select(v => v.Primitive.Value).SequenceEqual(["1"]), string.Join(",", selection[pageKey]));

        // %2C-safe: the decoded-comma form parses to exactly the same selection.
        var plain = "?specialize=business,development,design,marketing,writing-translation,training,other"
                  + "&skills=photoshop,illustrator&pricing=100,10000&page=1";
        var plainSelection = nafezly.ParseFacetSelection(QueryString.From(PlainString.From(plain)));
        Check("parse: ','-form and '%2C'-form yield identical selections",
            plainSelection.Count == selection.Count
            && plainSelection.All(kv => selection[kv.Key].SequenceEqual(kv.Value)));

        // Build emits the module's canonical grammar (BuildQuery: raw commas, canonical order) byte-for-byte.
        var built = nafezly.BuildQueryFromFacets(plainSelection).Primitive.Value;
        Check("build: canonical string round-trips byte-identically", built == plain, Preview(built));
        Check("build: echo of BuildQuery output re-parses to the same selection",
            nafezly.ParseFacetSelection(QueryString.From(PlainString.From(built))).All(kv => kv.Value.SequenceEqual(plainSelection[kv.Key]))
            && nafezly.BuildQueryFromFacets(nafezly.ParseFacetSelection(QueryString.From(PlainString.From(built)))).Primitive.Value == built);

        // Editing one facet through the selection keeps the rest of the stored query alive.
        var edited = new Dictionary<FilterFacetKey, IReadOnlyList<FilterFacetValue>>(plainSelection);
        edited[specializeKey] = [FilterFacetValue.From(PlainString.From("design"))];
        var rebuilt = nafezly.BuildQueryFromFacets(edited).Primitive.Value;
        Check("apply: edited specialize replaces only that facet, skills/pricing/page survive",
            rebuilt == "?specialize=design&skills=photoshop,illustrator&pricing=100,10000&page=1",
            Preview(rebuilt));

        edited.Remove(specializeKey);
        edited.Remove(skillsKey);
        edited.Remove(pricingKey);
        var cleared = nafezly.BuildQueryFromFacets(edited).Primitive.Value;
        Check("clear: removing the rendered facets leaves only the untouched passthrough params",
            cleared == "?page=1", Preview(cleared));

        edited.Remove(pageKey);
        Check("empty selection builds the empty query (= all projects)",
            nafezly.BuildQueryFromFacets(edited).Primitive.Value == string.Empty);
        Check("parse of null/blank is an empty selection",
            nafezly.ParseFacetSelection(null).Count == 0 && nafezly.ParseFacetSelection(QueryString.From(PlainString.From("  "))).Count == 0);

        // Unknown params are echoed (never dropped by Apply).
        var unknown = nafezly.ParseFacetSelection(QueryString.From(PlainString.From("?key=%D9%85%D9%88%D9%82%D8%B9&specialize=design")));
        var unknownBuilt = nafezly.BuildQueryFromFacets(unknown).Primitive.Value;
        Check("unknown params survive Apply after the canonical facets",
            unknownBuilt == "?specialize=design&key=موقع", Preview(unknownBuilt));
    }

    private static void TestB3MostaqlLegacyPassthrough()
    {
        var mostaql = MostaqlK.Sources.Mostaql.MostaqlSource.Instance;

        // The legacy suffix forms the app actually stores today (onboarding presets + Settings
        // free text) must byte-survive Parse → Build — mostaql's today behavior IS the spec.
        var legacyCases = new[]
        {
            "category=development&sort=latest",
            "category=ai-machine-learning&sort=latest",
            "?category=development&sort=latest",
            "?category=software-dev",
            "category=design&sub_category=logo&sort=latest",
            "category=design",
            "sort=latest",
            "",
            "?",
            "a=1&&b=2",
            "a=1&",
            "=weird",
            "no-equals-segment",
            "category=development&category=design",
        };
        foreach (var raw in legacyCases)
        {
            var roundTripped = mostaql.BuildQueryFromFacets(mostaql.ParseFacetSelection(QueryString.From(PlainString.From(raw)))).Primitive.Value;
            Check($"mostaql legacy passthrough byte-identical: \"{raw}\"", roundTripped == raw, Preview(roundTripped));
        }

        // And the polled URL is provably unchanged whatever the modal wrote back.
        foreach (var raw in legacyCases)
        {
            var roundTripped = mostaql.BuildQueryFromFacets(mostaql.ParseFacetSelection(QueryString.From(PlainString.From(raw))));
            Check($"mostaql listing URL unchanged through the facet round-trip: \"{raw}\"",
                mostaql.BuildListingUrl(roundTripped) == mostaql.BuildListingUrl(QueryString.From(PlainString.From(raw))),
                mostaql.BuildListingUrl(roundTripped).Primitive.Value);
        }

        var parsed = mostaql.ParseFacetSelection(null);
        Check("mostaql parse of null is an empty selection that builds empty",
            parsed.Count == 0 && mostaql.BuildQueryFromFacets(parsed).Primitive.Value == string.Empty);

        Check("mostaql same-site accepts only the exact HTTP host",
            mostaql.IsSameSiteUrl(HttpUrl.From(PlainString.From("https://mostaql.com/project/1"))).Value
            && mostaql.IsSameSiteUrl(HttpUrl.From(PlainString.From("http://mostaql.com/project/1"))).Value);
        Check("mostaql same-site rejects deceptive hosts and user info",
            !mostaql.IsSameSiteUrl(HttpUrl.From(PlainString.From("https://mostaql.com.attacker.example/project/1"))).Value
            && !mostaql.IsSameSiteUrl(HttpUrl.From(PlainString.From("https://mostaql.com@attacker.example/project/1"))).Value);
        Check("mostaql same-site rejects non-HTTP schemes", !HttpUrl.TryFrom(PlainString.From("file:///mostaql.com/project/1"), out _));
    }

    private static void TestB3MostaqlTypedCategoryRoundTrip()
    {
        var mostaql = MostaqlK.Sources.Mostaql.MostaqlSource.Instance;

        // The canonical typed shape parses to facet keys and rebuilds byte-identically.
        var typed = mostaql.ParseFacetSelection(QueryString.From(PlainString.From("category=development&sort=latest")));
        var categoryKey = FilterFacetKey.From(PlainString.From("category"));
        var sortKey = FilterFacetKey.From(PlainString.From("sort"));
        Check("typed parse: category/sort become real facet keys",
            typed.TryGetValue(categoryKey, out var cats) && cats.Select(v => v.Primitive.Value).SequenceEqual(["development"])
            && typed.TryGetValue(sortKey, out var sort) && sort.Select(v => v.Primitive.Value).SequenceEqual(["latest"]),
            string.Join(",", typed.Keys));
        Check("typed build: round-trips byte-identically",
            mostaql.BuildQueryFromFacets(typed).Primitive.Value == "category=development&sort=latest");

        // What onboarding writes: the common six slugs, no sort segment at all.
        var onboarding = new Dictionary<FilterFacetKey, IReadOnlyList<FilterFacetValue>>
        {
            [categoryKey] =
            [
                FilterFacetValue.From(PlainString.From("business")),
                FilterFacetValue.From(PlainString.From("development")),
                FilterFacetValue.From(PlainString.From("design")),
                FilterFacetValue.From(PlainString.From("marketing")),
                FilterFacetValue.From(PlainString.From("writing-translation")),
                FilterFacetValue.From(PlainString.From("training")),
            ],
        };
        var built = mostaql.BuildQueryFromFacets(onboarding).Primitive.Value;
        Check("onboarding shape: comma-joined category with no invented sort",
            built == "category=business,development,design,marketing,writing-translation,training", Preview(built));
        Check("onboarding shape re-parses to the same selection",
            mostaql.ParseFacetSelection(QueryString.From(PlainString.From(built))).All(kv => kv.Value.SequenceEqual(onboarding[kv.Key])));

        // Empty category selection = all projects = empty query.
        Check("empty category selection builds the empty query",
            mostaql.BuildQueryFromFacets(new Dictionary<FilterFacetKey, IReadOnlyList<FilterFacetValue>> { [categoryKey] = [] }).Primitive.Value == string.Empty);

        // Anything that is NOT the canonical shape stays on the legacy echo (byte-identical),
        // including known slugs in hand-typed dress: a leading '?', duplicates, unknown siblings.
        foreach (var legacy in new[] { "?category=development&sort=latest", "category=development&category=design", "category=software-dev", "category=design&sub_category=logo&sort=latest" })
        {
            var legacyQuery = QueryString.From(PlainString.From(legacy));
            Check($"non-canonical stays echo: \"{legacy}\"",
                mostaql.BuildQueryFromFacets(mostaql.ParseFacetSelection(legacyQuery)).Primitive.Value == legacy,
                Preview(mostaql.BuildQueryFromFacets(mostaql.ParseFacetSelection(legacyQuery)).Primitive.Value));
        }

        Check("mostaql now publishes exactly one option-bearing MultiChoice facet",
            mostaql.FilterFacets.Count == 1
            && mostaql.FilterFacets[0].Kind == MostaqlK.Core.Sources.FilterFacetKind.MultiChoice
            && mostaql.FilterFacets[0].Options.Count == 9);
    }

    private static void TestMostaqlCategoryVocabularyMatchesSite()
    {
        // Golden slug lists — the exact values from each site's own category-filter URLs
        // (mostaql.com/projects?category=... and nafezly.com/projects?specialize=...).
        var expectedMostaql = new[]
        {
            "business", "development", "ai-machine-learning", "engineering-architecture",
            "design", "marketing", "writing-translation", "support", "training",
        };
        var actualMostaql = MostaqlK.Sources.Mostaql.MostaqlQueryVocabulary.CategoryFacets.Select(f => f.Slug.Primitive.Value).ToArray();
        Check("mostaql vocabulary: nine site slugs, site order",
            actualMostaql.SequenceEqual(expectedMostaql), string.Join(",", actualMostaql));
        Check("mostaql vocabulary: every slug carries a non-empty Arabic label",
            MostaqlK.Sources.Mostaql.MostaqlQueryVocabulary.CategoryFacets
                .All(f => f.LabelAr.Value.Any(char.IsLetter) && !f.LabelAr.Value.All(c => c < 128)));

        var expectedNafezly = new[]
        {
            "business", "development", "design", "marketing", "writing-translation", "training", "other",
        };
        var actualNafezly = MostaqlK.Sources.Nafezly.NafezlyQueryVocabulary.SpecializeFacets.Select(f => f.Slug.Primitive.Value).ToArray();
        Check("nafezly vocabulary: seven site slugs, site order",
            actualNafezly.SequenceEqual(expectedNafezly), string.Join(",", actualNafezly));
    }

    private static void TestSharedCategoryIntersection()
    {
        var both = new MostaqlK.Core.Sources.SourceRegistry(
        [
            MostaqlK.Sources.Mostaql.MostaqlSource.Instance,
            MostaqlK.Sources.Nafezly.NafezlySource.Instance,
        ]);

        var common = MostaqlK.Core.Sources.SharedFilterVocabulary.CommonCategoryOptions(both);
        var expected = new[] { "business", "development", "design", "marketing", "writing-translation", "training" };
        Check("shared vocabulary: the six slugs both sites carry, in first-source order",
            common.Select(o => o.Value.Primitive.Value).SequenceEqual(expected), string.Join(",", common.Select(o => o.Value)));
        Check("shared vocabulary: labels come from the first source",
            common.All(o => o.LabelAr.Value.Length > 0));

        // One source alone has nothing "common" — the picker stays empty until the app is multi-source.
        var solo = new MostaqlK.Core.Sources.SourceRegistry([MostaqlK.Sources.Mostaql.MostaqlSource.Instance]);
        Check("shared vocabulary: a single source yields no common options",
            MostaqlK.Core.Sources.SharedFilterVocabulary.CommonCategoryOptions(solo).Count == 0);
    }

    private static void TestOnboardingQueryComposition()
    {
        var mostaql = MostaqlK.Sources.Mostaql.MostaqlSource.Instance;
        var nafezly = MostaqlK.Sources.Nafezly.NafezlySource.Instance;

        // Zero interests (the wizard's "الكل") = the unfiltered default listing for BOTH platforms.
        Check("composer: empty selection yields empty query for mostaql",
            MostaqlK.Core.Sources.OnboardingQueryComposer.BuildQueryFor(mostaql, []).Primitive.Value == string.Empty);
        Check("composer: empty selection yields empty query for nafezly",
            MostaqlK.Core.Sources.OnboardingQueryComposer.BuildQueryFor(nafezly, []).Primitive.Value == string.Empty);

        // A real selection serializes through each module's OWN grammar.
        var picked = new[] { FilterFacetValue.From(PlainString.From("development")), FilterFacetValue.From(PlainString.From("design")) };
        var mq = MostaqlK.Core.Sources.OnboardingQueryComposer.BuildQueryFor(mostaql, picked).Primitive.Value;
        var nf = MostaqlK.Core.Sources.OnboardingQueryComposer.BuildQueryFor(nafezly, picked).Primitive.Value;
        Check("composer: mostaql gets its category= shape",
            mq == "category=development,design", Preview(mq));
        Check("composer: nafezly gets its ?specialize= shape",
            nf == "?specialize=development,design", Preview(nf));

        // Values outside a platform's own vocabulary are dropped, never smuggled into its URL.
        var mixed = new[] { FilterFacetValue.From(PlainString.From("development")), FilterFacetValue.From(PlainString.From("ai-machine-learning")) };
        var nfMixed = MostaqlK.Core.Sources.OnboardingQueryComposer.BuildQueryFor(nafezly, mixed).Primitive.Value;
        Check("composer: a mostaql-only slug never leaks into nafezly's query",
            nfMixed == "?specialize=development", Preview(nfMixed));
        var mqMixed = MostaqlK.Core.Sources.OnboardingQueryComposer.BuildQueryFor(mostaql, mixed).Primitive.Value;
        Check("composer: mostaql keeps its own extra slug",
            mqMixed == "category=development,ai-machine-learning", Preview(mqMixed));
    }

    // -----------------------------------------------------------------
    // v3 Step 1 — SourceFeedStore read-model checks (headless, fake provider)
    // -----------------------------------------------------------------

    /// <summary>Deterministic fake behind <see cref="ISourceFeedDataProvider"/> with per-source lists, per-source gates (to stall a pass) and call counters.</summary>
    private sealed class FakeFeedData : MostaqlK.Services.ISourceFeedDataProvider
    {
        private readonly Dictionary<SourceId, List<MostaqlK.Models.ProjectSummary>> _recent = [];
        private readonly Dictionary<SourceId, TaskCompletionSource<bool>> _gates = [];
        private readonly Dictionary<string, int> _calls = [];
        private readonly HashSet<SourceId> _failing = [];

        public void SetRecent(SourceId source, params MostaqlK.Models.ProjectSummary[] items) => _recent[source] = items.ToList();

        public void Gate(SourceId source, TaskCompletionSource<bool> tcs) => _gates[source] = tcs;

        public void ClearGate(SourceId source) => _gates.Remove(source);

        public void Fail(SourceId source, bool value = true)
        {
            if (value)
            {
                _failing.Add(source);
            }
            else
            {
                _failing.Remove(source);
            }
        }

        public int Calls(string bucket) => _calls.GetValueOrDefault(bucket); // boundary: test-fake call-counter key

        public async Task<Result<IReadOnlyList<MostaqlK.Models.ProjectSummary>>> GetRecentAsync(
            SourceId source, PositiveInt limit, CancellationToken cancellationToken)
        {
            _calls["recent:" + source.ToString()] = Calls("recent:" + source.ToString()) + 1;
            _calls["limit:recent:" + source.ToString()] = limit.Value;
            if (_gates.TryGetValue(source, out var gate))
            {
                await gate.Task.WaitAsync(cancellationToken);
            }

            if (_failing.Contains(source))
            {
                return Result<IReadOnlyList<MostaqlK.Models.ProjectSummary>>.Err(
                    new DomainError(
                        NonEmptyString.From(PlainString.From("TEST_FAIL")),
                        NonEmptyString.From(PlainString.From("injected failure")),
                        NonEmptyString.From(PlainString.From("لم يجدّ الطلب التجريبي"))));
            }

            return Result<IReadOnlyList<MostaqlK.Models.ProjectSummary>>.Ok(
                (IReadOnlyList<MostaqlK.Models.ProjectSummary>)(_recent.TryGetValue(source, out var list) ? list : []));
        }

        public Task<Result<IReadOnlyList<MostaqlK.Models.ProjectSummary>>> SearchAsync(
            SourceId source, QueryString query, PositiveInt limit, CancellationToken cancellationToken)
        {
            _calls["search:" + source.ToString()] = Calls("search:" + source.ToString()) + 1;
            _calls["limit:search:" + source.ToString()] = limit.Value;
            return Task.FromResult(Result<IReadOnlyList<MostaqlK.Models.ProjectSummary>>.Ok(
                (IReadOnlyList<MostaqlK.Models.ProjectSummary>)(_recent.TryGetValue(source, out var list) ? list : [])));
        }

        public Task<Result<(NonNegativeInt Tracked, NonNegativeInt Unread)>> CountTrackedAsync(
            SourceId source, CancellationToken cancellationToken)
        {
            _calls["tracked:" + source.ToString()] = Calls("tracked:" + source.ToString()) + 1;
            return Task.FromResult(Result<(NonNegativeInt, NonNegativeInt)>.Ok(
                (NonNegativeInt.From(PlainInt.From(7)), NonNegativeInt.From(PlainInt.From(3)))));
        }

        public Task<Result<NonNegativeInt>> CountAddedTodayAsync(
            SourceId source, CancellationToken cancellationToken)
        {
            _calls["today:" + source.ToString()] = Calls("today:" + source.ToString()) + 1;
            return Task.FromResult(Result<NonNegativeInt>.Ok(NonNegativeInt.From(PlainInt.From(1))));
        }

        public Task<Result<NonNegativeInt>> CountDiscoveredSinceAsync(
            SourceId source, UtcTimestamp sinceUtc, CancellationToken cancellationToken)
        {
            _calls["discovered24h:" + source.ToString()] = Calls("discovered24h:" + source.ToString()) + 1;
            return Task.FromResult(Result<NonNegativeInt>.Ok(NonNegativeInt.From(PlainInt.From(4))));
        }
    }

    private static MostaqlK.Models.ProjectSummary StoreSummary(SourceId source, long id, bool unread = true) =>
        new() { Source = source, ProjectId = SiteProjectId.From(PlainLong.From(id)), Title = ProjectTitle.From(PlainString.From($"store-{id}")), IsUnread = PlainBool.From(unread) };

    private static void WaitUntilStore(Func<bool> condition, string because)
    {
        var deadline = Environment.TickCount64 + 5000;
        while (!condition() && Environment.TickCount64 < deadline)
        {
            Thread.Sleep(10);
        }

        Check(because, condition());
    }

    /// <summary>Burst of refreshes over the coalescing window = ONE query pass; cold paint precedes it as a Provisional shell.</summary>
    private static void TestStoreCoalescingWindow()
    {
        var nafezly = MostaqlK.Types.Brands.SourceId.From(PlainString.From("nafezly"));
        var mostaql = MostaqlK.Types.Brands.SourceId.LegacyDefaultSource;
        var fake = new FakeFeedData();
        fake.SetRecent(mostaql, StoreSummary(mostaql, 10), StoreSummary(mostaql, 11));
        fake.SetRecent(nafezly, StoreSummary(nafezly, 90));

        var published = new System.Collections.Concurrent.ConcurrentQueue<MostaqlK.Services.FeedSnapshot>();
        var store = new MostaqlK.Services.SourceFeedStore(fake, [mostaql, nafezly]);
        store.SnapshotUpdated += published.Enqueue;

        var t1 = store.RefreshAsync(mostaql);
        var t2 = store.RefreshAsync(mostaql);
        var t3 = store.RefreshAsync(mostaql);
        Check("coalesced burst: all three callers share one batch task", ReferenceEquals(t1, t2) && ReferenceEquals(t2, t3));
        t1.Wait(5000);

        var batches = published.ToArray();
        Check("coalescing window: 3 burst refreshes → exactly 1 recent query", fake.Calls("recent:mostaql") == 1, $"calls={fake.Calls("recent:mostaql")}");
        Check("counts queried once per batch", fake.Calls("tracked:mostaql") == 1 && fake.Calls("today:mostaql") == 1);
        Check("recent page carries the hard LIMIT (100)", fake.Calls("limit:recent:mostaql") == MostaqlK.Services.SourceFeedStore.RecentPageLimit.Value);
        Check("cold paint: first published batch is the Provisional shell (gen 0, Cold)",
            batches.Length > 0 && batches[0].Generation.Value == 0 && batches[0].IsProvisional.Value
            && batches[0].Freshness == MostaqlK.Services.SnapshotFreshness.Cold
            && batches[0].Items.All(i => i.State == MostaqlK.Services.FeedRowState.Provisional)
            && batches[0].Items.Count == MostaqlK.Services.SourceFeedStore.ProvisionalSkeletonRows.Value,
            $"batches={batches.Length}");
        var latest = store.Peek(mostaql);
        Check("refined batch: gen 1, all Confirmed, counts from the batch",
            latest is { Generation: { Value: 1 }, Freshness: MostaqlK.Services.SnapshotFreshness.Fresh }
            && latest.Items.Count == 2 && latest.Items.All(i => i.State == MostaqlK.Services.FeedRowState.Confirmed)
            && latest.Counts.Tracked.Value == 7 && latest.Counts.Unread.Value == 3 && latest.Counts.Today.Value == 1
            && latest.Counts.DiscoveredLast24h.Value == 4);
        Check("Peek is a pure memory read: still 1 query after peeking", fake.Calls("recent:mostaql") == 1);

        // Search path routes through the provider's bounded FTS seam, not the recent list.
        // The search slot is SPLIT from the recent slot (reactive-UI plan R0.2): Peek() keeps
        // answering the recent list while PeekSearch() exposes the FTS page.
        var searchTask = store.RefreshAsync(mostaql, QueryString.From(PlainString.From("css")));
        searchTask.Wait(5000);
        Check("search refresh uses the bounded search seam with the hard LIMIT (50)",
            fake.Calls("search:mostaql") == 1 && fake.Calls("limit:search:mostaql") == MostaqlK.Services.SourceFeedStore.SearchPageLimit.Value
            && store.PeekSearch(mostaql)?.Query?.Primitive.Value == "css");
        Check("search slot split: Peek() still answers the RECENT list (Query == null)",
            store.Peek(mostaql)?.Query is null);
        Check("search page skips the whole-store counts", fake.Calls("tracked:mostaql") == 1
            && fake.Calls("discovered24h:mostaql") == 1);
    }

    /// <summary>A superseded pass is CANCELLED and its results are DROPPED — only the newest generation ever paints.</summary>
    private static void TestStoreGenerationCancelDrop()
    {
        var mostaql = MostaqlK.Types.Brands.SourceId.LegacyDefaultSource;
        var nafezly = MostaqlK.Types.Brands.SourceId.From(PlainString.From("nafezly"));
        var fake = new FakeFeedData();
        fake.SetRecent(mostaql, StoreSummary(mostaql, 10), StoreSummary(mostaql, 11));

        var published = new System.Collections.Concurrent.ConcurrentQueue<MostaqlK.Services.FeedSnapshot>();
        var store = new MostaqlK.Services.SourceFeedStore(fake, [mostaql, nafezly]);
        store.SnapshotUpdated += published.Enqueue;

        var slowGate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        fake.Gate(mostaql, slowGate);
        _ = store.RefreshAsync(mostaql); // pass 1: stalls inside the (tail-latency) query
        WaitUntilStore(() => fake.Calls("recent:mostaql") == 1, "pass 1 reached the query");

        // The user pans on: a NEW intent supersedes pass 1 while its round-trip is still running.
        fake.SetRecent(mostaql, StoreSummary(mostaql, 20));
        fake.ClearGate(mostaql);
        _ = store.RefreshAsync(mostaql);

        slowGate.TrySetResult(true); // pass 1's query finally completes — late but must be dropped
        WaitUntilStore(() => published.Any(p => p.Generation.Value >= 2), "pass 2 applied");

        var id10 = SiteProjectId.From(PlainLong.From(10));
        var id11 = SiteProjectId.From(PlainLong.From(11));
        var id20 = SiteProjectId.From(PlainLong.From(20));
        Check("stale-generation pass never applied (no gen-1 confirmed batch published)",
            !published.Any(p => p.Generation.Value == 1 && p.Items.Any(i => i.ProjectId == id10 || i.ProjectId == id11)));
        var latest = store.Peek(mostaql);
        Check("newest generation wins: gen 2 with the post-supersession list",
            latest is { Generation: { Value: 2 } } && latest.Items.Count == 1 && latest.Items[0].ProjectId == id20);
        Check("superseded pass cancelled: exactly 2 recent queries total", fake.Calls("recent:mostaql") == 2, $"calls={fake.Calls("recent:mostaql")}");
    }

    /// <summary>Provisional → Confirmed → (Stale dim) → Broken-with-retry → Confirmed again. Items always exist.</summary>
    private static void TestStoreRowStateMachine()
    {
        var mostaql = MostaqlK.Types.Brands.SourceId.LegacyDefaultSource;
        var nafezly = MostaqlK.Types.Brands.SourceId.From(PlainString.From("nafezly"));
        var fake = new FakeFeedData();
        fake.SetRecent(mostaql, StoreSummary(mostaql, 10));
        fake.Fail(mostaql);

        var published = new System.Collections.Concurrent.ConcurrentQueue<MostaqlK.Services.FeedSnapshot>();
        var clock = new DateTimeOffset(2026, 10, 22, 12, 0, 0, TimeSpan.Zero);
        var store = new MostaqlK.Services.SourceFeedStore(fake, [mostaql, nafezly], clock: () => UtcTimestamp.From(UtcInstant.From(clock)));
        store.SnapshotUpdated += published.Enqueue;

        // Cold + failing: the shell exists first, then a Broken batch with honest copy — never blank.
        _ = store.RefreshAsync(mostaql);

        WaitUntilStore(() => published.Any(p => p.Generation.Value >= 1 && p.Error is not null), "broken batch applied");
        var broken = published.First(p => p.Generation.Value >= 1 && p.Error is not null);
        Check("failure → Broken placeholder (item exists with honest message + retry semantics)",
            broken.Error is not null && broken.Items.Count == 1 && broken.Items[0].State == MostaqlK.Services.FeedRowState.Broken
            && broken.Items[0].ErrorMessage?.Primitive.Value == "لم يجدّ الطلب التجريبي");

        // Recover: Broken → Confirmed.
        fake.Fail(mostaql, false);
        _ = store.RefreshAsync(mostaql);
        WaitUntilStore(() => store.Peek(mostaql) is { Generation: { Value: >= 2 } } gen2 && gen2.Items.All(i => i.State == MostaqlK.Services.FeedRowState.Confirmed), "recovered to Confirmed");
        Check("recovered batch is Confirmed under a newer generation",
            store.Peek(mostaql) is { Generation: { Value: >= 2 } } g && g.Items.All(i => i.State == MostaqlK.Services.FeedRowState.Confirmed));

        // Stale-while-revalidate: a refine in flight dims the confirmed rows BEFORE the new batch.
        var dimGate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        fake.Gate(mostaql, dimGate);
        _ = store.RefreshAsync(mostaql);
        WaitUntilStore(() => published.Any(p => p.Generation.Value == 2 && p.Freshness == MostaqlK.Services.SnapshotFreshness.Stale), "dim-to-stale published before refine");
        var dimmed = published.First(p => p.Generation.Value == 2 && p.Freshness == MostaqlK.Services.SnapshotFreshness.Stale);
        Check("stale batch keeps every item (dimmed, awaiting refine), never removes one",
            dimmed.Items.Count == 1 && dimmed.Items[0].State == MostaqlK.Services.FeedRowState.Stale && dimmed.Items[0].Summary is not null);
        fake.ClearGate(mostaql);
        dimGate.TrySetResult(true);
        WaitUntilStore(() => store.Peek(mostaql) is { Generation: { Value: >= 3 } }, "refine landed");

        // Peek-time freshness: past the horizon the snapshot reads Stale without any query.
        clock = clock.AddSeconds(120);
        Check("Peek reclassifies an old snapshot as Stale (pure stamp arithmetic, no query)",
            store.Peek(mostaql)?.Freshness == MostaqlK.Services.SnapshotFreshness.Stale);
    }

    /// <summary>After the active apply, the OTHER registered sources are prefetched at lowest priority; a user refresh supersedes the chain.</summary>
    private static void TestStoreWarmPeerPrefetch()
    {
        var mostaql = MostaqlK.Types.Brands.SourceId.LegacyDefaultSource;
        var nafezly = MostaqlK.Types.Brands.SourceId.From(PlainString.From("nafezly"));
        var fake = new FakeFeedData();
        fake.SetRecent(mostaql, StoreSummary(mostaql, 10));
        fake.SetRecent(nafezly, StoreSummary(nafezly, 90));

        var store = new MostaqlK.Services.SourceFeedStore(fake, [mostaql, nafezly]);

        _ = store.RefreshAsync(mostaql);
        WaitUntilStore(() => fake.Calls("recent:nafezly") >= 1, "warm peer prefetched after the active apply");
        Check("prefetched peer is memory-hot: nafezly snapshot Confirmed",
            store.Peek(nafezly) is { Generation: { Value: >= 1 } } p && p.Items.All(i => i.State == MostaqlK.Services.FeedRowState.Confirmed));
        Check("prefetch does not paint the ACTIVE source's list (no cross-source batch for mostaql beyond its own)",
            fake.Calls("recent:mostaql") == 1);

        // Peer TTL: a second active refresh right after must NOT re-query the hot peer.
        var peerCallsBefore = fake.Calls("recent:nafezly");
        _ = store.RefreshAsync(mostaql);
        WaitUntilStore(() => fake.Calls("recent:mostaql") == 2, "second active refresh applied");
        Check("hot peer skipped within its prefetch TTL", fake.Calls("recent:nafezly") == peerCallsBefore);

        // Supersession: user morphs to nafezly WHILE its prefetch is stalled → the user intent wins.
        var nafezly2 = MostaqlK.Types.Brands.SourceId.From(PlainString.From("nafezly"));
        var fake2 = new FakeFeedData();
        fake2.SetRecent(mostaql, StoreSummary(mostaql, 10));
        fake2.SetRecent(nafezly2, StoreSummary(nafezly2, 90));
        var store2 = new MostaqlK.Services.SourceFeedStore(fake2, [mostaql, nafezly2]);
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        fake2.Gate(nafezly2, gate);
        _ = store2.RefreshAsync(mostaql); // its apply kicks the nafezly prefetch → stalls on the gate
        WaitUntilStore(() => fake2.Calls("recent:nafezly") == 1, "peer prefetch in flight (stalled)");

        fake2.SetRecent(nafezly2, StoreSummary(nafezly2, 90), StoreSummary(nafezly2, 91));
        fake2.ClearGate(nafezly2);
        _ = store2.RefreshAsync(nafezly2); // user morph to the peer supersedes the stalled prefetch
        gate.TrySetResult(true);
        WaitUntilStore(() => store2.Peek(nafezly2) is { Generation: { Value: >= 2 } }, "user refresh applied on the peer");
        Check("superseded prefetch never paints: user-intent batch owns the final snapshot",
            store2.Peek(nafezly2) is { Generation: { Value: >= 2 } } u && u.Items.Count == 2 && u.Items.All(i => i.State == MostaqlK.Services.FeedRowState.Confirmed));
    }

    /// <summary>Card-tap optimistic flip: same-generation overlay, badge decrement, and no flicker back when a refine lands before the deferred DB write.</summary>
    private static void TestStoreOptimisticReadOverlay()
    {
        var mostaql = MostaqlK.Types.Brands.SourceId.LegacyDefaultSource;
        var nafezly = MostaqlK.Types.Brands.SourceId.From(PlainString.From("nafezly"));
        var fake = new FakeFeedData();
        fake.SetRecent(mostaql, StoreSummary(mostaql, 10), StoreSummary(mostaql, 11));

        var store = new MostaqlK.Services.SourceFeedStore(fake, [mostaql, nafezly]);
        _ = store.RefreshAsync(mostaql);
        WaitUntilStore(() => store.Peek(mostaql) is { Generation: { Value: 1 } }, "confirmed landed");

        var id10 = SiteProjectId.From(PlainLong.From(10));
        var genBefore = store.Peek(mostaql)!.Generation;
        store.ApplyOptimisticRead(mostaql, id10);
        var peeked = store.Peek(mostaql)!;
        Check("optimistic flip: row exists as read in the very next snapshot",
            peeked.Items.Any(i => i.ProjectId == id10 && !i.IsUnread.Value) && !peeked.Items.Any(i => i.ProjectId == id10 && i.IsUnread.Value));
        Check("optimistic flip is an OVERLAY (same generation, no new batch)", peeked.Generation == genBefore);
        Check("unread badge rides the overlay down immediately", peeked.Counts.Unread.Value == 2);

        // Refine lands while the deferred DB write has NOT yet flipped the row (DB still says unread):
        // the overlay must keep it read — no flicker back to 1.
        _ = store.RefreshAsync(mostaql);
        WaitUntilStore(() => store.Peek(mostaql)!.Generation.Value > genBefore.Value, "refine applied");
        var refined = store.Peek(mostaql)!;
        Check("refine racing the deferred write keeps the optimistic read (no flicker)",
            refined.Items.Any(i => i.ProjectId == id10 && !i.IsUnread.Value) && refined.Counts.Unread.Value >= 0);
    }

    // -----------------------------------------------------------------
    // Layers (Step 0): resolution rules + identity-literals lint
    // -----------------------------------------------------------------

    private static void TestLayerResolverSingleWinner()
    {
        static NonEmptyString Text(string value) => NonEmptyString.From(PlainString.From(value));

        var layers = new List<LayerRegistration<string>>
        {
            new(LayerKey.Base, "base"),
            new(LayerKey.For(LayerAxis.Source, Text("nafezly")), "by-source"),
            new(LayerKey.For(LayerAxis.Channel, NonEmptyString.From(ChannelLayer.Canary)), "by-channel"),
            new(new LayerKey(
                new LayerCoordinate(LayerAxis.Source, Text("nafezly")),
                new LayerCoordinate(LayerAxis.Channel, NonEmptyString.From(ChannelLayer.Canary))), "tie-breaker"),
        };

        var seam = Text("seam");
        Check("layer: base wins when nothing matches",
            LayerResolver.Resolve(seam, layers, LayerCtx("mostaql", ChannelLayer.Stable)) == "base");
        Check("layer: source match wins over base",
            LayerResolver.Resolve(seam, layers, LayerCtx("nafezly", ChannelLayer.Stable)) == "by-source");
        Check("layer: channel match wins over base",
            LayerResolver.Resolve(seam, layers, LayerCtx("mostaql", ChannelLayer.Canary)) == "by-channel");
        Check("layer: tie-breaker beats both single-axis layers",
            LayerResolver.Resolve(seam, layers, LayerCtx("nafezly", ChannelLayer.Canary)) == "tie-breaker");
    }

    private static void TestLayerResolverAmbiguityThrows()
    {
        static NonEmptyString Text(string value) => NonEmptyString.From(PlainString.From(value));

        // Two single-axis layers genuinely disagree at one cell with no tie-breaker registered:
        // resolution must fail loudly, never pick by registration order.
        var layers = new List<LayerRegistration<string>>
        {
            new(LayerKey.Base, "base"),
            new(LayerKey.For(LayerAxis.Source, Text("nafezly")), "by-source"),
            new(LayerKey.For(LayerAxis.Channel, NonEmptyString.From(ChannelLayer.Canary)), "by-channel"),
        };
        Check("layer: equal-specificity collision throws",
            ThrowsLayer<AmbiguousLayerException>(() => LayerResolver.Resolve(Text("seam"), layers, LayerCtx("nafezly", ChannelLayer.Canary))));
    }

    private static void TestLayerResolverDuplicateCellThrows()
    {
        var layers = new List<LayerRegistration<string>>
        {
            new(LayerKey.Base, "base"),
            new(LayerKey.Base, "second-base"),
        };
        Check("layer: duplicate cell throws",
            ThrowsLayer<DuplicateLayerException>(() => LayerResolver.Resolve(
                NonEmptyString.From(PlainString.From("seam")),
                layers,
                LayerCtx("mostaql", ChannelLayer.Stable))));
    }

    private static void TestLayerResolverMissingBaseThrows()
    {
        static NonEmptyString Text(string value) => NonEmptyString.From(PlainString.From(value));

        var layers = new List<LayerRegistration<string>>
        {
            new(LayerKey.For(LayerAxis.Source, Text("nafezly")), "by-source"),
        };
        Check("layer: missing base throws",
            ThrowsLayer<MissingBaseException>(() => LayerResolver.Resolve(Text("seam"), layers, LayerCtx("mostaql", ChannelLayer.Stable))));
    }

    private static void TestLayerChainAscendingSpecificity()
    {
        static NonEmptyString Text(string value) => NonEmptyString.From(PlainString.From(value));

        var layers = new List<LayerRegistration<string>>
        {
            new(new LayerKey(
                new LayerCoordinate(LayerAxis.Source, Text("nafezly")),
                new LayerCoordinate(LayerAxis.Channel, NonEmptyString.From(ChannelLayer.Canary))), "tie"),
            new(LayerKey.For(LayerAxis.Channel, NonEmptyString.From(ChannelLayer.Canary)), "channel"),
            new(LayerKey.Base, "base"),
            new(LayerKey.For(LayerAxis.Source, Text("nafezly")), "source"),
        };
        var seam = Text("seam");
        var chain = LayerResolver.ResolveChain(seam, layers, LayerCtx("nafezly", ChannelLayer.Canary));
        Check("layer: chain folds base→source→channel→tie regardless of registration order",
            string.Join(">", chain.Select(r => r.Value)) == "base>source>channel>tie",
            string.Join(">", chain.Select(r => r.Value)));

        var otherChain = LayerResolver.ResolveChain(seam, layers, LayerCtx("mostaql", ChannelLayer.Stable));
        Check("layer: chain keeps only matching layers",
            otherChain.Count == 1 && otherChain[0].Value == "base");
    }

    private static void TestIdentityLiterals()
    {
        var root = FindRepoRoot();
        // The brand string may appear as a runtime literal in exactly one place (ChannelIdentity);
        // everywhere else it must be derived — layered-isolability §6: isolation is a build error.
        var allowlist = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // Process name is deliberately shared across channels (the exe is not renamed); the
            // literal is only a fallback for when ProcessPath is unavailable.
            [$"{RepoPaths.DesktopRoot}/Platforms/Windows/NativeCrashForwarder.cs"] = "MostaqlK.exe fallback",
            // Mobile keystore alias: mobile has no channel split (separate applicationId is the
            // mobile story), so this is stable-only identity by design.
            [$"{RepoPaths.MauiSharedRoot}/Infrastructure/Security/_SecretProtector.Mobile.cs"] = "mobile keystore alias",
        };

        var violations = new List<string>();
        foreach (var dir in RepoPaths.AllMauiClientRoots
            .SelectMany(r => new[] { $"{r}/Core", $"{r}/Features", $"{r}/Infrastructure", $"{r}/Platforms", $"{r}/Services", $"{r}/UI" })
            .Concat(RepoPaths.AllCoreTierRoots))
        {
            var path = Path.Combine(root, dir);
            if (!Directory.Exists(path))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(path, "*.cs", SearchOption.AllDirectories))
            {
                ScanIdentityFile(root, file, allowlist, violations);
            }
        }
        foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.TopDirectoryOnly))
        {
            ScanIdentityFile(root, file, allowlist, violations);
        }

        Check("identity: brand literal lives only in ChannelIdentity (+allowlist)",
            violations.Count == 0,
            string.Join(" | ", violations));
    }

    private static void ScanIdentityFile(string root, string file, Dictionary<string, string> allowlist, List<string> violations)
    {
        var rel = Path.GetRelativePath(root, file);
        var normalizedRel = rel.Replace('\\', '/');
        if (rel.Contains("ChannelIdentity", StringComparison.Ordinal)) return;
        if (normalizedRel.Contains("/obj/", StringComparison.Ordinal) || normalizedRel.Contains("/bin/", StringComparison.Ordinal)) return;
        if (allowlist.ContainsKey(normalizedRel)) return;

        var lines = File.ReadAllLines(file);
        for (var i = 0; i < lines.Length; i++)
        {
            var trimmed = lines[i].TrimStart();
            if (trimmed.StartsWith("//", StringComparison.Ordinal) || trimmed.StartsWith("*", StringComparison.Ordinal)) continue;

            var at = trimmed.IndexOf("\"MostaqlK", StringComparison.Ordinal);
            if (at >= 0)
            {
                violations.Add($"{rel}:{i + 1} {trimmed[..Math.Min(trimmed.Length, 90)]}");
            }
        }
    }

    private static IReadOnlyDictionary<LayerAxis, NonEmptyString> LayerCtx(string source, LowercaseString channel) =>
        new Dictionary<LayerAxis, NonEmptyString>
        {
            [LayerAxis.Source] = NonEmptyString.From(PlainString.From(source)),
            [LayerAxis.Channel] = NonEmptyString.From(channel),
        };

    private static bool ThrowsLayer<TException>(Action action) where TException : Exception
    {
        try
        {
            action();
            return false;
        }
        catch (TException)
        {
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "MostaqlK.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException($"MostaqlK.slnx not found above {AppContext.BaseDirectory}");
    }

    // -----------------------------------------------------------------
    // SettingsCatalog (Step 2): base integrity + layer merge rules
    // -----------------------------------------------------------------

    private sealed class FakeSettingsContribution(
        SourceId source,
        IReadOnlyList<SettingsDescriptor> adds,
        IReadOnlyList<SettingsDescriptorPatch> overrides) : ISourceSettingsContribution
    {
        public SourceId Source { get; } = source;
        public IReadOnlyList<SettingsDescriptor> Adds { get; } = adds;
        public IReadOnlyList<SettingsDescriptorPatch> Overrides { get; } = overrides;
    }

    private static void TestSettingsCatalogBuiltinIntegrity()
    {
        var keys = SettingsCatalog.Builtin.Select(d => d.Key.ToString()).ToList();
        Check("catalog: builtin keys unique", keys.Distinct(StringComparer.Ordinal).Count() == keys.Count);

        var ids = SettingsCatalog.Builtin.Where(d => d.AutomationId.Length > 0).Select(d => d.AutomationId.Value).ToList();
        Check("catalog: AutomationIds unique", ids.Distinct(StringComparer.Ordinal).Count() == ids.Count);

        Check("catalog: surfaces the three formerly UI-less settings",
            keys.Contains(SettingsKeys.SafeRequests.ToString())
            && keys.Contains(SettingsKeys.MaxConcurrentDetailFetches.ToString())
            && keys.Contains(SettingsKeys.IncludeAssets.ToString()));

        Check("catalog: reproduces every UI-test AutomationId",
            ids.Contains("Settings_PollIntervalInput") && ids.Contains("Settings_RequestsPerMinuteInput")
            && ids.Contains("Settings_GroupingModePicker") && ids.Contains("Settings_GroupingThresholdInput")
            && ids.Contains("Settings_DarkModeToggle") && ids.Contains("Settings_SaveButton")
            && ids.Contains("Settings_SourceNotificationsToggle") && ids.Contains("Settings_RememberSourceToggle")
            && ids.Contains("Settings_OpenCookieEditorButton") && ids.Contains("Settings_ViewArchiveButton"));

        Check("catalog: mobile AutomationIds preserved where they historically differ",
            SettingsCatalog.Builtin.First(d => d.Key == SettingsKeys.PollIntervalSeconds).AutomationIdMobile?.Value == "Settings_Mobile_PollIntervalEntry"
            && SettingsCatalog.Builtin.First(d => d.Key == SettingsKeys.MaxRequestsPerMinute).AutomationIdMobile?.Value == "Settings_Mobile_RateLimitEntry");
    }

    private static void TestSettingsCatalogPartialOverride()
    {
        var nafezly = NafezlySource.Instance;
        var contrib = new FakeSettingsContribution(nafezly.Id, [],
            [new SettingsDescriptorPatch(SettingKey.From(PlainString.From("session-cookie"))) { LabelAr = NonEmptyString.From(PlainString.From("ارفع ملف ال cookies الخاص بك لموقع نفذلي")) }]);

        var composed = SettingsCatalog.Compose(nafezly, [contrib]);
        var cookie = composed.Descriptors.First(d => d.Key.ToString() == "session-cookie");

        Check("override: only the label changed",
            cookie.LabelAr.Value == "ارفع ملف ال cookies الخاص بك لموقع نفذلي");
        Check("override: shape, validation and ids stayed global",
            cookie.Shape == SettingsShape.CookieEditor
            && cookie.Validation == SettingsValidationKind.CookieParse
            && cookie.AutomationId.Value == "Settings_OpenCookieEditorButton"
            && cookie.AutomationIdMobile?.Value == "Settings_Mobile_SessionCookieEntry");

        // Control copy is overridable the same way the label is — a source may rename the button
        // it shares with everyone else without restating the row's behavior.
        var buttonOnly = SettingsCatalog.Compose(nafezly, [new FakeSettingsContribution(nafezly.Id, [],
            [new SettingsDescriptorPatch(SettingKey.From(PlainString.From("session-cookie")))
            {
                ActionLabelAr = NonEmptyString.From(PlainString.From("ارفع ملف تنفيذلي")),
                HintTone = SettingsHintTone.Success,
            }])]).Descriptors.First(d => d.Key.ToString() == "session-cookie");

        Check("override: action copy + hint tone patch independently, label stays global",
            buttonOnly.ActionLabelAr?.Value == "ارفع ملف تنفيذلي"
            && buttonOnly.HintTone == SettingsHintTone.Success
            && buttonOnly.LabelAr == SettingsCatalog.Compose(nafezly, []).Descriptors
                .First(d => d.Key.ToString() == "session-cookie").LabelAr);
    }

    private static void TestSettingsCatalogFullReplace()
    {
        var nafezly = NafezlySource.Instance;
        var replacement = new SettingsDescriptor(
            SettingsKeys.PollIntervalSeconds, SettingsShape.Slider, SettingsScope.PerSource,
            NonEmptyString.From(PlainString.From("نبضة الفحص")), NonEmptyString.From(PlainString.From("platform")), NonNegativeInt.From(PlainInt.From(10)))
        { Min = NonNegativeInt.From(PlainInt.From(5)), Max = PositiveInt.From(PlainInt.From(120)), Value = SettingsValueKind.Int };
        var contrib = new FakeSettingsContribution(nafezly.Id, [replacement], []);

        var composed = SettingsCatalog.Compose(nafezly, [contrib]);
        var poll = composed.Descriptors.First(d => d.Key == SettingsKeys.PollIntervalSeconds);

        Check("replace: full descriptor overrides base entirely",
            poll.Shape == SettingsShape.Slider && poll.LabelAr.Value == "نبضة الفحص" && poll.Max?.Value == 120
            && poll.AutomationId.Length == 0);
    }

    private static void TestSettingsCatalogUnknownKeyTolerance()
    {
        var nafezly = NafezlySource.Instance;
        var contrib = new FakeSettingsContribution(nafezly.Id, [],
            [new SettingsDescriptorPatch(SettingKey.From(PlainString.From("a-row-someone-deleted"))) { LabelAr = NonEmptyString.From(PlainString.From("x")) }]);

        var composed = SettingsCatalog.Compose(nafezly, [contrib]);
        Check("catalog: override for a removed key is dropped, not fatal",
            composed.IgnoredOverrides.Contains(SettingKey.From(PlainString.From("a-row-someone-deleted"))));
    }

    private static void TestSettingsCatalogVisibilityFlags()
    {
        var mostaql = SettingsCatalog.Compose(MostaqlSource.Instance, []);
        var nafezly = SettingsCatalog.Compose(NafezlySource.Instance, []);

        Check("visibility: supervised-types absent for both sources (flag false)",
            !mostaql.Descriptors.Any(d => d.Key.ToString() == "supervised-types")
            && !nafezly.Descriptors.Any(d => d.Key.ToString() == "supervised-types"));
        // The remember-close-choice row used to be Visible=false ("owned by the dialog"); it is a
        // real setting — it is how a user UNDOES a remembered choice — so it now composes as a
        // toggle, while genuinely hidden-by-design rows still never appear.
        Check("visibility: the remember-close row composes as a toggle",
            mostaql.Descriptors.Any(d => d.Key == SettingsKeys.CloseBehaviorRemembered
                && d.Shape == SettingsShape.Toggle && d.Visible.Value));
        Check("visibility: a Visible=false descriptor never composes",
            !SettingsCatalog.Compose(MostaqlSource.Instance, [],
                [.. SettingsCatalog.Builtin,
                 new(SettingKey.From(PlainString.From("hidden-row")), SettingsShape.Toggle, SettingsScope.Global, NonEmptyString.From(PlainString.From("x")), NonEmptyString.From(PlainString.From("general")), NonNegativeInt.From(PlainInt.From(999))) { Visible = PlainBool.False }])
                .Descriptors.Any(d => d.Key.ToString() == "hidden-row"));
        Check("visibility: both sources keep the cookie editor + cadence rows",
            mostaql.Descriptors.Any(d => d.Key.ToString() == "session-cookie")
            && nafezly.Descriptors.Any(d => d.Key.ToString() == "session-cookie")
            && mostaql.Descriptors.Any(d => d.Key == SettingsKeys.PollIntervalSeconds));
        Check("catalog: band order follows each section header's rank (system, platform, actions)",
            mostaql.Descriptors.Select(d => d.Section.Value).Distinct().SequenceEqual(["system", "platform", "actions"]),
            string.Join(",", mostaql.Descriptors.Select(d => d.Section.Value).Distinct()));
        Check("catalog: the system band opens with its header and the platform band follows",
            mostaql.Descriptors[0].Shape == SettingsShape.SectionHeader && mostaql.Descriptors[0].Section.Value == "system");
    }

    /// <summary>
    /// The System/Platform classification, pinned as data. Band membership and storage scope are two
    /// different descriptor fields (Section vs Scope), and the whole point of the split is that they
    /// agree — so this is the check that stops the page quietly rotting back into "row says system,
    /// value lives in one platform's container".
    /// </summary>
    private static void TestSettingsScopeClassification()
    {
        var systemRows = new[]
        {
            SettingsKeys.PollIntervalSeconds.ToString(), SettingsKeys.SafeRequests.ToString(), SettingsKeys.MaxConcurrentDetailFetches.ToString(),
            SettingsKeys.NotificationGroupingEnabled.ToString(), SettingsKeys.GroupingMode.ToString(), SettingsKeys.GroupingThreshold.ToString(),
            SettingsKeys.StartupEnabled.ToString(), SettingsKeys.RememberLastSource.ToString(), SettingsKeys.IsDarkMode.ToString(),
            SettingsKeys.CloseBehaviorAction.ToString(), SettingsKeys.CloseBehaviorRemembered.ToString(),
            // The switch row lives with the system's settings (its set is one app-wide value) even
            // though every value inside it describes one platform.
            "platform-switches",
        };
        var platformRows = new[]
        {
            SettingsKeys.MaxRequestsPerMinute.ToString(), SettingsKeys.QueryParams.ToString(), SettingsKeys.IncludeAssets.ToString(),
            SettingsKeys.EnableSourceNotifications.ToString(), "session-cookie", "budget-currency", "supervised-types",
            "last-scan", "archive",
        };

        foreach (var key in systemRows)
        {
            var d = SettingsCatalog.BuiltinByKey[SettingKey.From(PlainString.From(key))];
            Check($"classification: {key} is a system row stored flat",
                d.Section.Value == "system" && d.Scope == SettingsScope.Global,
                $"section={d.Section} scope={d.Scope}");
        }

        foreach (var key in platformRows)
        {
            var d = SettingsCatalog.BuiltinByKey[SettingKey.From(PlainString.From(key))];
            Check($"classification: {key} stays in the platform band",
                d.Section.Value == "platform" && d.Scope == SettingsScope.PerSource,
                $"section={d.Section} scope={d.Scope}");
        }

        // The rate row is the split's deliberate exception, and it is the one a future reader is most
        // likely to "complete" by moving it — so the reason is asserted, not just trusted to a comment.
        Check("classification: the rate budget stays per-platform (each pipeline owns its limiter)",
            SettingsCatalog.BuiltinByKey[SettingsKeys.MaxRequestsPerMinute].Scope == SettingsScope.PerSource);

        Check("classification: every moved key is declared Global, so the harvest matches the catalog",
            SettingsScopeHarvest.MovedToSystem.Keys.All(key =>
                SettingsCatalog.BuiltinByKey[key].Scope == SettingsScope.Global),
            string.Join(",", SettingsScopeHarvest.MovedToSystem.Keys.Where(key =>
                SettingsCatalog.BuiltinByKey[key].Scope != SettingsScope.Global)));

        Check("classification: no per-platform key is being harvested",
            !SettingsScopeHarvest.MovedToSystem.Keys.Contains(SettingsKeys.MaxRequestsPerMinute));
    }

    /// <summary>
    /// A contributed section ranks itself through its own header's Order instead of inheriting
    /// "whatever section appeared last" — the nafezly-lands-after-the-save-button wart.
    /// </summary>
    private static void TestSettingsSectionRanking()
    {
        var nafezly = SettingsCatalog.Compose(
            NafezlySource.Instance,
            [new NafezlySettingsContribution()]);

        var bands = nafezly.Descriptors.Select(d => d.Section.Value).Distinct().ToList();
        Check("ranking: nafezly's section sits between the platform band and the actions band",
            bands.SequenceEqual(["system", "platform", "nafezly", "actions"]),
            string.Join(",", bands));

        Check("ranking: each band opens with its own header row",
            bands.All(section => nafezly.Descriptors
                .Where(d => d.Section.Value == section)
                .First().Shape == SettingsShape.SectionHeader),
            string.Join(" ; ", bands.Select(section =>
            {
                var first = nafezly.Descriptors.First(d => d.Section.Value == section);
                return $"{section}:{first.Key}/{first.Shape}/{first.Order}";
            })));

        Check("ranking: rows inside a band follow their Order, not file position",
            nafezly.Descriptors.Where(d => d.Section.Value == "system")
                .Select(d => d.Order).SequenceEqual(
                    nafezly.Descriptors.Where(d => d.Section.Value == "system").Select(d => d.Order).OrderBy(o => o)));

        // Mostaql has no contribution of its own, so the same page composes three bands.
        Check("ranking: a source that contributes nothing keeps the base bands",
            SettingsCatalog.Compose(MostaqlSource.Instance, []).Descriptors
                .Select(d => d.Section.Value).Distinct().SequenceEqual(["system", "platform", "actions"]));
    }

    /// <summary>
    /// The rules the settings screen enforces, checked as DATA (step 4 moved them out of four
    /// hand-written `OnXChanged` blocks). The exact Arabic strings are asserted because the UI tests
    /// and, more importantly, the user read them — a reworded error is a behavior change.
    /// </summary>
    private static void TestSettingsValidatorRules()
    {
        var rows = SettingsCatalog.Compose(MostaqlSource.Instance, []).Descriptors;
        var poll = rows.First(d => d.Key == SettingsKeys.PollIntervalSeconds);
        var rpm = rows.First(d => d.Key == SettingsKeys.MaxRequestsPerMinute);
        var mode = rows.First(d => d.Key == SettingsKeys.GroupingMode);

        Check("validator: in-range cadence accepted", SettingsValidator.Validate(poll, PlainString.From("30")) is null);
        Check("validator: cadence below min rejected with the historical wording",
            SettingsValidator.Validate(poll, PlainString.From("9"))?.Primitive.Value == "فترة الفحص يجب أن تكون بين 10 و 3600 ثانية.");
        Check("validator: cadence above max rejected", SettingsValidator.Validate(poll, PlainString.From("3601")) is not null);
        Check("validator: non-numeric cadence rejected, not silently kept",
            SettingsValidator.Validate(poll, PlainString.From("abc")) is not null);
        Check("validator: rate floor of 1 enforced",
            SettingsValidator.Validate(rpm, PlainString.From("0"))?.Primitive.Value == "الحد الأقصى للطلبات يجب أن يكون رقمًا بين 1 و 300."
            && SettingsValidator.Validate(rpm, PlainString.From("1")) is null);
        Check("validator: ADR-0021 system ceiling of 300 RPM enforced above",
            SettingsValidator.Validate(rpm, PlainString.From("300")) is null
            && SettingsValidator.Validate(rpm, PlainString.From("301")) is not null
            && SettingsValidator.Validate(rpm, PlainString.From("100000")) is not null);
        Check("validator: enum option accepts a stored name and rejects a foreign value",
            SettingsValidator.Validate(mode, PlainString.From("AfterCount")) is null
            && SettingsValidator.Validate(mode, PlainString.From("batch"))?.Primitive.Value == "اختر نمط تجميع معروفًا.");
    }

    /// <summary>
    /// Defaults and bounds must say what the SERVICES actually do. Every row here is a drift the
    /// catalog had invented before it was wired to the live view-model (parallel-fetch ceiling,
    /// "safe requests" as a count, threshold/grouping defaults).
    /// </summary>
    private static void TestSettingsDefaultsAgreeWithServices()
    {
        var rows = SettingsCatalog.Compose(MostaqlSource.Instance, []).Descriptors;
        var concurrent = rows.First(d => d.Key == SettingsKeys.MaxConcurrentDetailFetches);
        var threshold = rows.First(d => d.Key == SettingsKeys.GroupingThreshold);
        var safe = rows.First(d => d.Key == SettingsKeys.SafeRequests);
        var mode = rows.First(d => d.Key == SettingsKeys.GroupingMode);

        Check("defaults: parallel fetch carries the ADR-0021 system ceiling (16) enforced as IntRange",
            concurrent.Min?.Value == 1 && concurrent.Max?.Value == 16
            && concurrent.Validation == SettingsValidationKind.IntRange
            && concurrent.DefaultLiteral?.Value == "2");
        Check("defaults: grouping threshold matches NotificationGrouper (5)",
            threshold.DefaultLiteral?.Value == "5");
        Check("defaults: safe-requests is the bool the limiter actually takes",
            safe.Shape == SettingsShape.Toggle && safe.Value == SettingsValueKind.Bool
            && safe.DefaultLiteral?.Value == "true");
        Check("defaults: grouping options carry the enum names the repository already stores",
            mode.Options!.Select(o => o.Value.Primitive.Value).SequenceEqual(["EndOfMinute", "AfterMinutes", "AfterCount"])
            && mode.DefaultLiteral?.Value == "EndOfMinute");
    }

    /// <summary>
    /// Step 5: a source's own settings rows are descriptors folded in at its layer. This is the
    /// independent-growth proof — nafezly gains a section with zero shared-code edits, and the same
    /// contribution object handed to another source composes NOTHING for it.
    /// </summary>
    private static void TestNafezlyDescriptorContribution()
    {
        var contribution = new MostaqlK.Sources.Nafezly.Contributions.NafezlySettingsContribution();
        var nafezlyRows = SettingsCatalog.Compose(NafezlySource.Instance, [contribution]).Descriptors;
        var section = nafezlyRows
            .Where(d => d.Section == MostaqlK.Sources.Nafezly.Contributions.NafezlySettingsContribution.SectionKey)
            .ToList();

        Check("contribution: the section brings its own Arabic header row",
            section.Any(d => d.Shape == SettingsShape.SectionHeader && d.LabelAr.Value == "إعدادات نفذلي"));
        Check("contribution: the retry toggle is a bool row defaulting on",
            section.Any(d => d.Key == MostaqlK.Sources.Nafezly.Contributions.NafezlySettingsKeys.EnrichmentRetryEnabled
                && d.Shape == SettingsShape.Toggle
                && d.Value == SettingsValueKind.Bool
                && d.DefaultLiteral?.Value == "true"));
        Check("contribution: exactly one session read-out composes (capability flag gates the pair)",
            section.Count(d => d.Shape == SettingsShape.ReadOnlyStat) == 1);
        Check("contribution: the module key never enters the base layer",
            !SettingsCatalog.Compose(MostaqlSource.Instance, []).Descriptors
                .Any(d => d.Key == MostaqlK.Sources.Nafezly.Contributions.NafezlySettingsKeys.EnrichmentRetryEnabled));
        Check("contribution: the same contribution composes nothing for another source",
            !SettingsCatalog.Compose(MostaqlSource.Instance, [contribution]).Descriptors
                .Any(d => d.Section == MostaqlK.Sources.Nafezly.Contributions.NafezlySettingsContribution.SectionKey));
    }

    /// <summary>
    /// System/Platform split step 0: <see cref="ScopedSettings"/> is the only thing that turns a row's
    /// scope into a storage container, so the routing rules are pinned here. The fake mirrors
    /// <c>FilePreferencesSettingsRepository</c> exactly, including the legacy read-through (a
    /// namespaced read that misses falls back to the flat key) — the direction that read-through does
    /// NOT cover is flat→container, which is why moving a row to Global needs a harvest instead.
    /// </summary>
    private static void TestScopedSettingsRoutesByScope()
    {
        var repo = new FakeSettingsRepository();
        var mostaql = SourceId.From(PlainString.From("mostaql"));
        var nafezly = SourceId.From(PlainString.From("nafezly"));

        var globalRow = new SettingsDescriptor(SettingKey.From(PlainString.From("g_rate")), SettingsShape.Toggle, SettingsScope.Global, NonEmptyString.From(PlainString.From("x")), NonEmptyString.From(PlainString.From("system")), NonNegativeInt.From(PlainInt.From(1)));
        var sourceRow = new SettingsDescriptor(SettingKey.From(PlainString.From("p_rate")), SettingsShape.Toggle, SettingsScope.PerSource, NonEmptyString.From(PlainString.From("x")), NonEmptyString.From(PlainString.From("platform")), NonNegativeInt.From(PlainInt.From(1)));

        repo.SaveScoped(globalRow, mostaql, true);
        Check("scope routing: a Global row writes the flat container and nothing else",
            repo.Flat.ContainsKey("g_rate") && repo.Namespaced("mostaql").Count == 0,
            $"flat={repo.Flat.Count} mostaql={repo.Namespaced("mostaql").Count}");

        repo.SaveScoped(sourceRow, mostaql, false);
        Check("scope routing: a PerSource row writes its own container and never the flat key",
            repo.Namespaced("mostaql").ContainsKey("p_rate") && !repo.Flat.ContainsKey("p_rate"));

        // The class this seam exists to prevent: one key, two containers, and a reader that picks.
        repo.Namespaced("nafezly")["p_rate"] = true;
        Check("scope routing: the same key reads a different value per container",
            repo.ReadScoped(sourceRow, mostaql, false) == false
            && repo.ReadScoped(sourceRow, nafezly, false) == true);

        Check("scope routing: a Global read never sees a namespaced value",
            repo.ReadScoped(SettingsScope.Global, mostaql, SettingKey.From(PlainString.From("p_rate")), false) == false);

        Check("scope routing: a PerSource read still falls through to the legacy flat key",
            repo.ReadScoped(SettingsScope.PerSource, nafezly, SettingKey.From(PlainString.From("g_rate")), false) == true,
            "the flat g_rate=true must answer for nafezly until its own container is written");

        Check("scope routing: HasValueScoped asks only the container that scope actually reads",
            repo.HasValueScoped(SettingsScope.Global, mostaql, SettingKey.From(PlainString.From("p_rate"))).Value == false
            && repo.HasValueScoped(SettingsScope.PerSource, mostaql, SettingKey.From(PlainString.From("p_rate"))).Value == true);
    }

    /// <summary>
    /// The drift this task cannot afford: the catalog says a row is Global while some reader still
    /// asks the repository for the source's container (or the reverse). Scanned from source text
    /// because no compile-time rule connects a call site to a descriptor — same "isolation is a build
    /// error" mechanism as <see cref="TestIdentityLiterals"/>.
    /// </summary>
    private static void TestSettingsCallSiteScopesMatchCatalog()
    {
        var root = FindRepoRoot();
        // The call sites name the constant (SettingsKeys.SafeRequests); the catalog keys its value
        // ("settings_safe_requests"), so the lint translates identifier -> persisted key before asking.
        var keyToName = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var field in typeof(SettingsKeys).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
        {
            if (field.GetValue(null) is SettingKey settingKey)
            {
                keyToName[field.Name] = settingKey.ToString();
            }
        }

        var violations = new List<string>();
        var scanned = 0;
        foreach (var dir in RepoPaths.AllMauiClientRoots
            .SelectMany(r => new[] { $"{r}/Core", $"{r}/Features", $"{r}/Infrastructure", $"{r}/Services", $"{r}/Platforms", $"{r}/UI" })
            .Concat(RepoPaths.AllCoreTierRoots))
        {
            var path = Path.Combine(root, dir);
            if (!Directory.Exists(path))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(path, "*.cs", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (rel.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
                    || rel.Contains("/obj/", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                // The catalog declares scopes; the key table defines them. Neither is a call site.
                if (rel.Contains("SettingsCatalog", StringComparison.Ordinal)
                    || rel.EndsWith("ISettingsRepository.cs", StringComparison.Ordinal)
                    || rel.EndsWith("ScopedSettings.cs", StringComparison.Ordinal))
                {
                    continue;
                }

                scanned += ScanScopeCallSites(root, rel, file, keyToName, violations);
            }
        }

        // A lint that silently matches nothing would pass forever, so it has to prove it looked.
        Check("scope routing: the call-site lint actually found call sites",
            scanned >= 12,
            $"{scanned} SettingsKeys call sites scanned, {violations.Count} disagreeing");
        Check("scope routing: every SettingsKeys call site matches the catalog's scope",
            violations.Count == 0,
            string.Join(" | ", violations));
    }

    private static int ScanScopeCallSites(
        string root,
        string rel,
        string file,
        Dictionary<string, string> keyToName,
        List<string> violations)
    {
        var checkedCount = 0;
        // Which container a call asks for is decided by the method name nearest before the key on the
        // same line: Get/Set/Contains (+ReadScoped/WriteScoped with SettingsScope.PerSource) are the
        // namespaced path, their *Global counterparts the flat one.
        var rules = new (string Token, SettingsScope Scope)[]
        {
            ("GetGlobal", SettingsScope.Global),
            ("SetGlobal", SettingsScope.Global),
            ("ContainsGlobal", SettingsScope.Global),
            ("SettingsScope.Global", SettingsScope.Global),
            (".Get(", SettingsScope.PerSource),
            (".Set(", SettingsScope.PerSource),
            (".Contains(", SettingsScope.PerSource),
            ("SettingsScope.PerSource", SettingsScope.PerSource),
        };

        var lines = File.ReadAllLines(file);
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].TrimStart();
            if (line.StartsWith("//", StringComparison.Ordinal) || line.StartsWith("///", StringComparison.Ordinal) || line.StartsWith("*", StringComparison.Ordinal))
            {
                continue;
            }

            foreach (var match in System.Text.RegularExpressions.Regex.Matches(line, @"SettingsKeys\.(\w+)")
                         .Cast<System.Text.RegularExpressions.Match>())
            {
                var name = match.Groups[1].Value;
                if (!keyToName.TryGetValue(name, out var keyStr)
                    || !SettingKey.TryFrom(PlainString.From(keyStr), out var key)
                    || !SettingsCatalog.TryGetBuiltin(key, out var descriptor))
                {
                    continue; // a key with no descriptor (active-source, polling-active) has no scope to match
                }

                var before = line[..match.Index];
                checkedCount++;
                SettingsScope? asked = null;
                var best = -1;
                foreach (var (token, scope) in rules)
                {
                    var at = before.LastIndexOf(token, StringComparison.Ordinal);
                    if (at > best)
                    {
                        best = at;
                        asked = scope;
                    }
                }

                if (asked is not null && asked != descriptor.Scope)
                {
                    violations.Add($"{rel}:{i + 1} asks {asked} for {name} but the catalog says {descriptor.Scope} :: {line[..Math.Min(line.Length, 110)]}");
                }
            }
        }

        return checkedCount;
    }

    /// <summary>
    /// Step 1 of the System/Platform split: <c>GetGlobal</c> has no fall-through into a platform
    /// container, so the values that move to system scope must be copied once, with the precedence the
    /// owner chose (explicit global wins → active platform → any platform that has a value), and the
    /// loser stays on disk untouched.
    /// </summary>
    private static void TestSettingsScopeHarvestPrecedence()
    {
        var mostaql = SourceId.From(PlainString.From("mostaql"));
        var nafezly = SourceId.From(PlainString.From("nafezly"));
        var all = new[] { mostaql, nafezly };

        var repo = new FakeSettingsRepository();
        repo.Namespaced("mostaql")[SettingsKeys.PollIntervalSeconds.ToString()] = 30;
        repo.Namespaced("nafezly")[SettingsKeys.PollIntervalSeconds.ToString()] = 60;
        var moved = SettingsScopeHarvest.Run(repo, mostaql, all);

        Check("harvest: the active platform's value becomes the system value",
            repo.GetGlobal(SettingsKeys.PollIntervalSeconds, 0) == 30 && moved.Count == 1,
            $"flat={repo.GetGlobal(SettingsKeys.PollIntervalSeconds, 0)} moved={string.Join(",", moved)}");
        Check("harvest: types survive the copy (an int does not arrive as a string)",
            repo.Flat[SettingsKeys.PollIntervalSeconds.ToString()] is int);
        Check("harvest: the losing platform keeps its stored value on disk",
            repo.Namespaced("nafezly").ContainsKey(SettingsKeys.PollIntervalSeconds.ToString()));

        repo = new FakeSettingsRepository();
        repo.Flat[SettingsKeys.GroupingThreshold.ToString()] = 9;
        repo.Namespaced("nafezly")[SettingsKeys.GroupingThreshold.ToString()] = 4;
        SettingsScopeHarvest.Run(repo, mostaql, all);
        Check("harvest: an explicit global value is never overwritten by a container",
            repo.GetGlobal(SettingsKeys.GroupingThreshold, 0) == 9);

        repo = new FakeSettingsRepository();
        repo.Namespaced("nafezly")[SettingsKeys.SafeRequests.ToString()] = false;
        SettingsScopeHarvest.Run(repo, mostaql, all);
        Check("harvest: a value tuned on one platform survives when the user was on another",
            repo.GetGlobal(SettingsKeys.SafeRequests, true) == false);

        repo = new FakeSettingsRepository();
        Check("harvest: a fresh store has not run yet", SettingsScopeHarvest.ShouldRun(repo).Value);
        repo.Namespaced("mostaql")[SettingsKeys.PollIntervalSeconds.ToString()] = 30;
        SettingsScopeHarvest.Run(repo, mostaql, all);
        Check("harvest: the marker makes the move one-way", !SettingsScopeHarvest.ShouldRun(repo).Value);

        repo = new FakeSettingsRepository();
        repo.Namespaced("mostaql")[SettingsKeys.MaxRequestsPerMinute.ToString()] = 12;
        repo.Namespaced("mostaql")[SettingsKeys.QueryParams.ToString()] = "category=development";
        repo.Namespaced("mostaql")[SettingsKeys.GroupingMode.ToString()] = "AfterCount";
        SettingsScopeHarvest.Run(repo, mostaql, all);
        Check("harvest: a row that stays per-platform is never copied to the flat container",
            !repo.Flat.ContainsKey(SettingsKeys.MaxRequestsPerMinute.ToString()) && !repo.Flat.ContainsKey(SettingsKeys.QueryParams.ToString()));
        Check("harvest: a moved enum row copies as the stored name, not an index",
            repo.GetGlobal(SettingsKeys.GroupingMode, string.Empty) == "AfterCount");
    }

    /// <summary>
    /// The rule that lets one SYSTEM scan interval coexist with per-site tolerance: the shared number
    /// is clamped UP to what each site accepts, so a user who wants mostaql.com checked every 15
    /// seconds cannot make nafezly.com answer four listing requests a minute (Cloudflare returns a
    /// 429/1015 for that kind of burst).
    /// </summary>
    private static void TestPollIntervalIsClampedPerSite()
    {
        Check("cadence: a shared 15s is honored by a site with no special floor",
            MostaqlSource.Instance.ClampPollInterval(PollIntervalSeconds.From(PlainInt.From(15))).Primitive.Value == 15,
            $"{MostaqlSource.Instance.ClampPollInterval(PollIntervalSeconds.From(PlainInt.From(15)))}");
        Check("cadence: the same 15s is raised to nafezly's 60s Cloudflare floor",
            NafezlySource.Instance.ClampPollInterval(PollIntervalSeconds.From(PlainInt.From(15))).Primitive.Value == 60,
            $"{NafezlySource.Instance.ClampPollInterval(PollIntervalSeconds.From(PlainInt.From(15)))}");
        Check("cadence: the shared ceiling still applies to both",
            MostaqlSource.Instance.ClampPollInterval(PollIntervalSeconds.From(PlainInt.From(99_999))) == SourceCadence.MaxPollIntervalSeconds
            && NafezlySource.Instance.ClampPollInterval(PollIntervalSeconds.From(PlainInt.From(99_999))) == SourceCadence.MaxPollIntervalSeconds);
        Check("cadence: the catalog's literals are the engine's constants, not copies of them",
            SettingsCatalog.BuiltinByKey[SettingsKeys.PollIntervalSeconds].DefaultLiteral?.Value
                == SourceCadence.DefaultPollIntervalSeconds.ToString()
            && SettingsCatalog.BuiltinByKey[SettingsKeys.MaxConcurrentDetailFetches].DefaultLiteral?.Value
                == SourceCadence.DefaultParallelDetailFetches.ToString());
        Check("cadence: a per-platform default cannot be attached to a system row",
            SettingsCatalog.BuiltinByKey[SettingsKeys.PollIntervalSeconds].DefaultFrom == DefaultFact.None
            && SettingsCatalog.BuiltinByKey[SettingsKeys.MaxRequestsPerMinute].DefaultFrom == DefaultFact.RequestsPerMinute,
            "the rate row is the only per-platform default left; interval must be one number for all");
    }

    /// <summary>
    /// Step 3: <c>تنبيهات هذه المنصة</c> was a row that persisted and was never read. The mute rule is
    /// pinned here so the row, the dispatcher and the store cannot describe three different things.
    /// </summary>
    private static void TestPlatformNotificationMute()
    {
        var repo = new FakeSettingsRepository();
        var mostaql = SourceId.From(PlainString.From("mostaql"));
        var nafezly = SourceId.From(PlainString.From("nafezly"));

        Check("mute: an unconfigured platform still notifies (the row predates any stored value)",
            !repo.IsMuted(mostaql).Value);

        repo.Set(mostaql, SettingsKeys.EnableSourceNotifications, false);
        Check("mute: switching one platform off mutes it", repo.IsMuted(mostaql).Value);
        Check("mute: and does not touch any other platform", !repo.IsMuted(nafezly).Value);

        repo.Set(mostaql, SettingsKeys.EnableSourceNotifications, true);
        Check("mute: switching it back on restores notifications", !repo.IsMuted(mostaql).Value);

        Check("mute: the row is stored per platform, never in the flat container",
            !repo.Flat.ContainsKey(SettingsKeys.EnableSourceNotifications.ToString()));
    }

    /// <summary>
    /// Step 5: the invariant behind the «المنصات» switches — at least one platform stays enabled —
    /// plus the storage shape that makes it atomic (one flat set, not one flag per container).
    /// </summary>
    private static void TestPlatformEnablementKeepsAtLeastOne()
    {
        var repo = new FakeSettingsRepository();
        var enablement = new PlatformEnablement(
            repo, new SourceRegistry([MostaqlSource.Instance, NafezlySource.Instance]));
        var mostaql = SourceId.From(PlainString.From("mostaql"));
        var nafezly = SourceId.From(PlainString.From("nafezly"));

        Check("enablement: every registered platform starts enabled (an absent set means all on)",
            enablement.IsEnabled(mostaql).Value && enablement.IsEnabled(nafezly).Value);
        Check("enablement: nothing is locked while more than one platform is on",
            enablement.LockedSource is null);

        var first = enablement.TrySetEnabled(nafezly, PlainBool.False);
        Check("enablement: a platform may be switched off while another stays on",
            first.Applied.Value && !enablement.IsEnabled(nafezly).Value,
            $"applied={first.Applied} reason={first.ReasonKey}");
        Check("enablement: the remaining platform becomes the locked one",
            enablement.LockedSource == mostaql);

        var refused = enablement.TrySetEnabled(mostaql, PlainBool.False);
        Check("enablement: switching off the last platform is refused, not applied",
            !refused.Applied.Value && refused.ReasonKey == PlatformEnablement.ReasonLastEnabledPlatform
            && enablement.IsEnabled(mostaql).Value,
            $"applied={refused.Applied} reason={refused.ReasonKey}");

        enablement.TrySetEnabled(nafezly, PlainBool.True);
        Check("enablement: re-enabling releases the lock",
            enablement.LockedSource is null && enablement.IsEnabled(nafezly).Value);

        Check("enablement: the set is one flat key, never a flag per platform container",
            repo.Flat.ContainsKey(SettingsKeys.DisabledPlatforms.ToString())
            && !repo.Namespaced("nafezly").ContainsKey(SettingsKeys.DisabledPlatforms.ToString()));

        // A platform removed from a later build must not take the settings page or the pipeline down.
        repo.Flat[SettingsKeys.DisabledPlatforms.ToString()] = "ghost-platform, nafezly";
        Check("enablement: an unknown stored id is inert while the known one still applies",
            enablement.IsEnabled(mostaql).Value && !enablement.IsEnabled(nafezly).Value);

        repo.Flat[SettingsKeys.DisabledPlatforms.ToString()] = "ghost-platform";
        Check("enablement: a set of only unknown ids leaves every real platform on",
            enablement.IsEnabled(mostaql).Value && enablement.IsEnabled(nafezly).Value);

        Check("enablement: the switch row composes in the system band with its own shape",
            SettingsCatalog.Compose(MostaqlSource.Instance, []).Descriptors
                .Any(d => d.Key.Primitive.Value == "platform-switches"
                    && d.Shape == SettingsShape.PlatformSwitches
                    && d.Section.Value == "system"
                    && d.AutomationId.Value == "Settings_PlatformSwitches"));
    }

    /// <summary>
    /// The renderer's switch over a CLOSED enum is the one place a new shape can be added and then
    /// crash at runtime (`default: throw`). The compiler cannot catch it across files, so this scans
    /// the unit's source and fails when a shape has no branch.
    /// </summary>
    private static void TestRendererCoversEveryShape()
    {
        var root = FindRepoRoot();
        var renderer = RepoPaths.MauiSharedPath(root, "UI", "PlatformComponents", "SettingsRow", "SettingsRow.cs");
        var source = File.ReadAllText(renderer);

        var missing = Enum.GetValues<SettingsShape>()
            .Where(shape => !source.Contains($"SettingsShape.{shape}", StringComparison.Ordinal))
            .ToList();

        Check("renderer: every SettingsShape has a branch in SettingsRow",
            missing.Count == 0,
            string.Join(",", missing));

        Check("renderer: the switch keeps its exhaustive default throw",
            source.Contains("throw new ArgumentOutOfRangeException", StringComparison.Ordinal));
    }

    /// <summary>
    /// An exception escaping an <c>IDispatcherTimer</c> tick never reaches
    /// <c>Application.UnhandledException</c>: WinUI raises ticks through its own delegate adapter, and
    /// combase stows whatever leaves it and fail-fasts the process (0xC000027B) - proven from two
    /// dumps on 2026-10-28 whose faulting stack is
    /// <c>DispatcherQueueTimer::TimerCallback → TimeoutManager::Callback_OnDispatch →
    /// Microsoft.UI.Xaml → combase!RoFailFastWithErrorContextInternal2</c>, carrying two different
    /// inner errors (0x80004002, 0x80004005). So the escape itself is fatal, whatever threw.
    /// Every tick subscription therefore runs inside <c>TickerGuard</c>, and the next unit that
    /// forgets must fail a check instead of shipping a kill-the-tray-build crash.
    /// </summary>
    private static void TestTickerCallbacksAreGuarded()
    {
        var root = FindRepoRoot();

        Check("ticker guard: TickerGuard.cs exists as the one guarded seam",
            File.Exists(RepoPaths.MauiSharedPath(root, "UI", "PlatformComponents", "TickerGuard.cs")));

        var unguarded = new List<string>();
        var guarded = 0;
        foreach (var dir in RepoPaths.AllMauiClientRoots
            .SelectMany(r => new[] { $"{r}/Core", $"{r}/Features", $"{r}/Infrastructure", $"{r}/Services", $"{r}/Sources", $"{r}/Platforms", $"{r}/UI" }))
        {
            var path = Path.Combine(root, dir);
            if (!Directory.Exists(path))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(path, "*.cs", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(root, file);
                if (rel.EndsWith("TickerGuard.cs", StringComparison.Ordinal))
                {
                    continue;
                }

                var lines = File.ReadAllLines(file);
                for (var i = 0; i < lines.Length; i++)
                {
                    if (lines[i].Contains(".Tick +=", StringComparison.Ordinal))
                    {
                        if (lines[i].Contains("TickerGuard.Run", StringComparison.Ordinal))
                        {
                            guarded++;
                        }
                        else
                        {
                            unguarded.Add($"{rel}:{i + 1}");
                        }
                    }

                    // Check Animation.Commit(...) callbacks (excluding non-UI store.Commit()).
                    if (lines[i].Contains(".Commit(", StringComparison.Ordinal)
                        && !lines[i].Contains(".Commit()", StringComparison.Ordinal))
                    {
                        var window = string.Join('\n', lines.Skip(Math.Max(0, i - 15)).Take(20));
                        if (window.Contains("TickerGuard.Run", StringComparison.Ordinal))
                        {
                            guarded++;
                        }
                        else
                        {
                            unguarded.Add($"{rel}:{i + 1} (.Commit)");
                        }
                    }
                }
            }
        }

        Check("ticker guard: every Tick subscription routes through TickerGuard",
            unguarded.Count == 0, string.Join(", ", unguarded));

        // A source lint that matches nothing passes vacuously, which is how the scope lint first
        // shipped broken. The app has eight guarded tickers; the scan must see them.
        Check("ticker guard: the scan actually found the guarded tickers",
            guarded >= 8, $"guarded subscriptions = {guarded}");
    }

    /// <summary>
    /// Postmortem A1 (radar-iterationcount-stow-failfast-2026-10-31): the WinAppSDK 1.7 C#
    /// projection types composition animation <c>IterationCount</c> as INT32 and validates it &gt; 0;
    /// the dev30-era <c>-1</c> wrap idiom THROWS at runtime. A throw inside a composition callback
    /// is not just an error — the abandoned half-built COM object finalizes off-thread, which is
    /// the documented fuel of the 0xC000027B dispatcher fail-fast. So the literal is banned
    /// outright, and the scan proves its own reach by seeing the legal form at least once.
    /// </summary>
    private static void TestNoNegativeCompositionIterationCount()
    {
        var root = FindRepoRoot();
        var violations = new List<string>();
        var seenLegal = 0;
        foreach (var dir in RepoPaths.AllMauiClientRoots
            .SelectMany(r => new[] { $"{r}/Core", $"{r}/Features", $"{r}/Infrastructure", $"{r}/Services", $"{r}/Sources", $"{r}/Platforms", $"{r}/UI" }))
        {
            var path = Path.Combine(root, dir);
            if (!Directory.Exists(path))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(path, "*.cs", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(root, file);
                var lines = File.ReadAllLines(file);
                for (var i = 0; i < lines.Length; i++)
                {
                    if (Regex.IsMatch(lines[i], @"\.IterationCount\s*=\s*(-\d|0)\b"))
                    {
                        violations.Add($"{rel}:{i + 1}");
                    }
                    else if (Regex.IsMatch(lines[i], @"\.IterationCount\s*=\s*int\.MaxValue\b"))
                    {
                        seenLegal++;
                    }
                }
            }
        }

        Check("iteration-count: no negative/zero IterationCount assignment anywhere in app code",
            violations.Count == 0, string.Join(", ", violations));
        Check("iteration-count: the scan sees the legal int.MaxValue form (anti-vacuity)",
            seenLegal >= 1, $"legal assignments seen = {seenLegal}");
    }

    /// <summary>
    /// The feed-hunt diagnostics (dev74-dev80) write project ids, navigation history, scroll offsets
    /// and internal generations into a rolling plaintext log. That is fine in development and must not
    /// ship: every emitter goes through <c>FeedTrace</c>, whose <c>Enabled</c> is on by default under
    /// DEBUG and strictly opt-in (<c>MOSTAQLK_TRACE_FEED=1</c>) otherwise.
    /// <para>
    /// The scan forbids the ungated shortcut - calling <c>InteractionLogger.Mark</c> directly with a
    /// <c>FeedDiag.*</c>/<c>FeedTrace.*</c> checkpoint - because that is precisely how a diagnostic
    /// written for one debugging session reaches a published build. It also pins the switch itself:
    /// the gate must keep its <c>#if DEBUG</c> shape, so flipping the default cannot happen quietly.
    /// </para>
    /// </summary>
    private static void TestFeedDiagnosticsAreGatedOutOfRelease()
    {
        var root = FindRepoRoot();
        var ungated = new List<string>();
        var gatedCallSites = 0;
        var scanned = 0;

        foreach (var dir in RepoPaths.AllMauiClientRoots
            .SelectMany(r => new[] { $"{r}/Core", $"{r}/Features", $"{r}/Infrastructure", $"{r}/Services", $"{r}/Platforms", $"{r}/UI" })
            .Concat(RepoPaths.AllCoreTierRoots))
        {
            var path = Path.Combine(root, dir);
            if (!Directory.Exists(path))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(path, "*.cs", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (rel.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
                    || rel.Contains("/obj/", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                scanned++;
                var lines = File.ReadAllLines(file);
                for (var i = 0; i < lines.Length; i++)
                {
                    // The gate file documents the forbidden pattern verbatim, and doc comments
                    // quote it too - neither is an emission.
                    var trimmed = lines[i].AsSpan().TrimStart();
                    if (trimmed.StartsWith("//") || rel.EndsWith("FeedTrace.cs", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if (Regex.IsMatch(lines[i], @"InteractionLogger\s*\.\s*Mark\s*\(\s*""Feed(Diag|Trace)"))
                    {
                        ungated.Add($"{rel}:{i + 1}");
                    }
                    else if (Regex.IsMatch(lines[i], @"FeedTrace\s*\.\s*(Diag|Log)\s*\("))
                    {
                        gatedCallSites++;
                    }
                }
            }
        }

        Check("feed-diagnostics: no ungated FeedDiag/FeedTrace emission outside FeedTrace",
            ungated.Count == 0, string.Join(", ", ungated));

        // Anti-vacuity: the scan must actually see the gated emitters it is protecting.
        Check("feed-diagnostics: the scan sees the gated FeedTrace emitters (anti-vacuity)",
            gatedCallSites >= 10, $"gated emitter call sites seen = {gatedCallSites}, files scanned = {scanned}");

        var gate = RepoPaths.RuntimePath(root, "Services", "Diagnostics", "FeedTrace.cs");
        var gateText = File.Exists(gate) ? File.ReadAllText(gate) : "";
        Check("feed-diagnostics: FeedTrace keeps its Debug-on / Release-opt-in gate",
            gateText.Contains("#if DEBUG") && gateText.Contains("MOSTAQLK_TRACE_FEED"),
            "the Enabled switch must stay #if DEBUG with a MOSTAQLK_TRACE_FEED opt-in for Release");
    }

    /// <summary>
    /// Postmortem A2, whole surface (dev84): every catch in <c>UI/PlatformComponents/**\*.Windows.cs</c>
    /// must BIND the exception and hand it to a named fault sink within a few lines — the silent
    /// anonymous swallow is what kept the IterationCount crash class invisible for nine days, and
    /// the audit is worthless if a new anonymous catch can land next week. Anti-vacuity: the scan
    /// counts what it inspected and refuses if the count drops below the audited surface.
    /// </summary>
    private static void TestNativeObjectCatchesAreBoundAndLogged()
    {
        var repoRoot = FindRepoRoot();
        string[] scanRoots =
        [
            RepoPaths.MauiSharedPath(repoRoot, "UI", "PlatformComponents"),
            RepoPaths.MobilePath(repoRoot, "Platforms"),
        ];
        var unbound = new List<string>();
        var unlogged = new List<string>();
        var catches = 0;
        var files = 0;
        foreach (var scanRoot in scanRoots)
        {
            if (!Directory.Exists(scanRoot))
            {
                continue;
            }

            var isMobilePlatforms = scanRoot.EndsWith("Platforms", StringComparison.OrdinalIgnoreCase);
            var pattern = isMobilePlatforms ? "*.cs" : "*.Windows.cs";
            foreach (var file in Directory.EnumerateFiles(scanRoot, pattern, SearchOption.AllDirectories))
            {
                files++;
                var rel = Path.GetRelativePath(repoRoot, file).Replace('\\', '/');
                var lines = File.ReadAllLines(file);
                for (var i = 0; i < lines.Length; i++)
                {
                    var m = Regex.Match(lines[i], @"^\s*catch\s*(?:\(\s*(?!\s*\))([^)]*)\))?(?:\s*when\s*\([^)]*\))?\s*{?\s*$");
                    if (!m.Success)
                    {
                        continue;
                    }

                    catches++;
                    var header = m.Groups[1].Value.Trim();
                    var window = string.Join('\n', lines.Skip(i + 1).Take(12));
                    if (header.Equals("OperationCanceledException", StringComparison.Ordinal)
                        && (window.Contains("throw;", StringComparison.Ordinal)
                            || window.Contains("TrySetCanceled", StringComparison.Ordinal)
                            || window.Contains("complete(false)", StringComparison.Ordinal)))
                    {
                        continue;
                    }

                    if (header.Length == 0 || !header.Contains(' '))
                    {
                        unbound.Add($"{rel}:{i + 1}");
                        continue;
                    }

                    var documentedSwallow = window.Contains("swallow-ok:", StringComparison.Ordinal);
                    if (!documentedSwallow
                        && !window.Contains("InteractionLogger.Fault", StringComparison.Ordinal)
                        && !window.Contains("CrashReporter.Report", StringComparison.Ordinal)
                        && !(header.StartsWith("OperationCanceledException", StringComparison.Ordinal)
                            && window.Contains("reschedule = true;", StringComparison.Ordinal)))
                    {
                        unlogged.Add($"{rel}:{i + 1}");
                    }
                }
            }
        }

        Check("native catches: every catch in UI/PlatformComponents + Mobile/Platforms binds its exception",
            unbound.Count == 0, string.Join(", ", unbound));
        Check("native catches: every catch names a fault sink within 12 lines",
            unlogged.Count == 0, string.Join(", ", unlogged));
        // Anti-vacuity floors: the dev84 audit covers 24 catches across 7 files, plus Mobile Platforms.
        Check("native catches: the scan reached the audited surface",
            catches >= 24 && files >= 7, $"catches = {catches}, files = {files}");
    }

    /// <summary>
    /// The one-funnel invariant: a CAUGHT exception reaches Sentry through exactly one seam —
    /// InteractionLogger.Fault's optional observer, wired by CrashReporter.
    /// InteractionLogger itself must NEVER reference the SDK (it is linked into the
    /// headless harnesses); CrashReporter must actually wire the observer and send handled events.
    /// This is the class of bug that hid the IterationCount throw: sinks diverged and no test proved
    /// the wiring existed.
    /// </summary>
    private static void TestCaughtFaultsReachSentryThroughOneFunnel()
    {
        var root = FindRepoRoot();
        var logger = File.ReadAllText(RepoPaths.RuntimePath(root, "Services", "Diagnostics", "InteractionLogger.cs"));
        var reporter = File.ReadAllText(RepoPaths.MauiSharedPath(root, "Services", "Diagnostics", "CrashReporter.cs"));

        Check("funnel: InteractionLogger references no Sentry SDK (harness-linked file)",
            !logger.Contains("SentrySdk", StringComparison.Ordinal) && !logger.Contains("using Sentry", StringComparison.Ordinal));
        Check("funnel: Fault writes the local line before invoking the observer",
            logger.Contains("Write(\"FAULT\", interactionName.Value, variant: null, data, exception);", StringComparison.Ordinal)
            && logger.IndexOf("Write(\"FAULT\"", StringComparison.Ordinal) < logger.IndexOf("observer(interactionName", StringComparison.Ordinal));
        Check("funnel: exactly one observer invocation site per sink (fault and failure)",
            Regex.Matches(logger, "observer\\(interactionName").Count == 1 &&
            Regex.Matches(logger, "observer\\(checkpoint\\.Value, error, data\\);").Count == 1);
        Check("funnel: CrashReporter wires the observer to ReportHandled",
            reporter.Contains("FaultObserver = ReportHandled", StringComparison.Ordinal));
        Check("funnel: CrashReporter wires the failure observer to ReportDomainFailure",
            reporter.Contains("FailureObserver = ReportDomainFailure", StringComparison.Ordinal));
        Check("funnel: the always-on first-chance storm probe is registered",
            reporter.Contains("FirstChanceStormPolicy.NoteThrow", StringComparison.Ordinal));
        Check("funnel: the handled pump flushes after draining (survives a death seconds later)",
            reporter.Contains("SentrySdk.Flush(TimeSpan.FromSeconds(5))", StringComparison.Ordinal));
        Check("funnel: handled forwards go through the SDK's handled:true path",
            reporter.Contains("CaptureException(exception, handled: true", StringComparison.Ordinal));
        Check("funnel: the observer sends off the calling thread (pump, not inline)",
            reporter.Contains("EnqueueHandledSend", StringComparison.Ordinal) && reporter.Contains("DrainHandledSends", StringComparison.Ordinal));
        Check("funnel: same-object dedupe guard exists on both Report and the handled path",
            reporter.Contains("TryMarkExceptionForwarded", StringComparison.Ordinal)
            && reporter.IndexOf("TryMarkExceptionForwarded", StringComparison.Ordinal) < reporter.LastIndexOf("TryMarkExceptionForwarded", StringComparison.Ordinal));
    }

    /// <summary>
    /// Cross-file contract: the post-mortem fault digest parses the interaction log by its EXACT
    /// separators. If <c>Write</c>'s line shape changes and the digest keeps looking for the old
    /// tokens, every future crash event silently says "&lt;no FAULT lines&gt;" — a lint matching
    /// nothing passing vacuously, again. So both sides are pinned to agree.
    /// </summary>
    private static void TestFaultDigestFormatMatchesTheSink()
    {
        var root = FindRepoRoot();
        var logger = File.ReadAllText(RepoPaths.RuntimePath(root, "Services", "Diagnostics", "InteractionLogger.cs"));
        var digest = File.ReadAllText(RepoPaths.FoundationPath(root, "Core", "Diagnostics", "CrashCauseDigest.cs"));

        var tokens = 0;
        if (logger.Contains(".Append(\" | pid=\")", StringComparison.Ordinal))
        {
            tokens++;
        }

        if (logger.Contains(".Append(\" | \").Append(kind)", StringComparison.Ordinal))
        {
            tokens++;
        }

        if (logger.Contains(".Append(\" | \").Append(checkpoint)", StringComparison.Ordinal))
        {
            tokens++;
        }

        if (digest.Contains("Split(\" | \"", StringComparison.Ordinal))
        {
            tokens++;
        }

        if (digest.Contains("\"pid=\"", StringComparison.Ordinal))
        {
            tokens++;
        }

        // The sink stamps local time with an offset; the digest must convert before comparing to UTC.
        Check("digest: sink stamps DateTimeOffset.Now and the digest converts with ToUniversalTime",
            logger.Contains("DateTimeOffset.Now.ToString(\"O\")", StringComparison.Ordinal)
            && digest.Contains("ToUniversalTime()", StringComparison.Ordinal));
        Check("digest: the parser knows at least three of the sink's exact separators",
            tokens >= 3, $"tokens matched = {tokens}");
    }

    /// <summary>
    /// Directories that must stay platform-agnostic: they describe how the app works, not which
    /// sites exist. A source id may only be named by the value object that defines it and by the
    /// module that owns it.
    /// </summary>
    private static readonly string[] SharedCodeDirs =
    [
        .. RepoPaths.AllMauiClientRoots.SelectMany(r => new[] { $"{r}/Core", $"{r}/Services", $"{r}/Features", $"{r}/UI", $"{r}/Platforms", $"{r}/Infrastructure" }),
        "apps/admin/src/MostaqlK.Admin",
        .. RepoPaths.AllCoreTierRoots,
    ];

    /// <summary>
    /// The «المنصات» requirement in enforceable form: shared code must not name a platform, so
    /// adding a third source changes no shared file. <c>SourceId</c> is exempt
    /// because it is where the ids are actually born, and doc comments are exempt because naming a
    /// platform in prose is how the rule gets explained.
    /// </summary>
    private static void TestNoSourceIdStringLiteralsInSharedCode()
    {
        var root = FindRepoRoot();
        var violations = new List<string>();
        var scanned = 0;

        foreach (var dir in SharedCodeDirs)
        {
            var path = Path.Combine(root, dir);
            if (!Directory.Exists(path))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(path, "*.cs", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (rel.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
                    || rel.Contains("/obj/", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                scanned++;

                // Two documented places a site name may legally appear in these directories, each
                // because it is the definition rather than a decision:
                //   Core/Sources/SourceId.cs        - where the ids are born (SourceId.Mostaql/Default)
                //   DesignDataSeeder.cs             - the parity fixture's identity table: every
                //       constant in that class is already named V3Mostaql*/V3Nafezly*, so hiding the
                //       id behind indirection would not remove the coupling, only the honesty.
                // Everything else must ask the registry or the descriptor, so a third source needs no
                // shared edit.
                if (rel.StartsWith($"{RepoPaths.SourcesRoot}/", StringComparison.Ordinal)
                    || rel.Equals($"{RepoPaths.TypesRoot}/Brands/SourceBrands.cs", StringComparison.Ordinal)
                    || rel.EndsWith("Infrastructure/Database/DesignDataSeeder.cs", StringComparison.Ordinal))
                {
                    continue;
                }

                var lines = File.ReadAllLines(file);
                for (var i = 0; i < lines.Length; i++)
                {
                    var trimmed = lines[i].TrimStart();
                    if (trimmed.StartsWith("//", StringComparison.Ordinal)
                        || trimmed.StartsWith("/*", StringComparison.Ordinal)
                        || trimmed.StartsWith("*", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var match = System.Text.RegularExpressions.Regex.Match(
                        lines[i], "\"(mostaql|nafezly)\"", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    if (match.Success)
                    {
                        violations.Add($"{rel}:{i + 1} {match.Value}");
                    }
                }
            }
        }

        Check("shared code names no platform (a new source must need no shared edit)",
            violations.Count == 0, string.Join(" | ", violations));

        // Anti-vacuity, the lesson this suite already records once: a scan that looks at nothing passes.
        Check("shared-code source-id scan covered the tree", scanned >= 150, $"{scanned} files scanned");
    }

    /// <summary>
    /// The brand palette lives in each descriptor's <c>BrandTokenSet</c> and is swept into
    /// DynamicResource keys by <c>BrandPalette</c>; an inline hex in UI/ or Features/ is a second,
    /// un-swept source of truth that silently stops following a source morph or theme flip.
    /// </summary>
    private static void TestNoInlineBrandHexesOutsideTheirOwners()
    {
        var root = FindRepoRoot();
        var lockedHexes = new[]
        {
            "#2563EB", "#60A5FA", "#2386C8", "#5CA8DE", "#1A6DA6", "#EFF6FB", "#FFA200", "#FFB84D",
        };

        // The token table is the designated owner of every brand-family value (it replaced the
        // static accent literals); the sweep-proof is that no consumer holds one.
        const string TokenTableExemption = $"{RepoPaths.MauiSharedRoot}/UI/DesignSystem/Tokens/NeutralTokenSet.cs";

        var violations = new List<string>();
        var files = 0;
        foreach (var dir in RepoPaths.AllMauiClientRoots
            .SelectMany(r => new[] { $"{r}/UI", $"{r}/Features", $"{r}/Infrastructure", $"{r}/Core" })
            .Concat(RepoPaths.AllCoreTierRoots))
        {
            var path = Path.Combine(root, dir);
            if (!Directory.Exists(path))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(path, "*.cs", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (rel.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
                    || rel.Contains("/obj/", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                files++;
                if (rel.Equals(TokenTableExemption, StringComparison.Ordinal)
                    || rel.Equals($"{RepoPaths.SourcesMostaqlRoot}/MostaqlSource.cs", StringComparison.Ordinal)
                    || rel.Equals($"{RepoPaths.SourcesNafezlyRoot}/NafezlySource.cs", StringComparison.Ordinal))
                {
                    continue;
                }

                var lines = File.ReadAllLines(file);
                for (var i = 0; i < lines.Length; i++)
                {
                    var trimmed = lines[i].TrimStart();
                    if (trimmed.StartsWith("//", StringComparison.Ordinal)
                        || trimmed.StartsWith("/*", StringComparison.Ordinal)
                        || trimmed.StartsWith("*", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var hit = lockedHexes.FirstOrDefault(h => lines[i].Contains(h, StringComparison.OrdinalIgnoreCase));
                    if (hit is not null)
                    {
                        violations.Add($"{rel}:{i + 1} {hit}");
                    }
                }
            }
        }

        Check("no inline brand hexes outside their descriptor owners",
            violations.Count == 0, string.Join(" | ", violations));
        // The floor rose with the scan width on purpose: a widened scan that still reports
        // the old minimum would prove nothing about the directories it just added.
        Check("brand hex scan covered UI/, Features/, Infrastructure/ and Core/", files >= 210, $"{files} files scanned");
    }

    private static readonly string[] ColorAttributeNames =
    {
        "TextColor", "BackgroundColor", "Color", "Stroke", "Fill", "Brush", "BorderColor", "PlaceholderColor",
        "OnColor", "ThumbColor", "MinimumTrackColor", "MaximumTrackColor", "ProgressColor",
        "IndicatorColor", "SelectedIndicatorColor", "TitleColor", "CancelButtonColor", "RefreshColor",
        "BarBackgroundColor", "BarTextColor", "UnselectedColor", "SelectedTabColor", "DisabledColor",
        "IconColor", "UnselectedTabColor", "Shell.BackgroundColor", "Shell.ForegroundColor",
        "Shell.TitleColor", "Shell.DisabledColor", "Shell.UnselectedColor",
        "Shell.TabBarBackgroundColor", "Shell.TabBarForegroundColor", "Shell.TabBarTitleColor",
        "Shell.TabBarUnselectedColor",
    };

    /// <summary>
    /// The single color authority is UI/DesignSystem/Tokens/NeutralTokenSet.cs, written into the
    /// root dictionary by ThemeTokens. A color AppThemeBinding reintroduces a second source of truth
    /// (the pre-token drift). Image-source theme swaps remain allowed - tokens are colors only.
    /// </summary>
    private static void TestNoAppThemeBindingInXaml()
    {
        var root = FindRepoRoot();
        var colorBinding = new System.Text.RegularExpressions.Regex(
            "\\b(?:" + string.Join("|", ColorAttributeNames.Select(System.Text.RegularExpressions.Regex.Escape))
            + ")\\s*=\\s*\"\\{AppThemeBinding");
        var violations = new List<string>();
        var files = 0;
        foreach (var file in EnumerateXamlFiles(root))
        {
            files++;
            var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            var inComment = false;
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                var scan = StripXamlComments(lines[i], ref inComment);
                if (colorBinding.IsMatch(scan))
                {
                    violations.Add($"{rel}:{i + 1}");
                }
            }
        }

        Check("no color AppThemeBinding in XAML (tokens are the only theme authority)",
            violations.Count == 0, string.Join(" | ", violations));
        Check("color AppThemeBinding scan covered the XAML tree", files >= 30, $"{files} files scanned");
    }

    /// <summary>
    /// Every color in markup must be a DynamicResource/StaticResource reference. Hex literals and
    /// named colors on color-typed attributes are how the 311 duplicated pairs were written.
    /// </summary>
    private static void TestNoInlineColorLiteralsInXaml()
    {
        var root = FindRepoRoot();
        var pattern = new System.Text.RegularExpressions.Regex(
            "\\b(?:" + string.Join("|", ColorAttributeNames.Select(System.Text.RegularExpressions.Regex.Escape))
            + ")\\s*=\\s*\"([^\"]*)\"");
        var hex = new System.Text.RegularExpressions.Regex("#[0-9A-Fa-f]{3,8}\\b");
        var named = new System.Text.RegularExpressions.Regex(
            "^(White|Black|Gray|Red|Green|Blue|Yellow|Orange|Purple|Magenta|Cyan|Brown|Pink)$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase |
            System.Text.RegularExpressions.RegexOptions.CultureInvariant);

        var violations = new List<string>();
        var files = 0;
        foreach (var file in EnumerateXamlFiles(root))
        {
            files++;
            var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            var inComment = false;
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                var scan = StripXamlComments(lines[i], ref inComment);
                foreach (System.Text.RegularExpressions.Match match in pattern.Matches(scan))
                {
                    var value = match.Groups[1].Value.Trim();
                    if (value.Length == 0
                        || value.Contains("{DynamicResource", StringComparison.Ordinal)
                        || value.Contains("{StaticResource", StringComparison.Ordinal)
                        || value.Contains("{Binding", StringComparison.Ordinal)
                        || value.Contains("{AppThemeBinding", StringComparison.Ordinal)
                        || value.Equals("Transparent", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (hex.IsMatch(value) || named.IsMatch(value))
                    {
                        violations.Add($"{rel}:{i + 1} {match.Groups[0].Value}");
                    }
                }
            }
        }

        Check("no inline color literals on XAML color attributes", violations.Count == 0,
            string.Join(" | ", violations));
        Check("inline color scan covered the XAML tree", files >= 30, $"{files} files scanned");
    }

    /// <summary>
    /// Shared C# may not carry a color literal either. The two documented owners are the token table
    /// itself and the icon-PNG equality keys (hex strings that select a pre-baked PNG, not a paint).
    /// </summary>
    private static void TestNoInlineColorLiteralsInSharedCode()
    {
        var root = FindRepoRoot();
        var allowed = new HashSet<string>(StringComparer.Ordinal)
        {
            $"{RepoPaths.MauiSharedRoot}/UI/DesignSystem/Tokens/NeutralTokenSet.cs",
            $"{RepoPaths.MauiSharedRoot}/UI/PlatformComponents/AppIcon/AppIconGlyphExtensions.cs",
            $"{RepoPaths.SourcesMostaqlRoot}/MostaqlSource.cs",
            $"{RepoPaths.SourcesNafezlyRoot}/NafezlySource.cs",
            $"{RepoPaths.SourcesUpworkRoot}/UpworkSource.cs",
            $"{RepoPaths.SourcesElharefaRoot}/ElharefaSource.cs",
        };
        var hex = new System.Text.RegularExpressions.Regex("#[0-9A-Fa-f]{3,8}\\b");
        var violations = new List<string>();
        var files = 0;
        foreach (var dir in RepoPaths.AllMauiClientRoots
            .SelectMany(r => new[] { $"{r}/UI", $"{r}/Features", $"{r}/Platforms", $"{r}/Core", $"{r}/Services", $"{r}/Infrastructure" })
            .Concat(RepoPaths.AllCoreTierRoots))
        {
            var path = Path.Combine(root, dir);
            if (!Directory.Exists(path))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(path, "*.cs", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (rel.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
                    || rel.Contains("/obj/", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                files++;
                if (allowed.Contains(rel))
                {
                    continue;
                }

                var lines = File.ReadAllLines(file);
                for (var i = 0; i < lines.Length; i++)
                {
                    var trimmed = lines[i].TrimStart();
                    if (trimmed.StartsWith("//", StringComparison.Ordinal)
                        || trimmed.StartsWith("/*", StringComparison.Ordinal)
                        || trimmed.StartsWith("*", StringComparison.Ordinal)
                        || trimmed.Contains("// color-token-exception:", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var code = lines[i].Split("//", 2)[0];
                    if (hex.IsMatch(code))
                    {
                        violations.Add($"{rel}:{i + 1}");
                    }
                }
            }
        }

        Check("no inline color literals in shared C#", violations.Count == 0,
            string.Join(" | ", violations));
        Check("inline color C# scan covered UI/Features/Platforms/Core/Services/Infrastructure",
            files >= 280, $"{files} files scanned");
    }

    /// <summary>
    /// The MAUI template palette and the old Mostaql colours were retired into tokens; any surviving
    /// reference would resolve at runtime against a key that no longer exists.
    /// </summary>
    private static void TestRetiredLegacyKeysAreGone()
    {
        var root = FindRepoRoot();
        var retired = new[]
        {
            "Primary", "PrimaryDark", "PrimaryDarkText", "Secondary", "SecondaryDarkText", "Tertiary",
            "White", "Black", "Magenta", "MidnightBlue", "OffBlack",
            "Gray100", "Gray200", "Gray300", "Gray400", "Gray500", "Gray600", "Gray900", "Gray950",
            "AccentPrimary", "AccentPrimaryDark", "AccentPositive", "AccentPositiveDark",
            "AppBackgroundLight", "AppBackgroundDark", "AppSurfaceLight", "AppSurfaceDark",
            "ReadBorderLight", "ReadBorderDark",
            "PrimaryBrush", "SecondaryBrush", "TertiaryBrush", "WhiteBrush", "BlackBrush",
            "Gray100Brush", "Gray200Brush", "Gray300Brush", "Gray400Brush", "Gray500Brush",
            "Gray600Brush", "Gray900Brush", "Gray950Brush", "AccentPrimaryBrush", "AccentPositiveBrush",
            "AppBackgroundBrush", "AppSurfaceBrush", "ReadBorderBrush",
        };
        var retiredSet = new HashSet<string>(retired, StringComparer.Ordinal);
        var resourceRef = new System.Text.RegularExpressions.Regex(
            "\\{(?:StaticResource|DynamicResource)\\s+([A-Za-z0-9_.]+)\\}");
        var violations = new List<string>();
        var files = 0;
        foreach (var file in EnumerateXamlFiles(root))
        {
            files++;
            var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            var inComment = false;
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                var scan = StripXamlComments(lines[i], ref inComment);
                foreach (System.Text.RegularExpressions.Match match in resourceRef.Matches(scan))
                {
                    if (retiredSet.Contains(match.Groups[1].Value))
                    {
                        violations.Add($"{rel}:{i + 1} {match.Groups[1].Value}");
                    }
                }
            }
        }

        Check("retired palette keys are gone from XAML", violations.Count == 0,
            string.Join(" | ", violations));
        Check("retired-key scan covered the XAML tree", files >= 30, $"{files} files scanned");
    }

    /// <summary>
    /// Every DynamicResource key used in markup must be a token, a bridge-written brush twin, or one
    /// of BrandPalette's five keys. A typo otherwise renders as "the default property value", which
    /// is invisible in a build and only shows up as a wrong pixel.
    /// </summary>
    private static void TestDynamicResourceKeysResolveToTokens()
    {
        var root = FindRepoRoot();
        var tokenFile = RepoPaths.MauiSharedPath(root, "UI", "DesignSystem", "Tokens", "NeutralTokenSet.cs");
        var source = File.ReadAllText(tokenFile);
        var tokens = new HashSet<string>(
            System.Text.RegularExpressions.Regex.Matches(source, "new\\(\"([A-Za-z0-9]+)\"")
                .Cast<System.Text.RegularExpressions.Match>()
                .Select(match => match.Groups[1].Value),
            StringComparer.Ordinal);
        var brushBlock = System.Text.RegularExpressions.Regex.Match(
            source, "BrushTokens = new HashSet<string>\\(StringComparer\\.Ordinal\\)\\s*\\{(.*?)\\};",
            System.Text.RegularExpressions.RegexOptions.Singleline).Groups[1].Value;
        var brushTokens = System.Text.RegularExpressions.Regex.Matches(brushBlock, "\"([A-Za-z0-9]+)\"")
            .Cast<System.Text.RegularExpressions.Match>()
            .Select(match => match.Groups[1].Value);

        var valid = new HashSet<string>(tokens, StringComparer.Ordinal)
        {
            "Brand", "BrandInk", "BrandSoft", "OnBrand", "BrandLink",
        };
        foreach (var brush in brushTokens)
        {
            valid.Add(brush + "Brush");
        }

        var dynamicRef = new System.Text.RegularExpressions.Regex(
            "\\{DynamicResource\\s+([A-Za-z0-9_.]+)\\}");
        var violations = new List<string>();
        var references = 0;
        foreach (var file in EnumerateXamlFiles(root))
        {
            var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            var inComment = false;
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                var scan = StripXamlComments(lines[i], ref inComment);
                foreach (System.Text.RegularExpressions.Match match in dynamicRef.Matches(scan))
                {
                    references++;
                    var key = match.Groups[1].Value;
                    if (!valid.Contains(key))
                    {
                        violations.Add($"{rel}:{i + 1} {key}");
                    }
                }
            }
        }

        Check("every DynamicResource key resolves to a token, brush twin or brand key",
            violations.Count == 0, string.Join(" | ", violations));
        Check("DynamicResource key scan was not vacuous", references >= 60,
            $"{references} references scanned over {tokens.Count} tokens");
    }

    /// <summary>
    /// The token table is the single color authority, so its shape is pinned: unique names, valid
    /// hex values, and every declared brush twin backed by a real token.
    /// </summary>
    private static void TestTokenTableIsComplete()
    {
        var root = FindRepoRoot();
        var source = File.ReadAllText(
            RepoPaths.MauiSharedPath(root, "UI", "DesignSystem", "Tokens", "NeutralTokenSet.cs"));
        var entries = System.Text.RegularExpressions.Regex.Matches(
            source, "new\\(\"([A-Za-z0-9]+)\",\\s*\"(#[0-9A-Fa-f]{6,8})\",\\s*\"(#[0-9A-Fa-f]{6,8})\"\\)");
        var names = new List<string>();
        var badValues = new List<string>();
        foreach (System.Text.RegularExpressions.Match match in entries)
        {
            names.Add(match.Groups[1].Value);
            if (!match.Groups[2].Value.StartsWith('#') || !match.Groups[3].Value.StartsWith('#'))
            {
                badValues.Add(match.Groups[1].Value);
            }
        }

        var duplicates = names.GroupBy(name => name, StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToList();
        var brushBlock = System.Text.RegularExpressions.Regex.Match(
            source, "BrushTokens = new HashSet<string>\\(StringComparer\\.Ordinal\\)\\s*\\{(.*?)\\};",
            System.Text.RegularExpressions.RegexOptions.Singleline).Groups[1].Value;
        var brushTokens = System.Text.RegularExpressions.Regex.Matches(brushBlock, "\"([A-Za-z0-9]+)\"")
            .Cast<System.Text.RegularExpressions.Match>()
            .Select(match => match.Groups[1].Value)
            .ToList();
        var orphanBrushes = brushTokens.Where(brush => !names.Contains(brush)).ToList();

        Check("token table names are unique", duplicates.Count == 0, string.Join(",", duplicates));
        Check("token values parse as hex", badValues.Count == 0, string.Join(",", badValues));
        Check("brush twins reference real tokens", orphanBrushes.Count == 0, string.Join(",", orphanBrushes));
        Check("token table covers the palette", entries.Count >= 100, $"{entries.Count} tokens");
    }

    private static IEnumerable<string> EnumerateXamlFiles(string root)
    {
        var skipped = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "bin", "obj", ".git", "scratch", "tools", "docs", "design",
        };
        foreach (var file in Directory.EnumerateFiles(root, "*.xaml", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (rel.Split('/').Any(segment => skipped.Contains(segment)))
            {
                continue;
            }

            yield return file;
        }
    }

    private static string StripXamlComments(string line, ref bool inComment)
    {
        var builder = new StringBuilder(line.Length);
        var index = 0;
        while (index < line.Length)
        {
            if (inComment)
            {
                var end = line.IndexOf("-->", index, StringComparison.Ordinal);
                if (end < 0)
                {
                    return builder.ToString();
                }

                inComment = false;
                index = end + 3;
                continue;
            }

            var start = line.IndexOf("<!--", index, StringComparison.Ordinal);
            if (start < 0)
            {
                builder.Append(line, index, line.Length - index);
                break;
            }

            builder.Append(line, index, start - index);
            inComment = true;
            index = start + 4;
        }

        return builder.ToString();
    }

    /// <summary>
    /// The seam both notification backends share, proven in text space: one visual in, one markup
    /// out, whichever API ends up rendering the toast. The URI cases are pinned because the senders
    /// used to splice <c>file:///{path}</c> raw, which loses the image for a path containing a space
    /// or a '#'.
    /// </summary>
    private static void TestToastBrandingXmlShape()
    {
        var logo = ToastBranding.ToFileUri(FilePathBrand.From(PlainString.From(@"C:\brand\logo.png")));
        var hero = ToastBranding.ToFileUri(FilePathBrand.From(PlainString.From(@"C:\brand\hero band.png")));

        Check("toast uri: file scheme for a local path",
            logo is not null && logo.Value.Value.StartsWith("file:///", StringComparison.OrdinalIgnoreCase), logo?.Value ?? "(null)");
        Check("toast uri: space percent-encoded",
            hero is not null && hero.Value.Value.Contains("%20", StringComparison.Ordinal), hero?.Value ?? "(null)");

        var hash = ToastBranding.ToFileUri(FilePathBrand.From(PlainString.From(@"F:\Projects\C#\MostaqlK\bin\logo.png")));
        Check("toast uri: '#' encoded (a dev path used to swallow the logo image)",
            hash is not null && hash.Value.Value.Contains("%23", StringComparison.Ordinal)
                && !hash.Value.Value.Contains("C#", StringComparison.Ordinal), hash?.Value ?? "(null)");
        Check("toast uri: an existing URI passes through",
            ToastBranding.ToFileUri(FilePathBrand.From(PlainString.From("https://example.com/a.png")))?.Value == "https://example.com/a.png");

        var visual = new ToastBrandVisual(logo, hero, PlainBool.True);

        // The classic WinRT payload: single quotes, an app logo already in place.
        var winrt = "<toast lang='ar-SA' launch='projectId=1&amp;sourceId=x'><visual lang='ar-SA'>"
            + "<binding template='ToastGeneric'>"
            + "<image placement='appLogoOverride' src='file:///C:/old/logo.png' />"
            + "<text>title</text><text>desc</text></binding></visual>"
            + "<actions><action content='open' arguments='openUrl=y' /></actions></toast>";

        // The Windows App SDK payload: double quotes, builder-emitted image, protocol activation.
        var appSdk = "<toast launch='projectId=1' activationType='protocol'><visual>"
            + "<binding template=\"ToastGeneric\">"
            + "<image placement=\"appLogoOverride\" src=\"file:///C:/old/logo.png\"/>"
            + "<text>title</text><text>desc</text></binding></visual></toast>";

        var brandedWinrt = ToastBranding.ApplyToBindingXml(PlainString.From(winrt), visual).Value;
        var brandedAppSdk = ToastBranding.ApplyToBindingXml(PlainString.From(appSdk), visual).Value;

        Check("toast xml: exactly one hero image",
            CountOccurrences(brandedWinrt, "<image placement='hero'") == 1, brandedWinrt);
        Check("toast xml: the old logo is replaced, never duplicated",
            CountOccurrences(brandedWinrt, "appLogoOverride") == 1
                && !brandedWinrt.Contains("C:/old/logo", StringComparison.Ordinal), brandedWinrt);
        Check("toast xml: circular crop carried through",
            brandedWinrt.Contains("hint-crop='circle'", StringComparison.Ordinal), brandedWinrt);
        Check("toast xml: text, actions and arguments survive untouched",
            brandedWinrt.Contains("<text>title</text>", StringComparison.Ordinal)
                && brandedWinrt.Contains("<text>desc</text>", StringComparison.Ordinal)
                && brandedWinrt.Contains("<actions>", StringComparison.Ordinal)
                && brandedWinrt.Contains("sourceId=x", StringComparison.Ordinal), brandedWinrt);
        Check("toast xml: images precede the text so the shell treats them as chrome",
            brandedWinrt.IndexOf("placement='hero'", StringComparison.Ordinal)
                < brandedWinrt.IndexOf("<text>", StringComparison.Ordinal), brandedWinrt);
        Check("toast xml: applying the same visual twice changes nothing",
            ToastBranding.ApplyToBindingXml(PlainString.From(brandedWinrt), visual).Value == brandedWinrt,
            "AGAIN: " + ToastBranding.ApplyToBindingXml(PlainString.From(brandedWinrt), visual).Value);
        Check("toast xml: both backends arrive at identical image markup",
            ToastImageMarkup(brandedWinrt) == ToastImageMarkup(brandedAppSdk),
            ToastImageMarkup(brandedWinrt) + " VS " + ToastImageMarkup(brandedAppSdk));

        var neutral = ToastBranding.ApplyToBindingXml(PlainString.From(winrt), ToastBrandVisual.Neutral(logo)).Value;
        Check("toast xml: neutral chrome keeps a logo and drops the hero",
            !neutral.Contains("placement='hero'", StringComparison.Ordinal)
                && neutral.Contains("appLogoOverride", StringComparison.Ordinal), neutral);
        Check("toast xml: a payload with no binding comes back exactly as it arrived",
            ToastBranding.ApplyToBindingXml(PlainString.From("<toast></toast>"), visual).Value == "<toast></toast>");
        Check("toast xml: an empty visual contributes no elements",
            ToastBranding.ImageElementsXml(new ToastBrandVisual(null, null, PlainBool.False)).Value.Length == 0);
        Check("toast xml: scraped text is escaped",
            ToastBranding.EscapeXmlText(PlainString.From("a<b>&c")).Value == "a&lt;b&gt;&amp;c", ToastBranding.EscapeXmlText(PlainString.From("a<b>&c")).Value);
    }

    private static int CountOccurrences(string haystack, string needle)
    {
        var count = 0;
        for (var i = haystack.IndexOf(needle, StringComparison.Ordinal);
             i >= 0;
             i = haystack.IndexOf(needle, i + 1, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    /// <summary>
    /// The image elements a branded binding carries, whitespace-stripped and quote-normalized, so a
    /// difference between the two backends can only be a real visual difference, not a quoting habit.
    /// </summary>
    private static string ToastImageMarkup(string xml)
    {
        var start = xml.IndexOf("<image", StringComparison.Ordinal);
        var end = xml.IndexOf("<text", StringComparison.Ordinal);
        if (start < 0 || end < start)
        {
            return string.Empty;
        }

        var span = xml[start..end];
        var compact = new string(span.Where(c => !char.IsWhiteSpace(c)).ToArray());
        return compact.Replace("\\\"", "'").Replace('"', '\'');
    }

    /// <summary>
    /// The PNG a source's brand colors turn into, verified as a real image file rather than as
    /// plausible bytes: chunk structure with CRCs, IHDR dimensions, and pixel values read back out of
    /// the stored deflate blocks. Colors come from the real descriptor, so this also proves the
    /// palette reaches the toast unchanged.
    /// </summary>
    private static void TestBrandImageEncoderPng()
    {
        var brand = MostaqlSource.Instance.Brands;
        Check("png: descriptor palette hex parses", BrandImageEncoder.TryParseColorHex(brand.BrandInk, out _).Value, brand.BrandInk.Primitive.Value);
        Check("png: descriptor palette hex parses", BrandImageEncoder.TryParseColorHex(brand.Brand, out _).Value, brand.Brand.Primitive.Value);
        BrandImageEncoder.TryParseColorHex(brand.BrandInk, out var from);
        BrandImageEncoder.TryParseColorHex(brand.Brand, out var to);

        const int Width = 48;
        const int Height = 12;
        var png = RampPng(from, to, Width, Height);

        Check("png: signature present",
            png.Length > 32 && png[0] == 0x89 && png[1] == 0x50 && png[2] == 0x4E && png[3] == 0x47,
            $"{png.Length} bytes");

        // A flat ramp must compress hard, or the cached hero is hundreds of KB of noise on disk. This
        // is the assertion that would have caught the stored-blocks version at 240 KB per image.
        Check("png: a smooth ramp compresses far below its raw scanline size",
            png.Length < (Width * Height * 4) / 8,
            $"{png.Length} bytes vs {(Width * Height * 4)} raw");

        var chunks = ReadPngChunks(png, out var crcsValid);
        Check("png: IHDR, IDAT, IEND in order with every CRC valid",
            crcsValid && string.Join(",", chunks.Select(c => c.Type)) == "IHDR,IDAT,IEND",
            string.Join(",", chunks.Select(c => c.Type ?? "(broken)")));

        var ihdr = chunks.First(c => c.Type == "IHDR").Data;
        Check("png: IHDR carries the requested size, RGBA, 8-bit, not interlaced",
            ReadInt32(ihdr, 0) == Width && ReadInt32(ihdr, 4) == Height
                && ihdr[8] == 8 && ihdr[9] == 6 && ihdr[12] == 0,
            string.Join(",", ihdr));

        var idat = chunks.First(c => c.Type == "IDAT").Data;
        var raw = InflateZlib(idat, out var inflateOk);
        Check("png: the stream inflates to exactly the expected scanlines",
            inflateOk && raw.Length == Height * (1 + (Width * 4)), $"{raw.Length} bytes");

        Check("png: every scanline begins with filter byte 0",
            Enumerable.Range(0, Height).All(y => raw[y * (1 + (Width * 4))] == 0));

        var top = 1 + ((Width / 2) * 4);
        var bottom = ((Height - 1) * (1 + (Width * 4))) + 1 + ((Width / 2) * 4);
        Check("png: the top row is the palette's deep tone, opaque",
            raw[top] == from.R && raw[top + 1] == from.G && raw[top + 2] == from.B && raw[top + 3] == 255,
            $"got {raw[top]},{raw[top + 1]},{raw[top + 2]}");
        Check("png: the bottom row is the source's brand color",
            raw[bottom] == to.R && raw[bottom + 1] == to.G && raw[bottom + 2] == to.B && raw[bottom + 3] == 255,
            $"got {raw[bottom]},{raw[bottom + 1]},{raw[bottom + 2]}");
        // A ramp, not a step: the reason the first on-screen hero looked like a flag was hard edges
        // between stacked bands, so smoothness is now part of the contract.
        var midRow = Height / 2;
        var mid = (midRow * (1 + (Width * 4))) + 1 + ((Width / 2) * 4);
        var expectedMid = (byte)((from.R + to.R) / 2);
        Check("png: the middle row interpolates between the two tones",
            Math.Abs(raw[mid] - expectedMid) <= 2, $"got {raw[mid]} expected ~{expectedMid}");

        Check("png: degenerate input yields no bytes instead of throwing",
            !PositiveInt.TryFrom(PlainInt.From(0), out _)
                && BrandImageEncoder.EncodeRgba(PositiveInt.From(PlainInt.From(99999)), PositiveInt.From(PlainInt.From(10)), []).Length == 0
                && BrandImageEncoder.EncodeRgba(PositiveInt.From(PlainInt.From(4)), PositiveInt.From(PlainInt.From(4)), new byte[3]).Length == 0);

        Check("png: ARGB palette tokens parse with alpha dropped (BrandSoftDark is stored that way)",
            BrandImageEncoder.TryParseColorHex(brand.BrandSoftDark, out var softArgb).Value
                && BrandImageEncoder.TryParseColorHex(PlainString.From("#5CA8DE"), out var sameWithoutAlpha).Value
                && softArgb == sameWithoutAlpha,
            brand.BrandSoftDark.Primitive.Value);

        Check("png: a malformed hex is refused", !BrandImageEncoder.TryParseColorHex(PlainString.From("#zzzzzz"), out _).Value);
        Check("png: the 3-digit shorthand expands",
            BrandImageEncoder.TryParseColorHex(PlainString.From("#abc"), out var shorthand).Value
                && shorthand == new BrandImageEncoder.Rgb(0xAA, 0xBB, 0xCC), shorthand.ToString());
    }

    /// <summary>
    /// The URI the shell has to resolve. A relative cache directory produced
    /// <c>file:///scratch/toastlab/hero.png</c>, which resolves to nothing, and the whole brand band
    /// vanished with no error anywhere — so "always absolute" is now asserted rather than assumed.
    /// </summary>
    private static void TestToastFileUriIsAlwaysAbsolute()
    {
        var relative = ToastBranding.ToFileUri(FilePathBrand.From(PlainString.From(Path.Combine("scratch", "hero.png"))));
        Check("uri: a relative path is made absolute",
            relative is not null
                && relative.Value.Value.StartsWith("file:///", StringComparison.Ordinal)
                && Path.IsPathRooted(relative.Value.Value["file:///".Length..].Replace('/', Path.DirectorySeparatorChar)),
            relative?.Value ?? "null");

        Check("uri: '#' is escaped, not read as a fragment delimiter",
            ToastBranding.ToFileUri(FilePathBrand.From(PlainString.From(Path.Combine(Path.GetTempPath(), "a#b", "hero.png")))) is { } hashed && !hashed.Value.Contains('#'),
            ToastBranding.ToFileUri(FilePathBrand.From(PlainString.From(Path.Combine(Path.GetTempPath(), "a#b", "hero.png"))))?.Value ?? "null");

        Check("uri: an absolute path keeps its drive letter and gains slashes",
            ToastBranding.ToFileUri(FilePathBrand.From(PlainString.From(@"C:\temp\hero.png")))?.Value == "file:///C:/temp/hero.png",
            ToastBranding.ToFileUri(FilePathBrand.From(PlainString.From(@"C:\temp\hero.png")))?.Value ?? "null");

        Check("uri: a scheme that is already one is passed through untouched",
            ToastBranding.ToFileUri(FilePathBrand.From(PlainString.From("ms-appx:///Assets/logo.png")))?.Value == "ms-appx:///Assets/logo.png");

        Check("uri: empty input yields no URI rather than an unresolvable one",
            ToastBranding.ToFileUri(null) is null);
    }

    /// <summary>
    /// The writer and the reader have to agree with the real PNG format, not with each other: the
    /// round-trip is checked against a shipped asset that uses filter types the writer never emits.
    /// </summary>
    private static void TestBrandImageDecoderRoundTrip()
    {
        var brands = MostaqlSource.Instance.Brands;
        BrandImageEncoder.TryParseColorHex(brands.BrandInk, out var from);
        BrandImageEncoder.TryParseColorHex(brands.Brand, out var to);
        var png = RampPng(from, to, 24, 8);

        var raster = BrandImageDecoder.TryDecode(png);
        Check("decode: our own writer's output reads back at the right size",
            raster is { Width: { Value: 24 }, Height: { Value: 8 } }, raster is null ? "null" : $"{raster.Width}x{raster.Height}");
        if (raster is not null)
        {
            raster.Pixel(NonNegativeInt.From(PlainInt.From(3)), NonNegativeInt.From(PlainInt.From(0)), out var r, out var g, out var b, out var a);
            Check("decode: the first row is the ramp's top color, opaque",
                r == from.R && g == from.G && b == from.B && a == 255, $"{r},{g},{b},{a}");
            raster.Pixel(NonNegativeInt.From(PlainInt.From(3)), NonNegativeInt.From(PlainInt.From(7)), out r, out g, out b, out a);
            Check("decode: the last row is the ramp's bottom color",
                r == to.R && g == to.G && b == to.B && a == 255, $"{r},{g},{b},{a}");
        }

        var truncated = new byte[png.Length - 20];
        Array.Copy(png, truncated, truncated.Length);
        Check("decode: a truncated file is refused rather than half-read", BrandImageDecoder.TryDecode(truncated) is null);
        Check("decode: bytes that are not a PNG are refused",
            BrandImageDecoder.TryDecode([.. Enumerable.Repeat<byte>(7, 64)]) is null);

        var logo = RepoPaths.MauiSharedPath(FindRepoRoot(), "Resources", "Images", "logo.png");
        var shipped = File.Exists(logo) ? BrandImageDecoder.TryDecode(File.ReadAllBytes(logo)) : null;
        Check("decode: the app's real shipped logo decodes, transparency and all",
            shipped is { Width: { Value: > 0 }, Height: { Value: > 0 } } && HasTransparentAndOpaque(shipped),
            shipped is null ? "null" : $"{shipped.Width}x{shipped.Height}");
    }

    /// <summary>
    /// The badge is composed pixel by pixel, so the composition is asserted pixel by pixel — including
    /// the two failures a screenshot taught us about: a square box pasted behind the app's mark, and
    /// the mark colliding with the platform glyph.
    /// </summary>
    private static void TestBrandBadgeComposition()
    {
        const int Size = 96;
        var black = new BrandImageEncoder.Rgb(0, 0, 0);
        var white = new BrandImageEncoder.Rgb(255, 255, 255);
        var glyph = SolidRaster(40, 40, 255, 255, 255, 255);

        var plain = BrandBadge.TryBuild(new BrandBadgeArt(black, white, glyph, null), PositiveInt.From(PlainInt.From(Size)));
        Check("badge: builds an opaque canvas of the requested size",
            plain is not null && plain.Length == Size * Size * 4, plain?.Length.ToString() ?? "null");
        if (plain is null)
        {
            return;
        }

        // The plate is a full-bleed rounded square: the corners are cut, the edges are not, and the
        // app's mark has somewhere to sit that is still on the brand color.
        Check("badge: the plate is a rounded square — corners cut, edges kept",
            AlphaAt(plain, Size, Size / 2, Size / 2) == 255
                && AlphaAt(plain, Size, Size / 2, 1) == 255
                && AlphaAt(plain, Size, 1, 1) == 0,
            $"centre {AlphaAt(plain, Size, Size / 2, Size / 2)} edge {AlphaAt(plain, Size, Size / 2, 1)} corner {AlphaAt(plain, Size, 1, 1)}");

        var center = PixelAt(plain, Size, Size / 2, Size / 2);
        Check("badge: the platform glyph sits at the centre of the plate",
            center == (255, 255, 255), $"{center}");

        var topEdge = PixelAt(plain, Size, Size / 2, 3);
        Check("badge: the plate is the brand ramp, dark at the top",
            topEdge.Item1 < 12, $"{topEdge}");

        // The tile's own transparent padding is trimmed before scaling, so the ratio means the size of
        // the artwork: 80% of the plate, which is what the reference measured.
        var glyphPx = (int)Math.Round(Size * BrandBadge.GlyphRatio.Value);
        var glyphEdge = (Size - glyphPx) / 2;
        Check("badge: the glyph is trimmed to its artwork and fills the plate",
            PixelAt(plain, Size, glyphEdge + 2, Size / 2) == (255, 255, 255)
                && PixelAt(plain, Size, glyphEdge - 2, Size / 2) != (255, 255, 255),
            $"glyph {glyphPx}px from x={glyphEdge}");

        Check("badge: padding inside a tile is trimmed rather than scaled with it",
            BrandBadge.TrimToContent(SolidFramedRaster(40, 20)).Width.Value == 20,
            "a 40px raster with 10px of empty margin on each side should trim to 20");

        var mark = SolidRaster(40, 40, 220, 30, 30, 255);
        var composed = BrandBadge.TryBuild(new BrandBadgeArt(black, white, glyph, mark), PositiveInt.From(PlainInt.From(Size)));
        if (composed is null)
        {
            Check("badge: composition with a corner mark succeeds", false, "null");
            return;
        }

        // Same arithmetic as the compositor, so the ratios are pinned rather than re-asserted loosely.
        var markPx = (int)Math.Round(Size * BrandBadge.MarkRatio.Value);
        var innerRadius = markPx / 2d;
        var markCenter = (int)Math.Round(Size - (Size * BrandBadge.MarkMarginRatio.Value) - innerRadius);

        Check("badge: the app's own mark sits in the bottom-right corner",
            PixelAt(composed, Size, markCenter, markCenter) == (220, 30, 30),
            $"{PixelAt(composed, Size, markCenter, markCenter)} at ({markCenter},{markCenter}), mark {markPx}px");

        // The one size rule the composition has to keep: the platform's glyph stays the subject and
        // the app's mark stays secondary. How much smaller is a look, and the look is the owner's call.
        Check("badge: the mark stays secondary to the platform glyph",
            markPx < glyphPx / 2, $"mark {markPx} vs glyph {glyphPx}");

        // One pixel outside the mark's disc: it must still be plate, because nothing is knocked out of
        // the plate any more — the mark has no border in either shell theme.
        var justOutside = markCenter - (int)innerRadius - 1;

        Check("badge: the mark is borderless — the plate keeps its own pixels right up to it",
            AlphaAt(composed, Size, justOutside, markCenter) == 255
                && PixelAt(composed, Size, justOutside, markCenter) == PixelAt(plain, Size, justOutside, markCenter),
            $"{PixelAt(composed, Size, justOutside, markCenter)} vs {PixelAt(plain, Size, justOutside, markCenter)}");

        Check("badge: the mark is inset from the bounds, not clipped by them",
            PixelAt(composed, Size, Size - 2, markCenter) == PixelAt(plain, Size, Size - 2, markCenter)
                && AlphaAt(composed, Size, Size - 2, markCenter) == 255,
            $"{PixelAt(composed, Size, Size - 2, markCenter)} vs {PixelAt(plain, Size, Size - 2, markCenter)}");

        // The first implementation painted the mark's bounding box, so its square corner covered plate
        // pixels it should never have touched.
        var boxCorner = PixelAt(composed, Size, Size - 3, Size - 3);
        var groundCorner = PixelAt(plain, Size, Size - 3, Size - 3);
        Check("badge: nothing is painted outside the mark's circle",
            boxCorner == groundCorner, $"mark={boxCorner} ground={groundCorner}");

        Check("badge: a degenerate size yields no canvas instead of a huge allocation",
            BrandBadge.TryBuild(new BrandBadgeArt(black, white, glyph, null), PositiveInt.From(PlainInt.From(4))) is null
                && BrandBadge.TryBuild(new BrandBadgeArt(black, white, glyph, null), PositiveInt.From(PlainInt.From(4096))) is null);
    }

    /// <summary>
    /// The orchestrator's promises: which file is produced, that a second send reuses it, and that
    /// every missing input degrades to today's chrome instead of losing the notification.
    /// </summary>
    private static void TestToastAssetsBrandArt()
    {
        var descriptor = MostaqlSource.Instance;
        var temp = Path.Combine(Path.GetTempPath(), "mostaqlk-toast-art-" + Guid.NewGuid().ToString("N"));
        var cache = Path.Combine(temp, "cache");
        var contentRoot = Path.Combine(temp, "content-root");
        Directory.CreateDirectory(cache);
        Directory.CreateDirectory(contentRoot);

        var cacheDirBrand = FilePathBrand.From(PlainString.From(cache));
        var contentRootBrand = FilePathBrand.From(PlainString.From(contentRoot));
        var baseLogoBrand = NonEmptyString.From(PlainString.From("file:///base/logo.png"));

        try
        {
            File.WriteAllBytes(
                Path.Combine(contentRoot, $"{descriptor.RailIconImageName}.scale-200.png"),
                BrandImageEncoder.EncodeRgba(PositiveInt.From(PlainInt.From(64)), PositiveInt.From(PlainInt.From(64)), SolidRaster(64, 64, 255, 255, 255, 255).Rgba));

            // The band is authored artwork read from the content root, exactly where the build leaves
            // it for a running app — so the fixture puts it there.
            var bannerDir = Path.Combine(contentRoot, "Resources", "Images");
            Directory.CreateDirectory(bannerDir);
            var bannerPath = Path.Combine(bannerDir, $"{descriptor.ToastBannerImageName}.png");
            File.WriteAllBytes(bannerPath, RampPng(
                new BrandImageEncoder.Rgb(10, 20, 30), new BrandImageEncoder.Rgb(200, 100, 50), 20, 10));

            var logoPath = Path.Combine(temp, "logo.png");
            File.WriteAllBytes(logoPath, File.ReadAllBytes(RepoPaths.MauiSharedPath(FindRepoRoot(), "Resources", "Images", "logo.png")));
            var logoPathBrand = FilePathBrand.From(PlainString.From(logoPath));

            var visual = ToastAssets.For(descriptor, cacheDirBrand, baseLogoBrand, contentRootBrand, logoPathBrand);
            Check("assets: a source with brand data gets its band and a composed badge",
                visual.HeroFileUri is not null && visual.LogoFileUri is not null && visual.LogoFileUri.Value.Value.Contains("badge_"),
                $"{visual.HeroFileUri} / {visual.LogoFileUri}");
            Check("assets: the band is the module's own authored file, not something we generated",
                visual.HeroFileUri!.Value.Value.Contains("banner_") && visual.HeroFileUri.Value.Value.EndsWith(".png", StringComparison.Ordinal),
                visual.HeroFileUri?.Value);
            Check("assets: our own art is not circle-cropped (the badge draws its plate, and the mark hangs off the edge)",
                !visual.CircleLogo.Value, "hint-crop would slice the app's mark off");
            Check("assets: both URIs are absolute and therefore resolvable by the shell",
                IsAbsoluteFileUri(visual.HeroFileUri?.Value) && IsAbsoluteFileUri(visual.LogoFileUri?.Value),
                $"{visual.HeroFileUri}");

            Check("assets: nothing is generated into the cache except the badge",
                Directory.GetFiles(cache, "hero_*.png").Length == 0, "a generated band file exists");
            var badges = Directory.GetFiles(cache, "badge_*.png");
            Check("assets: exactly one badge on disk, non-empty",
                badges.Length == 1 && new FileInfo(badges[0]).Length > 0, $"{badges.Length} badges");
            Check("assets: no temp file is left behind by the atomic write",
                Directory.GetFiles(cache, "*.tmp").Length == 0);

            var before = File.GetLastWriteTimeUtc(badges[0]);
            var repeated = ToastAssets.For(descriptor, cacheDirBrand, baseLogoBrand, contentRootBrand, logoPathBrand);
            Check("assets: a second send reuses the cached badge and names the same file",
                File.GetLastWriteTimeUtc(badges[0]) == before && repeated.LogoFileUri == visual.LogoFileUri);

            // The cache key has to change when the COMPOSITION changes, not only when the inputs do:
            // a build that moved the mark would otherwise keep serving the badge the previous build
            // wrote, because the colors, the tile and the logo are all unchanged.
            Check("assets: the badge cache key carries the art recipe version",
                repeated.LogoFileUri!.Value.Value.Contains(BrandBadge.ArtRecipeVersion.ToString()),
                repeated.LogoFileUri?.Value);

            File.Delete(bannerPath);
            var noBanner = ToastAssets.For(descriptor, cacheDirBrand, baseLogoBrand, contentRootBrand, logoPathBrand);
            Check("assets: a missing banner costs the band, never the toast or the badge",
                noBanner.HeroFileUri is null && noBanner.LogoFileUri is not null && noBanner.LogoFileUri != baseLogoBrand,
                $"{noBanner.HeroFileUri} / {noBanner.LogoFileUri}");
            File.WriteAllBytes(bannerPath, RampPng(
                new BrandImageEncoder.Rgb(10, 20, 30), new BrandImageEncoder.Rgb(200, 100, 50), 20, 10));

            // A content root with the authored band but no baked tile: the two artifacts are
            // independent, so losing one must not lose the other.
            var bandOnlyRoot = Path.Combine(temp, "band-only-root");
            Directory.CreateDirectory(Path.Combine(bandOnlyRoot, "Resources", "Images"));
            File.Copy(bannerPath, Path.Combine(bandOnlyRoot, "Resources", "Images", $"{descriptor.ToastBannerImageName}.png"));

            var noTile = ToastAssets.For(descriptor, cacheDirBrand, baseLogoBrand, FilePathBrand.From(PlainString.From(bandOnlyRoot)), null);
            Check("assets: without a baked tile the band still ships and the logo stays the app's own",
                noTile.HeroFileUri is not null && noTile.LogoFileUri == baseLogoBrand && !noTile.CircleLogo.Value,
                $"{noTile.HeroFileUri} / {noTile.LogoFileUri}");

            Check("assets: no descriptor at all is today's neutral chrome",
                ToastAssets.For(null, cacheDirBrand, baseLogoBrand, contentRootBrand, logoPathBrand) is var neutral
                    && neutral.HeroFileUri is null && neutral.LogoFileUri == baseLogoBrand);

            Check("assets: no cache directory still yields the authored band but composes nothing",
                ToastAssets.For(descriptor, null, baseLogoBrand, contentRootBrand, logoPathBrand) is var uncached
                    && uncached.LogoFileUri == baseLogoBrand,
                uncached.LogoFileUri?.Value);
        }
        finally
        {
            try
            {
                Directory.Delete(temp, recursive: true);
            }
            catch (IOException)
            {
                // A leftover temp folder is not a test failure; the suite owns nothing here.
            }
        }
    }

    private static bool IsAbsoluteFileUri(string? uri) =>
        uri is not null
            && uri.StartsWith("file:///", StringComparison.Ordinal)
            && Path.IsPathRooted(uri["file:///".Length..].Replace('/', Path.DirectorySeparatorChar));

    private static (byte, byte, byte) PixelAt(byte[] rgba, int width, int x, int y)
    {
        var i = ((y * width) + x) * 4;
        return (rgba[i], rgba[i + 1], rgba[i + 2]);
    }

    private static byte AlphaAt(byte[] rgba, int width, int x, int y) => rgba[((y * width) + x) * 4 + 3];

    /// <summary>An opaque square of content surrounded by fully transparent padding.</summary>
    private static BrandRaster SolidFramedRaster(int size, int contentSize)
    {
        var pixels = new byte[size * size * 4];
        var from = (size - contentSize) / 2;
        for (var y = from; y < from + contentSize; y++)
        {
            for (var x = from; x < from + contentSize; x++)
            {
                var i = ((y * size) + x) * 4;
                pixels[i] = 255;
                pixels[i + 3] = 255;
            }
        }

        return new BrandRaster(PositiveInt.From(PlainInt.From(size)), PositiveInt.From(PlainInt.From(size)), pixels);
    }

    private static BrandRaster SolidRaster(int width, int height, byte r, byte g, byte b, byte a)
    {
        var pixels = new byte[width * height * 4];
        for (var i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = r;
            pixels[i + 1] = g;
            pixels[i + 2] = b;
            pixels[i + 3] = a;
        }

        return new BrandRaster(PositiveInt.From(PlainInt.From(width)), PositiveInt.From(PlainInt.From(height)), pixels);
    }

    private static bool HasTransparentAndOpaque(BrandRaster raster)
    {
        var transparent = false;
        var opaque = false;
        for (var i = 3; i < raster.Rgba.Length; i += 4)
        {
            if (raster.Rgba[i] == 0)
            {
                transparent = true;
            }
            else if (raster.Rgba[i] == 255)
            {
                opaque = true;
            }
        }

        return transparent && opaque;
    }

    /// <summary>
    /// A grouped toast now wears one platform's colors, so it may only ever carry that platform's
    /// projects. This is the rule that makes the branding true rather than decorative, and it lives in
    /// the grouper's bucketing — proven here by driving the real class, not by asserting about it.
    /// </summary>
    private static void TestToastGroupsArePerSource()
    {
        var mostaql = MostaqlSource.Instance.Id;
        var nafezly = NafezlySource.Instance.Id;

        var batches = new List<IReadOnlyList<ProjectSummary>>();
        var grouper = new NotificationGrouper { Enabled = PlainBool.True, Mode = NotificationGroupingMode.EndOfMinute };
        grouper.OnFlush += batches.Add;

        grouper.Add(NewProject(mostaql, 1));
        grouper.Add(NewProject(nafezly, 2));
        grouper.Add(NewProject(mostaql, 3));

        Check("groups: nothing flushes before the mode's threshold",
            batches.Count == 0, $"{batches.Count} flushes");

        grouper.FlushNow();

        Check("groups: one mixed buffer flushes as one toast per source",
            batches.Count == 2, $"{batches.Count} flushes");
        Check("groups: every flushed batch has exactly one source",
            batches.All(b => b.Count > 0 && b.All(p => p.Source == b[0].Source)),
            string.Join(" | ", batches.Select(b => $"{b[0].Source.ToString()}x{b.Count}")));
        Check("groups: no buffered project was lost in the split",
            batches.Sum(b => b.Count) == 3, $"{batches.Sum(b => b.Count)} projects");
        Check("groups: the batch order is stable across sources",
            batches[0][0].Source == mostaql && batches[1][0].Source == nafezly,
            string.Join(",", batches.Select(b => b[0].Source.ToString())));

        batches.Clear();
        grouper.FlushNow();
        Check("groups: an empty buffer reports nothing rather than an empty toast",
            batches.Count == 0, $"{batches.Count} flushes");

        // AfterCount means "five from ONE platform", not "five across the feed": flushing one source
        // must leave the other still buffering toward its own toast.
        batches.Clear();
        var counted = new NotificationGrouper { Enabled = PlainBool.True, Mode = NotificationGroupingMode.AfterCount, AfterCountThreshold = PositiveInt.From(PlainInt.From(3)) };
        counted.OnFlush += batches.Add;
        counted.Add(NewProject(nafezly, 10));
        counted.Add(NewProject(mostaql, 11));
        counted.Add(NewProject(mostaql, 12));
        Check("groups: the count threshold is per source, so a mixed feed does not trip it",
            batches.Count == 0, $"{batches.Count} flushes");
        counted.Add(NewProject(mostaql, 13));
        Check("groups: reaching the threshold flushes only that source",
            batches.Count == 1 && batches[0].Count == 3 && batches[0].All(p => p.Source == mostaql),
            string.Join(" | ", batches.Select(b => $"{b[0].Source.ToString()}x{b.Count}")));
        counted.FlushNow();
        Check("groups: the other source's timer survived the partial flush and its work is kept",
            batches.Count == 2 && batches[1].Count == 1 && batches[1][0].Source == nafezly,
            string.Join(" | ", batches.Select(b => $"{b[0].Source.ToString()}x{b.Count}")));

        batches.Clear();
        var disabled = new NotificationGrouper { Enabled = PlainBool.False };
        disabled.OnFlush += batches.Add;
        disabled.Add(NewProject(mostaql, 20));
        disabled.Add(NewProject(nafezly, 21));
        Check("groups: grouping off still sends each project on its own, per source",
            batches.Count == 2 && batches.All(b => b.Count == 1), $"{batches.Count} flushes");
    }

    private static ProjectSummary NewProject(SourceId source, long projectId) => new()
    {
        Source = source,
        ProjectId = SiteProjectId.From(PlainLong.From(projectId)),
        Title = ProjectTitle.From(PlainString.From("مشروع اختبار")),
        Url = ProjectUrl.From(PlainString.From($"https://example.test/project/{projectId}")),
        PublishTimeNumber = NonNegativeInt.From(PlainInt.From(1)),
    };

    /// <summary>
    /// A grouped toast now says which platform produced it, and it morphs to that platform when
    /// clicked. Both facts live in two senders that must not drift, so the rule is checked against the
    /// source of each: one shared copy function, and a source argument on the grouped payload of both
    /// backends.
    /// </summary>
    private static void TestGroupedToastCopyIsShared()
    {
        var root = FindRepoRoot();
        var desktopDirectory = RepoPaths.DesktopPath(root, "Infrastructure", "Notifications");
        var sharedDirectory = RepoPaths.MauiSharedPath(root, "Infrastructure", "Notifications");
        var senders = new[]
        {
            Path.Combine(desktopDirectory, "WinRtVariation.Windows.cs"),
            Path.Combine(desktopDirectory, "WinAppSdkVariation.Windows.cs"),
        };

        var copy = File.ReadAllText(Path.Combine(sharedDirectory, "NotificationCopy.cs"));
        Check("copy: the grouped header names its source",
            copy.Contains("مشاريع جديدة على") && copy.Contains("GroupedHeader"),
            "NotificationCopy.GroupedHeader must carry the source name");

        foreach (var sender in senders)
        {
            var name = Path.GetFileName(sender);
            var text = File.ReadAllText(sender);

            Check($"copy: {name} builds its grouped header through NotificationCopy",
                text.Contains("NotificationCopy.GroupedHeader("), name);

            // The Arabic sentence living in a sender as well would be a second source of truth, and
            // the two would drift the first time one was edited.
            Check($"copy: {name} holds no grouped-header literal of its own",
                !text.Contains("مشاريع جديدة"), name);

            var start = text.IndexOf("BuildGroupedToast", StringComparison.Ordinal);
            var body = start < 0 ? string.Empty : text[start..];
            Check($"activation: {name}'s grouped payload carries its source",
                body.Contains("sourceId", StringComparison.Ordinal), $"{name} grouped toast has no sourceId");
        }

        // A grouped click morphs only if the handler reaches the morph for a payload WITHOUT a
        // projectId; the App SDK handler used to stop at the projectId branch and do nothing else.
        var appSdk = File.ReadAllText(senders[1]);
        Check("activation: the App SDK handler opens the feed for a grouped click",
            appSdk.Contains("AppRoutes.Projects", StringComparison.Ordinal),
            "a grouped toast click must land somewhere on both backends");
    }

    private static void TestVersionNumbersAgree() => VersionContract.Verify(Check, FindRepoRoot());

    private static void TestBrandIconContract() => BrandIconContract.Verify(Check, FindRepoRoot());

    /// <summary>
    /// §4.1/D49: the currency marker's position is descriptor data, and the two measured pages print it
    /// on opposite sides of the amount.
    /// </summary>
    private static void TestCurrencyPlacementContract() =>
        CurrencyPlacementContract.Verify(Check, FindRepoRoot());

    private static void TestWafMintContract() =>
        WafMintContract.Verify(Check, FindRepoRoot());

    private static void TestMostaqlProfileParserAgainstFixture() =>
        V4ProfileParse.Verify(Check, FindRepoRoot());

    private static void TestProfileCrawlContract() =>
        ProfileCrawlContract.Verify(Check, FindRepoRoot());

    private static void TestEnrichmentQueueContract() =>
        EnrichmentQueueContract.Verify(Check, FindRepoRoot());

    private static void TestSchemaParityGate() => SchemaParityGate.Verify(Check, FindRepoRoot());

    private static void TestRepositoryOwnershipGate() => RepositoryOwnershipGate.Verify(Check, FindRepoRoot());

    private static void TestBugfreeLayerAndGuardGate() => BugfreeLayerAndGuardGate.Verify(Check, FindRepoRoot());

    private static void TestFeatureFlagGate() => FeatureFlagGate.Verify(Check, FindRepoRoot());

    private static void TestAccessVesselGate() => AccessVesselGate.Verify(Check, FindRepoRoot());

    private static void TestFoundationPurityGate() => FoundationPurityGate.Verify(Check, FindRepoRoot());

    private static void TestFacadeBoundaryGate() => FacadeBoundaryGate.Verify(Check, FindRepoRoot());

    private static void TestProviderLiteralGate() => ProviderLiteralGate.Verify(Check, FindRepoRoot());

    private static void TestDocsIntegrityGate() => DocsIntegrityGate.Verify(Check, FindRepoRoot());

    private static void TestCapabilityAndLexiconGate() => CapabilityAndLexiconGate.Verify(Check, FindRepoRoot());

    private static void TestTypingTiersGate() => TypingTiersGate.Verify(Check, FindRepoRoot());

    private static void TestTopologyBoundaryGate() => TopologyBoundaryGate.Verify(Check, FindRepoRoot());

    private static void TestMedallionBoundaryGate() => MedallionBoundaryGate.Verify(Check, FindRepoRoot());

    private static void TestTestDataLiteralGate() => TestDataLiteralGate.Verify(Check, FindRepoRoot());

    private static void TestDatabaseIsolationGate() => DatabaseIsolationGate.Verify(Check, FindRepoRoot());

    private static void TestRingBudgetGate() => RingBudgetGate.Verify(Check, FindRepoRoot());

    private static void TestMockFreeCoreGate() => MockFreeCoreGate.Verify(Check, FindRepoRoot());

    private static void TestFakeDriftGate() => FakeDriftGate.Verify(Check, FindRepoRoot());

    private static void TestOrphanFakeGate() => OrphanFakeGate.Verify(Check, FindRepoRoot());

    private static void TestLiveLaneGate() => LiveLaneGate.Verify(Check, FindRepoRoot());

    private static void TestPreprocessorDirectiveGate() => PreprocessorDirectiveGate.Verify(Check, FindRepoRoot());

    private static void TestRuntimePlatformCheckGate() => RuntimePlatformCheckGate.Verify(Check, FindRepoRoot());

    private static void TestSingleAxisFilenameGate() => SingleAxisFilenameGate.Verify(Check, FindRepoRoot());

    private static void TestNativeSdkWallGate() => NativeSdkWallGate.Verify(Check, FindRepoRoot());

    private static void TestVendorImportWallGate() => VendorImportWallGate.Verify(Check, FindRepoRoot());

    private static void TestTransportPluginGate() => TransportPluginGate.Verify(Check, FindRepoRoot());

    private static void TestTransportVendorImportWallGate() => TransportVendorImportWallGate.Verify(Check, FindRepoRoot());

    private static void TestMarkupWallGate() => MarkupWallGate.Verify(Check, FindRepoRoot());

    private static void TestMobileContractsGate() => MobileContractsGate.Verify(Check, FindRepoRoot());

    private static void TestFaGlyphCmapGate() => FaGlyphCmapGate.Verify(Check, FindRepoRoot());

    private static void TestTelegramSdkImportWallGate() => TelegramSdkImportWallGate.Verify(Check, FindRepoRoot());

    private static void TestTelegramEnvSeamGate() => TelegramEnvSeamGate.Verify(Check, FindRepoRoot());

    private static void TestTelegramWireFormatGate() => TelegramWireFormatGate.Verify(Check, FindRepoRoot());

    private static void TestEnvironmentSeamGate() => EnvironmentSeamGate.Verify(Check, FindRepoRoot());

    private static void TestEnvironmentHygieneGate() => EnvironmentHygieneGate.Verify(Check, FindRepoRoot());

    private static void TestFlowControlGate() => FlowControlGate.Verify(Check, FindRepoRoot());

    private static void TestMobileStoreComplianceGate() => MobileStoreComplianceGate.Verify(Check, FindRepoRoot());

    private static void TestNoHardcodedToastImages() => BrandIconContract.VerifyNoHardcodedToastImages(Check, FindRepoRoot());

    /// <summary>The writer path the app uses: fill a ramp, then encode an RGBA buffer.</summary>
    private static byte[] RampPng(BrandImageEncoder.Rgb from, BrandImageEncoder.Rgb to, int width, int height)
    {
        var rgba = new byte[width * height * 4];
        var w = PositiveInt.From(PlainInt.From(width));
        var h = PositiveInt.From(PlainInt.From(height));
        BrandImageEncoder.FillVerticalRamp(rgba, w, h, from, to);
        return BrandImageEncoder.EncodeRgba(w, h, rgba);
    }

    private static int ReadInt32(byte[] bytes, int offset) =>
        (bytes[offset] << 24) | (bytes[offset + 1] << 16) | (bytes[offset + 2] << 8) | bytes[offset + 3];

    private static (string? Type, byte[] Data)[] ReadPngChunks(byte[] png, out bool crcsValid)
    {
        var list = new List<(string?, byte[])>();
        crcsValid = true;
        var i = 8; // past the signature
        while (i + 12 <= png.Length)
        {
            var length = ReadInt32(png, i);
            if (length < 0 || i + 12 + length > png.Length)
            {
                crcsValid = false;
                break;
            }

            var type = Encoding.ASCII.GetString(png, i + 4, 4);
            var data = png[(i + 8)..(i + 8 + length)];
            var crcRegion = png[(i + 4)..(i + 8 + length)]; // type + data
            var stored = (uint)ReadInt32(png, i + 8 + length);
            if (PngCrc32(crcRegion) != stored)
            {
                crcsValid = false;
            }

            list.Add((type, data));
            i += 12 + length;
        }

        return list.ToArray();
    }

    private static uint PngCrc32(byte[] bytes)
    {
        uint crc = 0xFFFFFFFF;
        foreach (var b in bytes)
        {
            // The table entry is folded from the BYTE, not from the polynomial: seeding it any other
            // way yields a CRC that validates nothing, which is exactly the bug this helper had.
            var value = (uint)(byte)((crc ^ b) & 0xFF);
            for (var bit = 0; bit < 8; bit++)
            {
                value = (value & 1) != 0 ? 0xEDB88320u ^ (value >> 1) : value >> 1;
            }

            crc = (crc >> 8) ^ value;
        }

        return ~crc;
    }

    private static byte[] InflateZlib(byte[] zlib, out bool valid)
    {
        // Decompress with the framework's own zlib reader rather than a second hand-written inflate:
        // the point of the check is that a REAL PNG decoder can read what the encoder produced, so an
        // inflater here that only understands the format the encoder happens to emit today would prove
        // nothing beyond "the two files agree with each other".
        valid = zlib.Length > 2 && zlib[0] == 0x78;
        if (!valid)
        {
            return [];
        }

        try
        {
            using var source = new MemoryStream(zlib);
            using var decoder = new ZLibStream(source, CompressionMode.Decompress);
            using var raw = new MemoryStream();
            decoder.CopyTo(raw);
            return raw.ToArray();
        }
        catch (InvalidDataException)
        {
            // A bad adler32 checksum or a malformed block is a broken file, not a test failure message.
            valid = false;
            return [];
        }
    }

    /// <summary>
    /// The scope rulings are written for the next person to add a platform, so the doc has to be
    /// unable to lie: every settings key that has a descriptor must appear in
    /// <c>configuration-reference.md</c>'s table, and its stated storage column must agree with that
    /// descriptor's scope. A paragraph that contradicts code is a red test, not a stale document.
    /// </summary>
    private static void TestConfigurationReferenceMatchesCatalog()
    {
        var root = FindRepoRoot();
        var doc = Path.Combine(root, "docs", "reference", "configuration-reference.md");
        Check("config doc: the reference exists", File.Exists(doc), doc);
        if (!File.Exists(doc))
        {
            return;
        }

        var table = new Dictionary<string, string>(StringComparer.Ordinal);
        var inTable = false;
        foreach (var line in File.ReadAllLines(doc))
        {
            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                inTable = line.StartsWith("## Full settings table", StringComparison.Ordinal);
                continue;
            }

            if (!inTable || !line.TrimStart().StartsWith("|", StringComparison.Ordinal))
            {
                continue;
            }

            var cells = line.Split('|').Select(c => c.Trim()).ToList();
            if (cells.Count < 5 || !cells[1].StartsWith('`'))
            {
                continue; // header / separator rows
            }

            var key = cells[1].Trim('`');
            table[key] = cells[4];
        }

        Check("config doc: the table parsed rows", table.Count >= 15, $"{table.Count} rows");

        var mismatches = new List<string>();
        foreach (var (key, storage) in table)
        {
            if (!SettingKey.TryFrom(PlainString.From(key), out var settingKey) || !SettingsCatalog.TryGetBuiltin(settingKey, out var descriptor))
            {
                continue; // a persisted key with no row (active source, polling-active) has no scope
            }

            var expected = descriptor.Scope == SettingsScope.Global ? "system" : "per-platform";
            if (!storage.StartsWith(expected, StringComparison.Ordinal))
            {
                mismatches.Add($"{key}: doc says '{storage}', catalog scope is {descriptor.Scope}");
            }
        }

        Check("config doc: every listed row's storage matches the catalog's scope",
            mismatches.Count == 0,
            string.Join(" | ", mismatches));

        var missing = typeof(SettingsKeys)
            .GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
            .Select(f => f.GetValue(null))
            .OfType<SettingKey>()
            .Where(v => SettingsCatalog.BuiltinByKey.ContainsKey(v) && !table.ContainsKey(v.ToString()))
            .Select(k => k.ToString())
            .ToList();

        Check("config doc: every settings key with a row is documented",
            missing.Count == 0,
            string.Join(",", missing));

        // The reflection above only sees SettingsKeys, so a module-local contributed row — nafezly's
        // retry switch, mostaql's WAF kill switch — was invisible to this gate while the convention
        // says every row is documented. A per-source switch that no doc mentions is a switch nobody
        // will find when they need to turn it off, and D54's kill switch is exactly such a case.
        var contributed = new (ISourceSettingsContribution Contribution, string Key, string Scope)[]
        {
            (new MostaqlK.Sources.Mostaql.Contributions.MostaqlSettingsContribution(),
                MostaqlK.Sources.Mostaql.Contributions.MostaqlSettingsKeys.WafBootstrapEnabled, "per-platform"),
            (new MostaqlK.Sources.Nafezly.Contributions.NafezlySettingsContribution(),
                MostaqlK.Sources.Nafezly.Contributions.NafezlySettingsKeys.EnrichmentRetryEnabled.AsPlain().Value, "per-platform"),
        };

        foreach (var (_, key, expectedStorage) in contributed)
        {
            Check($"config doc: the contributed key {key} is documented",
                table.TryGetValue(key, out var storage) && storage.StartsWith(expectedStorage, StringComparison.Ordinal),
                table.TryGetValue(key, out var found) ? found : "(absent)");
        }

        Check("config doc: contributed keys are covered", contributed.Length >= 2, $"{contributed.Length}");
    }

    /// <summary>
    /// In-memory <see cref="ISettingsRepository"/> mirroring the real container semantics: the flat
    /// container is <c>""</c>, a source's container is named by its id (which is what
    /// <c>ISourceDescriptor.SettingsContainerId</c> returns for both real sources), and a namespaced
    /// read falls through to the legacy flat key exactly as <c>FilePreferencesSettingsRepository</c> does.
    /// </summary>
    private sealed class FakeSettingsRepository : ISettingsRepository
    {
        public Dictionary<string, object?> Flat { get; } = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Dictionary<string, object?>> _containers = new(StringComparer.Ordinal);

        public Dictionary<string, object?> Namespaced(string source) // boundary: raw settings-container key mirroring ISettingsRepository storage
        {
            if (!_containers.TryGetValue(source, out var container))
            {
                container = new Dictionary<string, object?>(StringComparer.Ordinal);
                _containers[source] = container;
            }

            return container;
        }

        public T Get<T>(SourceId source, SettingKey key, T fallback)
        {
            var keyText = key.ToString();
            if (Namespaced(source.ToString()).TryGetValue(keyText, out var namespaced))
            {
                return (T)namespaced!;
            }

            return Flat.TryGetValue(keyText, out var legacy) ? (T)legacy! : fallback;
        }

        public void Set<T>(SourceId source, SettingKey key, T value) => Namespaced(source.ToString())[key.ToString()] = value;

        public PlainBool Contains(SourceId source, SettingKey key)
        {
            var keyText = key.ToString();
            return PlainBool.From(Namespaced(source.ToString()).ContainsKey(keyText) || Flat.ContainsKey(keyText));
        }

        public T GetGlobal<T>(SettingKey key, T fallback) =>
            Flat.TryGetValue(key.ToString(), out var stored) ? (T)stored! : fallback;

        public void SetGlobal<T>(SettingKey key, T value) => Flat[key.ToString()] = value;

        public PlainBool ContainsGlobal(SettingKey key) => PlainBool.From(Flat.ContainsKey(key.ToString()));
    }

    private sealed class StubKnownStateProvider(IReadOnlySet<SourceProjectId> known) : IKnownStateProvider
    {
        public IReadOnlyCollection<SourceProjectId> Candidates { get; private set; } = [];

        public Task<IReadOnlySet<SourceProjectId>> GetKnownProjectIdsAsync(
            IReadOnlyCollection<SourceProjectId> candidates,
            CancellationToken cancellationToken = default)
        {
            Candidates = candidates;
            return Task.FromResult(known);
        }
    }

    private sealed class StubHttpHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        : HttpMessageHandler
    {
        public int RequestCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestCount++;
            return send(request, cancellationToken);
        }
    }

    private sealed class StubHttpClientFactory(HttpMessageHandler handler) : IHttpClientPolicyFactory
    {
        public int CreateCount { get; private set; }
        public SourceHttpClientOptions? LastOptions { get; private set; }

        public HttpClient Create(ISourceDescriptor descriptor) => throw new InvalidOperationException("Use the policy overload.");

        public HttpClient Create(ISourceDescriptor descriptor, SourceHttpClientOptions options)
        {
            CreateCount++;
            LastOptions = options;
            return new HttpClient(handler);
        }
    }

    // -----------------------------------------------------------------
    // Tiny harness (mirrors test_analyzer.py's check/PASS/FAIL reporting)
    // -----------------------------------------------------------------

    private static void Run(string name, Action test)
    {
        Console.WriteLine($"[{name}]");
        try
        {
            test();
        }
        catch (Exception ex)
        {
            Check($"{name} completed without an unexpected exception", false, ex.ToString());
        }
        Console.WriteLine();
    }

    private static void Check(string name, bool condition, string? detail = null)
    {
        if (condition)
        {
            Passed.Add(name);
            Console.WriteLine($"  PASS  {name}");
        }
        else
        {
            Failed.Add((name, detail ?? "(no detail)"));
            Console.WriteLine($"  FAIL  {name}  -- {detail}");
        }
    }

    private static bool Throws(Action action)
    {
        try
        {
            action();
            return false;
        }
        catch (ParseException)
        {
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string LoadFixture(string filename) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", filename));

    private static string Preview(string text, int max = 120) =>
        text.Length <= max ? text : text[..max] + "...";
}
