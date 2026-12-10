using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using MostaqlK.Core.Canonical;
using MostaqlK.Core.Languages;
using MostaqlK.Core.Primitives;
using MostaqlK.Core.Sources;
using MostaqlK.Core.Terminology;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Sources.Nafezly;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Engine.Tests;

public sealed class LanguageAndMultiscriptStressTests
{
    private static readonly SourceId CzechMockSource = SourceId.From(PlainString.From("czech-board"));
    private static readonly SourceId DeMockSource = SourceId.From(PlainString.From("de-board"));
    private static readonly SourceId JpMockSource = SourceId.From(PlainString.From("jp-board"));

    private static LanguagePack CreateCzechPack(LanguageTag tag) =>
        new(
            tag: tag,
            vocabularies: new Dictionary<VocabularyCategory, IReadOnlyList<string>>
            {
                [VocabularyCategory.QualitativeBudget] = ["dohodou", "dle dohody"],
                [VocabularyCategory.HourlyMarker] = ["/hod", "za hodinu"],
                [VocabularyCategory.RecurringMarker] = ["pravidelne", "mesicne"],
                [VocabularyCategory.ZeroProposalMarker] = ["zadne nabidky"],
                [VocabularyCategory.QualitativeProposal] = ["malo", "stredne"],
                [VocabularyCategory.CompletionPlaceholder] = ["neuvedeno"],
                [VocabularyCategory.QualitativeCompletion] = ["vyborny", "velmi dobry"],
                [VocabularyCategory.OpenRangeMarker] = ["vice nez", "mene nez"],
            },
            currencyTokens: new Dictionary<string, CurrencyIso>(StringComparer.OrdinalIgnoreCase)
            {
                ["kč"] = CurrencyIso.From(PlainString.From("CZK")),
                ["kc"] = CurrencyIso.From(PlainString.From("CZK")),
                ["czk"] = CurrencyIso.From(PlainString.From("CZK")),
                ["korun"] = CurrencyIso.From(PlainString.From("CZK")),
            },
            proposalWordCounts: new Dictionary<string, LexicalNumericRule>(StringComparer.OrdinalIgnoreCase)
            {
                ["jedna nabidka"] = new(1),
                ["dve nabidky"] = new(2),
            },
            durationWordDays: new Dictionary<string, LexicalNumericRule>(StringComparer.OrdinalIgnoreCase)
            {
                ["jeden den"] = new(1),
                ["dva dny"] = new(2),
            },
            durationUnitScales: new Dictionary<string, DurationUnitScale>(StringComparer.OrdinalIgnoreCase)
            {
                ["tyden"] = DurationUnitScale.FromDays(7m),
                ["tydny"] = DurationUnitScale.FromDays(7m),
                ["tydnu"] = DurationUnitScale.FromDays(7m),
                ["mesic"] = DurationUnitScale.FromDays(30m),
            });

    [Fact]
    public void Czech_pack_normalizes_budgets_hourly_diacritics_proposals_and_inherits_fallback_tree()
    {
        LanguageTag csTag = LanguageTag.From(PlainString.From("cs"));
        LanguageTag csCzTag = LanguageTag.From(PlainString.From("cs-CZ"));
        CurrencyIso czk = CurrencyIso.From(PlainString.From("CZK"));

        LanguageDictionaryService dictionary = LanguageDictionaryService.Default.WithPacks(CreateCzechPack(csTag));
        var normalizer = new CanonicalValueNormalizer(dictionary, csCzTag);

        Assert.Equal([csCzTag, csTag, LanguageTag.Root], dictionary.ResolveFallbackChain(csCzTag));

        NormalizedField<CanonicalMoney> range = normalizer.NormalizeBudget(
            CzechMockSource, 1, "1 500 - 3 000 Kč", MoneyShape.Range, czk, ExtractionPath.Structural);
        Assert.Equal(MoneyShape.Range, range.Value.Shape);
        Assert.Equal(1500m, range.Value.MinAmount);
        Assert.Equal(3000m, range.Value.MaxAmount);
        Assert.Equal(2250m, range.Value.Midpoint);
        Assert.Equal("CZK", range.Value.CurrencyIso);
        Assert.Equal(czk, range.Value.Currency);
        Assert.Equal(BillingUnit.Fixed, range.Value.Unit);
        Assert.Equal(FieldQualityStatus.Valid, range.Lineage.QualityStatus);

        NormalizedField<CanonicalMoney> qualValid = normalizer.NormalizeBudget(
            CzechMockSource, 2, "Dohodou", MoneyShape.Qualitative, czk, ExtractionPath.Structural);
        Assert.Equal(MoneyShape.Qualitative, qualValid.Value.Shape);
        Assert.Equal(FieldQualityStatus.Valid, qualValid.Lineage.QualityStatus);

        NormalizedField<CanonicalMoney> qualDrift = normalizer.NormalizeBudget(
            CzechMockSource, 3, "Dohodou", MoneyShape.Range, czk, ExtractionPath.Structural);
        Assert.Equal(MoneyShape.Qualitative, qualDrift.Value.Shape);
        Assert.Equal(FieldQualityStatus.InferredDrift, qualDrift.Lineage.QualityStatus);
        Assert.Equal(FailureCode.DriftShapeChanged, qualDrift.Lineage.TypedFailureCode);

        NormalizedField<CanonicalMoney> hourly = normalizer.NormalizeBudget(
            CzechMockSource, 4, "250 Kč/hod", MoneyShape.HourlyRange, czk, ExtractionPath.Structural);
        Assert.Equal(MoneyShape.HourlyRange, hourly.Value.Shape);
        Assert.Equal(250m, hourly.Value.MinAmount);
        Assert.Equal(250m, hourly.Value.MaxAmount);
        Assert.Equal("CZK", hourly.Value.CurrencyIso);
        Assert.Equal(BillingUnit.Hourly, hourly.Value.Unit);
        Assert.Equal(FieldQualityStatus.Valid, hourly.Lineage.QualityStatus);

        NormalizedField<CanonicalMoney> recurring = normalizer.NormalizeBudget(
            CzechMockSource, 5, "12 000 CZK pravidelně", MoneyShape.Exact, czk, ExtractionPath.Structural);
        Assert.Equal(MoneyShape.Exact, recurring.Value.Shape);
        Assert.Equal(12000m, recurring.Value.MinAmount);
        Assert.Equal("CZK", recurring.Value.CurrencyIso);
        Assert.Equal(BillingUnit.Recurring, recurring.Value.Unit);

        NormalizedField<CanonicalQuantity> completion = normalizer.NormalizeCompletionMetric(
            CzechMockSource, 6, "Výborný", QuantityShape.QualitativeBand, ExtractionPath.Structural);
        Assert.Equal(QuantityShape.QualitativeBand, completion.Value.Shape);
        Assert.Equal("Výborný", completion.Value.BandLabel);
        Assert.Equal(FieldQualityStatus.Valid, completion.Lineage.QualityStatus);

        NormalizedField<CanonicalQuantity> completionPlaceholder = normalizer.NormalizeCompletionMetric(
            CzechMockSource, 7, "Neuvedeno", QuantityShape.Exact, ExtractionPath.Structural);
        Assert.Equal(QuantityShape.Unset, completionPlaceholder.Value.Shape);
        Assert.Equal(FieldQualityStatus.Absent, completionPlaceholder.Lineage.QualityStatus);

        NormalizedField<CanonicalQuantity> proposals = normalizer.NormalizeProposalCount(
            CzechMockSource, 8, "5 - 10 nabídek", null, ExtractionPath.Structural);
        Assert.Equal(QuantityShape.CoarseRange, proposals.Value.Shape);
        Assert.Equal(5m, proposals.Value.RangeMin);
        Assert.Equal(10m, proposals.Value.RangeMax);
        Assert.Equal(FieldQualityStatus.InferredDrift, proposals.Lineage.QualityStatus);

        NormalizedField<CanonicalQuantity> zeroProposals = normalizer.NormalizeProposalCount(
            CzechMockSource, 9, "Žádné nabídky", 0, ExtractionPath.Structural);
        Assert.Equal(QuantityShape.Exact, zeroProposals.Value.Shape);
        Assert.Equal(0m, zeroProposals.Value.ExactValue);
        Assert.Equal(FieldQualityStatus.Valid, zeroProposals.Lineage.QualityStatus);

        NormalizedField<CanonicalQuantity> qualProposals = normalizer.NormalizeProposalCount(
            CzechMockSource, 10, "Málo", null, ExtractionPath.Structural);
        Assert.Equal(QuantityShape.QualitativeBand, qualProposals.Value.Shape);

        NormalizedField<CanonicalQuantity> openRangeProposals = normalizer.NormalizeProposalCount(
            CzechMockSource, 11, "více než 5 nabídek", null, ExtractionPath.Structural);
        Assert.Equal(QuantityShape.CoarseRange, openRangeProposals.Value.Shape);
        Assert.Equal(5m, openRangeProposals.Value.RangeMin);
        Assert.Null(openRangeProposals.Value.RangeMax);

        NormalizedField<CanonicalQuantity> singleWordProposal = normalizer.NormalizeProposalCount(
            CzechMockSource, 12, "jedna nabídka", null, ExtractionPath.Structural);
        Assert.Equal(QuantityShape.Exact, singleWordProposal.Value.Shape);
        Assert.Equal(1m, singleWordProposal.Value.ExactValue);

        NormalizedField<CanonicalDuration> twoWeeks = normalizer.NormalizeDuration(
            CzechMockSource, 13, "2 týdny", null, null, ExtractionPath.Structural, csCzTag);
        Assert.Equal(DurationShape.ExactDays, twoWeeks.Value.Shape);
        Assert.Equal(14, twoWeeks.Value.MinDays);

        NormalizedField<CanonicalDuration> twoDaysWords = normalizer.NormalizeDuration(
            CzechMockSource, 14, "dva dny", null, null, ExtractionPath.Structural, csCzTag);
        Assert.Equal(DurationShape.ExactDays, twoDaysWords.Value.Shape);
        Assert.Equal(2, twoDaysWords.Value.MinDays);
    }

    [Fact]
    public void Turkish_culture_does_not_corrupt_case_folding_or_currency_normalization()
    {
        CultureInfo previousCulture = CultureInfo.CurrentCulture;
        CultureInfo previousUiCulture = CultureInfo.CurrentUICulture;

        try
        {
            CultureInfo tr = CultureInfo.GetCultureInfo("tr-TR");
            CultureInfo.CurrentCulture = tr;
            CultureInfo.CurrentUICulture = tr;

            Assert.Equal("istanbul", TextNormalization.CanonicalKey("  ISTANBUL "));
            Assert.Equal("diyarbakir", LanguageDictionaryService.Default.NormalizeText("DİYARBAKIR", LanguageTag.English));
            Assert.Equal("isparta", LanguageDictionaryService.Default.NormalizeText("ISPARTA", LanguageTag.English));
            Assert.Equal("ısparta", LanguageDictionaryService.Default.NormalizeText("ısparta", LanguageTag.English));
            Assert.Equal("i", LanguageDictionaryService.Default.NormalizeText("İ", LanguageTag.English));

            NormalizedField<CanonicalMoney> usdBudget = CanonicalValueNormalizer.Default.NormalizeBudget(
                CzechMockSource,
                42,
                "500 USD",
                MoneyShape.Exact,
                CurrencyIso.Sar,
                ExtractionPath.Structural,
                LanguageTag.English);

            Assert.Equal(MoneyShape.Exact, usdBudget.Value.Shape);
            Assert.Equal(500m, usdBudget.Value.MinAmount);
            Assert.Equal("USD", usdBudget.Value.CurrencyIso);
            Assert.Equal(CurrencyIso.Usd, usdBudget.Value.Currency);
            Assert.Equal(FieldQualityStatus.Valid, usdBudget.Lineage.QualityStatus);
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.CurrentUICulture = previousUiCulture;
        }
    }

    [Fact]
    public void German_and_french_orthography_and_nbsp_currency_normalize_cleanly()
    {
        LanguageDictionaryService dict = LanguageDictionaryService.Default;

        Assert.Equal("strasse / gross", dict.NormalizeText("Straße / Groß", LanguageTag.From(PlainString.From("de-DE"))));
        Assert.Equal("a bientot / tres urgent", dict.NormalizeText("À bientôt / très urgent", LanguageTag.From(PlainString.From("fr-FR"))));

        NormalizedField<CanonicalMoney> germanBudget = CanonicalValueNormalizer.Default.NormalizeBudget(
            DeMockSource,
            10,
            "2\u00A0500 €",
            MoneyShape.Exact,
            CurrencyIso.Usd,
            ExtractionPath.Structural,
            LanguageTag.From(PlainString.From("de-DE")));

        Assert.Equal(MoneyShape.Exact, germanBudget.Value.Shape);
        Assert.Equal(2500m, germanBudget.Value.MinAmount);
        Assert.Equal(2500m, germanBudget.Value.MaxAmount);
        Assert.Equal("EUR", germanBudget.Value.CurrencyIso);
        Assert.Equal(BillingUnit.Fixed, germanBudget.Value.Unit);
        Assert.Equal(FieldQualityStatus.Valid, germanBudget.Lineage.QualityStatus);
    }

    [Fact]
    public void Multiscript_unicode_digits_and_japanese_yen_pack_normalize_accurately()
    {
        NormalizedField<CanonicalMoney> devanagari = CanonicalValueNormalizer.Default.NormalizeBudget(
            CzechMockSource, 1, "१०० - २५० USD", MoneyShape.Range, CurrencyIso.Sar, ExtractionPath.Structural);
        Assert.Equal(MoneyShape.Range, devanagari.Value.Shape);
        Assert.Equal(100m, devanagari.Value.MinAmount);
        Assert.Equal(250m, devanagari.Value.MaxAmount);
        Assert.Equal("USD", devanagari.Value.CurrencyIso);

        NormalizedField<CanonicalMoney> thai = CanonicalValueNormalizer.Default.NormalizeBudget(
            CzechMockSource, 2, "๕๐๐ USD", MoneyShape.Exact, CurrencyIso.Sar, ExtractionPath.Structural);
        Assert.Equal(MoneyShape.Exact, thai.Value.Shape);
        Assert.Equal(500m, thai.Value.MinAmount);
        Assert.Equal("USD", thai.Value.CurrencyIso);

        NormalizedField<CanonicalMoney> persian = CanonicalValueNormalizer.Default.NormalizeBudget(
            CzechMockSource, 3, "۱۰۰ - ۲۵۰", MoneyShape.Range, CurrencyIso.Usd, ExtractionPath.Structural);
        Assert.Equal(MoneyShape.Range, persian.Value.Shape);
        Assert.Equal(100m, persian.Value.MinAmount);
        Assert.Equal(250m, persian.Value.MaxAmount);
        Assert.Equal("USD", persian.Value.CurrencyIso);

        NormalizedField<CanonicalMoney> arabicIndic = CanonicalValueNormalizer.Default.NormalizeBudget(
            CzechMockSource, 4, "١٠٠ - ٢٥٠ $", MoneyShape.Range, CurrencyIso.Sar, ExtractionPath.Structural);
        Assert.Equal(MoneyShape.Range, arabicIndic.Value.Shape);
        Assert.Equal(100m, arabicIndic.Value.MinAmount);
        Assert.Equal(250m, arabicIndic.Value.MaxAmount);
        Assert.Equal("USD", arabicIndic.Value.CurrencyIso);

        NormalizedField<CanonicalMoney> fullwidth = CanonicalValueNormalizer.Default.NormalizeBudget(
            CzechMockSource, 5, "１０００ EUR", MoneyShape.Exact, CurrencyIso.Usd, ExtractionPath.Structural);
        Assert.Equal(MoneyShape.Exact, fullwidth.Value.Shape);
        Assert.Equal(1000m, fullwidth.Value.MinAmount);
        Assert.Equal("EUR", fullwidth.Value.CurrencyIso);

        LanguageTag jaTag = LanguageTag.From(PlainString.From("ja"));
        CurrencyIso jpy = CurrencyIso.From(PlainString.From("JPY"));
        var jpPack = new LanguagePack(
            tag: jaTag,
            currencyTokens: new Dictionary<string, CurrencyIso>(StringComparer.OrdinalIgnoreCase)
            {
                ["円"] = jpy,
                ["jpy"] = jpy,
            });
        var jpNormalizer = new CanonicalValueNormalizer(LanguageDictionaryService.Default.WithPacks(jpPack), jaTag);

        NormalizedField<CanonicalMoney> japanese = jpNormalizer.NormalizeBudget(
            JpMockSource, 6, "1000円", MoneyShape.Exact, CurrencyIso.Usd, ExtractionPath.Structural);
        Assert.Equal(MoneyShape.Exact, japanese.Value.Shape);
        Assert.Equal(1000m, japanese.Value.MinAmount);
        Assert.Equal("JPY", japanese.Value.CurrencyIso);
        Assert.Equal(jpy, japanese.Value.Currency);
    }

    [Fact]
    public void Adversarial_bidi_controls_and_100kb_overflow_inputs_stay_bounded_and_fast()
    {
        string bidiWrapped = "\u200F\u202A\uFEFF\u200B  100\r\n\t - \u200E250\u202D USD \u202C\u200F";
        NormalizedField<CanonicalMoney> bidiResult = CanonicalValueNormalizer.Default.NormalizeBudget(
            CzechMockSource, 1, bidiWrapped, MoneyShape.Range, CurrencyIso.Usd, ExtractionPath.Structural);

        Assert.Equal(MoneyShape.Range, bidiResult.Value.Shape);
        Assert.Equal(100m, bidiResult.Value.MinAmount);
        Assert.Equal(250m, bidiResult.Value.MaxAmount);
        Assert.Equal("USD", bidiResult.Value.CurrencyIso);
        Assert.Equal(FieldQualityStatus.Valid, bidiResult.Lineage.QualityStatus);
        Assert.NotNull(bidiResult.Lineage.RawSnippet);
        Assert.DoesNotContain('\r', bidiResult.Lineage.RawSnippet);
        Assert.DoesNotContain('\n', bidiResult.Lineage.RawSnippet);
        Assert.DoesNotContain('\t', bidiResult.Lineage.RawSnippet);

        Assert.Equal(
            "100 - 250 usd",
            LanguageDictionaryService.Default.NormalizeText(bidiWrapped, LanguageTag.English));

        string pathological = new string('a', 100_000) + " $$$ " + new string('9', 40);
        var sw = Stopwatch.StartNew();
        NormalizedField<CanonicalMoney> overflowResult = CanonicalValueNormalizer.Default.NormalizeBudget(
            CzechMockSource, 2, pathological, MoneyShape.Range, CurrencyIso.Usd, ExtractionPath.Structural);
        sw.Stop();

        Assert.True(sw.ElapsedMilliseconds < 500, $"Pathological normalization took {sw.ElapsedMilliseconds} ms");
        Assert.Equal(MoneyShape.Unset, overflowResult.Value.Shape);
        Assert.Equal(FieldQualityStatus.Unrecoverable, overflowResult.Lineage.QualityStatus);
        Assert.Equal(FailureCode.ParseUnrecoverableBudget, overflowResult.Lineage.TypedFailureCode);
        Assert.NotNull(overflowResult.Lineage.RawSnippet);
        Assert.True(overflowResult.Lineage.RawSnippet!.Length <= 120);
    }

    [Fact]
    public async Task High_volume_concurrency_stress_test_completes_with_zero_errors_and_full_drift_integrity()
    {
        LanguageTag csCzTag = LanguageTag.From(PlainString.From("cs-CZ"));
        LanguageTag jaTag = LanguageTag.From(PlainString.From("ja"));
        CurrencyIso czk = CurrencyIso.From(PlainString.From("CZK"));
        CurrencyIso jpy = CurrencyIso.From(PlainString.From("JPY"));

        LanguageDictionaryService dictionary = LanguageDictionaryService.Default.WithPacks(
            CreateCzechPack(LanguageTag.From(PlainString.From("cs"))),
            new LanguagePack(
                tag: jaTag,
                currencyTokens: new Dictionary<string, CurrencyIso>(StringComparer.OrdinalIgnoreCase)
                {
                    ["円"] = jpy,
                    ["jpy"] = jpy,
                }));

        var multiNormalizer = new CanonicalValueNormalizer(dictionary, LanguageTag.Arabic);
        ISourceDescriptor mostaql = MostaqlSource.Instance;
        ISourceDescriptor nafezly = NafezlySource.Instance;
        ISourceDescriptor[] singleMostaql = [mostaql];
        ISourceDescriptor[] bothSources = [mostaql, nafezly];

        string tempRoot = Path.Combine(Path.GetTempPath(), "mostaqlk-stress-" + Guid.NewGuid().ToString("N"));
        var loggerOptions = new FieldDriftLoggerOptions(
            MaxFileBytes: 5 * 1024 * 1024,
            MaxFilesPerDay: 20,
            RetentionDays: 7,
            ChannelCapacity: 16_384);

        const int totalIterations = 10_000;
        const int workerCount = 10;
        int driftEnqueued = 0;

        try
        {
            await using var logger = new FieldDriftLogger(tempRoot, loggerOptions);

            Task[] workers = Enumerable.Range(0, workerCount).Select(workerId => Task.Run(() =>
            {
                int perWorker = totalIterations / workerCount;
                for (int j = 0; j < perWorker; j++)
                {
                    int idx = (workerId * perWorker) + j;
                    switch (idx % 5)
                    {
                        case 0:
                            NormalizedField<CanonicalMoney> mostaqlBudget = multiNormalizer.NormalizeBudget(
                                mostaql.Id,
                                idx,
                                "100 - 250 ر.س",
                                MoneyShape.Range,
                                CurrencyIso.Usd,
                                ExtractionPath.Structural,
                                LanguageTag.Arabic);
                            Assert.Equal(MoneyShape.Range, mostaqlBudget.Value.Shape);
                            Assert.Equal(175m, mostaqlBudget.Value.Midpoint);
                            Assert.Equal("SAR", mostaqlBudget.Value.CurrencyIso);
                            Assert.False(logger.TryRecord(mostaqlBudget.Lineage));
                            break;

                        case 1:
                            NormalizedField<CanonicalMoney> nafezlyDrift = multiNormalizer.NormalizeBudget(
                                nafezly.Id,
                                idx,
                                "$500",
                                MoneyShape.Range,
                                CurrencyIso.Usd,
                                ExtractionPath.Inference,
                                LanguageTag.Arabic);
                            Assert.Equal(MoneyShape.Exact, nafezlyDrift.Value.Shape);
                            Assert.Equal(FieldQualityStatus.InferredDrift, nafezlyDrift.Lineage.QualityStatus);
                            if (logger.TryRecord(nafezlyDrift.Lineage))
                            {
                                Interlocked.Increment(ref driftEnqueued);
                            }

                            break;

                        case 2:
                            NormalizedField<CanonicalMoney> czBudget = multiNormalizer.NormalizeBudget(
                                CzechMockSource,
                                idx,
                                "1 500 - 3 000 Kč",
                                MoneyShape.Range,
                                czk,
                                ExtractionPath.Structural,
                                csCzTag);
                            Assert.Equal("CZK", czBudget.Value.CurrencyIso);
                            Assert.Equal(2250m, czBudget.Value.Midpoint);
                            Assert.Equal("1 500 - 3 000 kc", dictionary.NormalizeText("1 500 - 3 000 Kč", csCzTag));
                            break;

                        case 3:
                            NormalizedField<CanonicalMoney> jpBudget = multiNormalizer.NormalizeBudget(
                                JpMockSource,
                                idx,
                                "1000円",
                                MoneyShape.Exact,
                                CurrencyIso.Usd,
                                ExtractionPath.Structural,
                                jaTag);
                            Assert.Equal("JPY", jpBudget.Value.CurrencyIso);
                            Assert.Equal(1000m, jpBudget.Value.MinAmount);
                            break;

                        default:
                            NormalizedField<CanonicalMoney> badBudget = multiNormalizer.NormalizeBudget(
                                nafezly.Id,
                                idx,
                                "$100 - 200 SAR",
                                MoneyShape.Range,
                                CurrencyIso.Usd,
                                ExtractionPath.Structural,
                                LanguageTag.Arabic);
                            Assert.Equal(MoneyShape.Unset, badBudget.Value.Shape);
                            Assert.Equal(FieldQualityStatus.Unrecoverable, badBudget.Lineage.QualityStatus);
                            if (logger.TryRecord(badBudget.Lineage))
                            {
                                Interlocked.Increment(ref driftEnqueued);
                            }

                            break;
                    }

                    ResolvedTerm singleTerm = LexiconResolver.Resolve(SemanticTerm.Performer, singleMostaql);
                    Assert.True(singleTerm.IsNative.Value);
                    ResolvedTerm multiTerm = LexiconResolver.Resolve(SemanticTerm.Performer, bothSources);
                    Assert.False(multiTerm.IsNative.Value);
                }
            })).ToArray();

            await Task.WhenAll(workers);
            await logger.FlushAsync();

            Assert.Equal(4_000, driftEnqueued);
            Assert.Equal(driftEnqueued, logger.WrittenCount + logger.DroppedCount + logger.OverflowSuppressedCount);
            Assert.Equal(0, logger.DroppedCount);
            Assert.Equal(driftEnqueued, logger.WrittenCount);

            string driftRoot = Path.Combine(tempRoot, "drift");
            string[] files = Directory.GetFiles(driftRoot, "field-drift-*.jsonl", SearchOption.AllDirectories);
            Assert.NotEmpty(files);

            long parsedLines = 0;
            foreach (string file in files)
            {
                foreach (string line in File.ReadLines(file))
                {
                    using JsonDocument doc = JsonDocument.Parse(line);
                    Assert.True(doc.RootElement.TryGetProperty("qualityStatus", out _));
                    parsedLines++;
                }
            }

            Assert.Equal(logger.WrittenCount, parsedLines);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }
}
