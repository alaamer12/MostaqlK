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

    private static NonEmptyString Ne(string raw) => NonEmptyString.From(PlainString.From(raw));
    private static NonNegativeInt Nni(int raw) => NonNegativeInt.From(PlainInt.From(raw));
    private static PositiveDecimal Pd(decimal raw) => PositiveDecimal.From(PlainDecimal.From(raw));

    private static LanguagePack CreateCzechPack(LanguageTag tag) =>
        new(
            tag: tag,
            vocabularies: new Dictionary<VocabularyCategory, IReadOnlyList<NonEmptyString>>
            {
                [VocabularyCategory.QualitativeBudget] = [Ne("dohodou"), Ne("dle dohody")],
                [VocabularyCategory.HourlyMarker] = [Ne("/hod"), Ne("za hodinu")],
                [VocabularyCategory.RecurringMarker] = [Ne("pravidelne"), Ne("mesicne")],
                [VocabularyCategory.ZeroProposalMarker] = [Ne("zadne nabidky")],
                [VocabularyCategory.QualitativeProposal] = [Ne("malo"), Ne("stredne")],
                [VocabularyCategory.CompletionPlaceholder] = [Ne("neuvedeno")],
                [VocabularyCategory.QualitativeCompletion] = [Ne("vyborny"), Ne("velmi dobry")],
                [VocabularyCategory.OpenRangeMarker] = [Ne("vice nez"), Ne("mene nez")],
            },
            currencyTokens: new Dictionary<NonEmptyString, CurrencyIso>
            {
                [Ne("kč")] = CurrencyIso.From(PlainString.From("CZK")),
                [Ne("kc")] = CurrencyIso.From(PlainString.From("CZK")),
                [Ne("czk")] = CurrencyIso.From(PlainString.From("CZK")),
                [Ne("korun")] = CurrencyIso.From(PlainString.From("CZK")),
            },
            proposalWordCounts: new Dictionary<NonEmptyString, LexicalNumericRule>
            {
                [Ne("jedna nabidka")] = new(Nni(1)),
                [Ne("dve nabidky")] = new(Nni(2)),
            },
            durationWordDays: new Dictionary<NonEmptyString, LexicalNumericRule>
            {
                [Ne("jeden den")] = new(Nni(1)),
                [Ne("dva dny")] = new(Nni(2)),
            },
            durationUnitScales: new Dictionary<NonEmptyString, DurationUnitScale>
            {
                [Ne("tyden")] = DurationUnitScale.FromDays(Pd(7m)),
                [Ne("tydny")] = DurationUnitScale.FromDays(Pd(7m)),
                [Ne("tydnu")] = DurationUnitScale.FromDays(Pd(7m)),
                [Ne("mesic")] = DurationUnitScale.FromDays(Pd(30m)),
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
            CzechMockSource, SiteProjectId.From(PlainLong.From(1)), PlainString.From("1 500 - 3 000 Kč"), MoneyShape.Range, czk, ExtractionPath.Structural);
        Assert.Equal(MoneyShape.Range, range.Value.Shape);
        Assert.Equal(1500m, range.Value.MinAmount?.Value);
        Assert.Equal(3000m, range.Value.MaxAmount?.Value);
        Assert.Equal(2250m, range.Value.Midpoint?.Value);
        Assert.Equal("CZK", range.Value.Currency?.ToString());
        Assert.Equal(czk, range.Value.Currency);
        Assert.Equal(BillingUnit.Fixed, range.Value.Unit);
        Assert.Equal(FieldQualityStatus.Valid, range.Lineage.QualityStatus);

        NormalizedField<CanonicalMoney> qualValid = normalizer.NormalizeBudget(
            CzechMockSource, SiteProjectId.From(PlainLong.From(2)), PlainString.From("Dohodou"), MoneyShape.Qualitative, czk, ExtractionPath.Structural);
        Assert.Equal(MoneyShape.Qualitative, qualValid.Value.Shape);
        Assert.Equal(FieldQualityStatus.Valid, qualValid.Lineage.QualityStatus);

        NormalizedField<CanonicalMoney> qualDrift = normalizer.NormalizeBudget(
            CzechMockSource, SiteProjectId.From(PlainLong.From(3)), PlainString.From("Dohodou"), MoneyShape.Range, czk, ExtractionPath.Structural);
        Assert.Equal(MoneyShape.Qualitative, qualDrift.Value.Shape);
        Assert.Equal(FieldQualityStatus.InferredDrift, qualDrift.Lineage.QualityStatus);
        Assert.Equal(FailureCode.DriftShapeChanged, qualDrift.Lineage.TypedFailureCode);

        NormalizedField<CanonicalMoney> hourly = normalizer.NormalizeBudget(
            CzechMockSource, SiteProjectId.From(PlainLong.From(4)), PlainString.From("250 Kč/hod"), MoneyShape.HourlyRange, czk, ExtractionPath.Structural);
        Assert.Equal(MoneyShape.HourlyRange, hourly.Value.Shape);
        Assert.Equal(250m, hourly.Value.MinAmount?.Value);
        Assert.Equal(250m, hourly.Value.MaxAmount?.Value);
        Assert.Equal("CZK", hourly.Value.Currency?.ToString());
        Assert.Equal(BillingUnit.Hourly, hourly.Value.Unit);
        Assert.Equal(FieldQualityStatus.Valid, hourly.Lineage.QualityStatus);

        NormalizedField<CanonicalMoney> recurring = normalizer.NormalizeBudget(
            CzechMockSource, SiteProjectId.From(PlainLong.From(5)), PlainString.From("12 000 CZK pravidelně"), MoneyShape.Exact, czk, ExtractionPath.Structural);
        Assert.Equal(MoneyShape.Exact, recurring.Value.Shape);
        Assert.Equal(12000m, recurring.Value.MinAmount?.Value);
        Assert.Equal("CZK", recurring.Value.Currency?.ToString());
        Assert.Equal(BillingUnit.Recurring, recurring.Value.Unit);

        NormalizedField<CanonicalQuantity> completion = normalizer.NormalizeCompletionMetric(
            CzechMockSource, SiteProjectId.From(PlainLong.From(6)), PlainString.From("Výborný"), QuantityShape.QualitativeBand, ExtractionPath.Structural);
        Assert.Equal(QuantityShape.QualitativeBand, completion.Value.Shape);
        Assert.Equal("Výborný", completion.Value.BandLabel?.Value);
        Assert.Equal(FieldQualityStatus.Valid, completion.Lineage.QualityStatus);

        NormalizedField<CanonicalQuantity> completionPlaceholder = normalizer.NormalizeCompletionMetric(
            CzechMockSource, SiteProjectId.From(PlainLong.From(7)), PlainString.From("Neuvedeno"), QuantityShape.Exact, ExtractionPath.Structural);
        Assert.Equal(QuantityShape.Unset, completionPlaceholder.Value.Shape);
        Assert.Equal(FieldQualityStatus.Absent, completionPlaceholder.Lineage.QualityStatus);

        NormalizedField<CanonicalQuantity> proposals = normalizer.NormalizeProposalCount(
            CzechMockSource, SiteProjectId.From(PlainLong.From(8)), PlainString.From("5 - 10 nabídek"), null, ExtractionPath.Structural);
        Assert.Equal(QuantityShape.CoarseRange, proposals.Value.Shape);
        Assert.Equal(5m, proposals.Value.RangeMin?.Value);
        Assert.Equal(10m, proposals.Value.RangeMax?.Value);
        Assert.Equal(FieldQualityStatus.InferredDrift, proposals.Lineage.QualityStatus);

        NormalizedField<CanonicalQuantity> zeroProposals = normalizer.NormalizeProposalCount(
            CzechMockSource, SiteProjectId.From(PlainLong.From(9)), PlainString.From("Žádné nabídky"), NonNegativeInt.Zero, ExtractionPath.Structural);
        Assert.Equal(QuantityShape.Exact, zeroProposals.Value.Shape);
        Assert.Equal(0m, zeroProposals.Value.ExactValue?.Value);
        Assert.Equal(FieldQualityStatus.Valid, zeroProposals.Lineage.QualityStatus);

        NormalizedField<CanonicalQuantity> qualProposals = normalizer.NormalizeProposalCount(
            CzechMockSource, SiteProjectId.From(PlainLong.From(10)), PlainString.From("Málo"), null, ExtractionPath.Structural);
        Assert.Equal(QuantityShape.QualitativeBand, qualProposals.Value.Shape);

        NormalizedField<CanonicalQuantity> openRangeProposals = normalizer.NormalizeProposalCount(
            CzechMockSource, SiteProjectId.From(PlainLong.From(11)), PlainString.From("více než 5 nabídek"), null, ExtractionPath.Structural);
        Assert.Equal(QuantityShape.CoarseRange, openRangeProposals.Value.Shape);
        Assert.Equal(5m, openRangeProposals.Value.RangeMin?.Value);
        Assert.Null(openRangeProposals.Value.RangeMax);

        NormalizedField<CanonicalQuantity> singleWordProposal = normalizer.NormalizeProposalCount(
            CzechMockSource, SiteProjectId.From(PlainLong.From(12)), PlainString.From("jedna nabídka"), null, ExtractionPath.Structural);
        Assert.Equal(QuantityShape.Exact, singleWordProposal.Value.Shape);
        Assert.Equal(1m, singleWordProposal.Value.ExactValue?.Value);

        NormalizedField<CanonicalDuration> twoWeeks = normalizer.NormalizeDuration(
            CzechMockSource, SiteProjectId.From(PlainLong.From(13)), PlainString.From("2 týdny"), null, null, ExtractionPath.Structural, csCzTag);
        Assert.Equal(DurationShape.ExactDays, twoWeeks.Value.Shape);
        Assert.Equal(14, twoWeeks.Value.MinDays?.Primitive.Value);

        NormalizedField<CanonicalDuration> twoDaysWords = normalizer.NormalizeDuration(
            CzechMockSource, SiteProjectId.From(PlainLong.From(14)), PlainString.From("dva dny"), null, null, ExtractionPath.Structural, csCzTag);
        Assert.Equal(DurationShape.ExactDays, twoDaysWords.Value.Shape);
        Assert.Equal(2, twoDaysWords.Value.MinDays?.Primitive.Value);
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

            Assert.Equal("istanbul", TextNormalization.CanonicalKey(PlainString.From("  ISTANBUL ")).Value);
            Assert.Equal("diyarbakir", LanguageDictionaryService.Default.NormalizeText(PlainString.From("DİYARBAKIR"), LanguageTag.English).Value);
            Assert.Equal("isparta", LanguageDictionaryService.Default.NormalizeText(PlainString.From("ISPARTA"), LanguageTag.English).Value);
            Assert.Equal("ısparta", LanguageDictionaryService.Default.NormalizeText(PlainString.From("ısparta"), LanguageTag.English).Value);
            Assert.Equal("i", LanguageDictionaryService.Default.NormalizeText(PlainString.From("İ"), LanguageTag.English).Value);

            NormalizedField<CanonicalMoney> usdBudget = CanonicalValueNormalizer.Default.NormalizeBudget(
                CzechMockSource,
                SiteProjectId.From(PlainLong.From(42)),
                PlainString.From("500 USD"),
                MoneyShape.Exact,
                CurrencyIso.Sar,
                ExtractionPath.Structural,
                LanguageTag.English);

            Assert.Equal(MoneyShape.Exact, usdBudget.Value.Shape);
            Assert.Equal(500m, usdBudget.Value.MinAmount?.Value);
            Assert.Equal("USD", usdBudget.Value.Currency?.ToString());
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

        Assert.Equal("strasse / gross", dict.NormalizeText(PlainString.From("Straße / Groß"), LanguageTag.From(PlainString.From("de-DE"))).Value);
        Assert.Equal("a bientot / tres urgent", dict.NormalizeText(PlainString.From("À bientôt / très urgent"), LanguageTag.From(PlainString.From("fr-FR"))).Value);

        NormalizedField<CanonicalMoney> germanBudget = CanonicalValueNormalizer.Default.NormalizeBudget(
            DeMockSource,
            SiteProjectId.From(PlainLong.From(10)),
            PlainString.From("2\u00A0500 €"),
            MoneyShape.Exact,
            CurrencyIso.Usd,
            ExtractionPath.Structural,
            LanguageTag.From(PlainString.From("de-DE")));

        Assert.Equal(MoneyShape.Exact, germanBudget.Value.Shape);
        Assert.Equal(2500m, germanBudget.Value.MinAmount?.Value);
        Assert.Equal(2500m, germanBudget.Value.MaxAmount?.Value);
        Assert.Equal("EUR", germanBudget.Value.Currency?.ToString());
        Assert.Equal(BillingUnit.Fixed, germanBudget.Value.Unit);
        Assert.Equal(FieldQualityStatus.Valid, germanBudget.Lineage.QualityStatus);
    }

    [Fact]
    public void Multiscript_unicode_digits_and_japanese_yen_pack_normalize_accurately()
    {
        NormalizedField<CanonicalMoney> devanagari = CanonicalValueNormalizer.Default.NormalizeBudget(
            CzechMockSource, SiteProjectId.From(PlainLong.From(1)), PlainString.From("१०० - २५० USD"), MoneyShape.Range, CurrencyIso.Sar, ExtractionPath.Structural);
        Assert.Equal(MoneyShape.Range, devanagari.Value.Shape);
        Assert.Equal(100m, devanagari.Value.MinAmount?.Value);
        Assert.Equal(250m, devanagari.Value.MaxAmount?.Value);
        Assert.Equal("USD", devanagari.Value.Currency?.ToString());

        NormalizedField<CanonicalMoney> thai = CanonicalValueNormalizer.Default.NormalizeBudget(
            CzechMockSource, SiteProjectId.From(PlainLong.From(2)), PlainString.From("๕๐๐ USD"), MoneyShape.Exact, CurrencyIso.Sar, ExtractionPath.Structural);
        Assert.Equal(MoneyShape.Exact, thai.Value.Shape);
        Assert.Equal(500m, thai.Value.MinAmount?.Value);
        Assert.Equal("USD", thai.Value.Currency?.ToString());

        NormalizedField<CanonicalMoney> persian = CanonicalValueNormalizer.Default.NormalizeBudget(
            CzechMockSource, SiteProjectId.From(PlainLong.From(3)), PlainString.From("۱۰۰ - ۲۵۰"), MoneyShape.Range, CurrencyIso.Usd, ExtractionPath.Structural);
        Assert.Equal(MoneyShape.Range, persian.Value.Shape);
        Assert.Equal(100m, persian.Value.MinAmount?.Value);
        Assert.Equal(250m, persian.Value.MaxAmount?.Value);
        Assert.Equal("USD", persian.Value.Currency?.ToString());

        NormalizedField<CanonicalMoney> arabicIndic = CanonicalValueNormalizer.Default.NormalizeBudget(
            CzechMockSource, SiteProjectId.From(PlainLong.From(4)), PlainString.From("١٠٠ - ٢٥٠ $"), MoneyShape.Range, CurrencyIso.Sar, ExtractionPath.Structural);
        Assert.Equal(MoneyShape.Range, arabicIndic.Value.Shape);
        Assert.Equal(100m, arabicIndic.Value.MinAmount?.Value);
        Assert.Equal(250m, arabicIndic.Value.MaxAmount?.Value);
        Assert.Equal("USD", arabicIndic.Value.Currency?.ToString());

        NormalizedField<CanonicalMoney> fullwidth = CanonicalValueNormalizer.Default.NormalizeBudget(
            CzechMockSource, SiteProjectId.From(PlainLong.From(5)), PlainString.From("１０００ EUR"), MoneyShape.Exact, CurrencyIso.Usd, ExtractionPath.Structural);
        Assert.Equal(MoneyShape.Exact, fullwidth.Value.Shape);
        Assert.Equal(1000m, fullwidth.Value.MinAmount?.Value);
        Assert.Equal("EUR", fullwidth.Value.Currency?.ToString());

        LanguageTag jaTag = LanguageTag.From(PlainString.From("ja"));
        CurrencyIso jpy = CurrencyIso.From(PlainString.From("JPY"));
        var jpPack = new LanguagePack(
            tag: jaTag,
            currencyTokens: new Dictionary<NonEmptyString, CurrencyIso>
            {
                [Ne("円")] = jpy,
                [Ne("jpy")] = jpy,
            });
        var jpNormalizer = new CanonicalValueNormalizer(LanguageDictionaryService.Default.WithPacks(jpPack), jaTag);

        NormalizedField<CanonicalMoney> japanese = jpNormalizer.NormalizeBudget(
            JpMockSource, SiteProjectId.From(PlainLong.From(6)), PlainString.From("1000円"), MoneyShape.Exact, CurrencyIso.Usd, ExtractionPath.Structural);
        Assert.Equal(MoneyShape.Exact, japanese.Value.Shape);
        Assert.Equal(1000m, japanese.Value.MinAmount?.Value);
        Assert.Equal("JPY", japanese.Value.Currency?.ToString());
        Assert.Equal(jpy, japanese.Value.Currency);
    }

    [Fact]
    public void Adversarial_bidi_controls_and_100kb_overflow_inputs_stay_bounded_and_fast()
    {
        string bidiWrapped = "\u200F\u202A\uFEFF\u200B  100\r\n\t - \u200E250\u202D USD \u202C\u200F";
        NormalizedField<CanonicalMoney> bidiResult = CanonicalValueNormalizer.Default.NormalizeBudget(
            CzechMockSource, SiteProjectId.From(PlainLong.From(1)), PlainString.From(bidiWrapped), MoneyShape.Range, CurrencyIso.Usd, ExtractionPath.Structural);

        Assert.Equal(MoneyShape.Range, bidiResult.Value.Shape);
        Assert.Equal(100m, bidiResult.Value.MinAmount?.Value);
        Assert.Equal(250m, bidiResult.Value.MaxAmount?.Value);
        Assert.Equal("USD", bidiResult.Value.Currency?.ToString());
        Assert.Equal(FieldQualityStatus.Valid, bidiResult.Lineage.QualityStatus);
        Assert.NotNull(bidiResult.Lineage.RawSnippet);
        Assert.DoesNotContain('\r', bidiResult.Lineage.RawSnippet.Value.Value);
        Assert.DoesNotContain('\n', bidiResult.Lineage.RawSnippet.Value.Value);
        Assert.DoesNotContain('\t', bidiResult.Lineage.RawSnippet.Value.Value);

        Assert.Equal(
            "100 - 250 usd",
            LanguageDictionaryService.Default.NormalizeText(PlainString.From(bidiWrapped), LanguageTag.English).Value);

        string pathological = new string('a', 100_000) + " $$$ " + new string('9', 40);
        var sw = Stopwatch.StartNew();
        NormalizedField<CanonicalMoney> overflowResult = CanonicalValueNormalizer.Default.NormalizeBudget(
            CzechMockSource, SiteProjectId.From(PlainLong.From(2)), PlainString.From(pathological), MoneyShape.Range, CurrencyIso.Usd, ExtractionPath.Structural);
        sw.Stop();

        Assert.True(sw.ElapsedMilliseconds < 500, $"Pathological normalization took {sw.ElapsedMilliseconds} ms");
        Assert.Equal(MoneyShape.Unset, overflowResult.Value.Shape);
        Assert.Equal(FieldQualityStatus.Unrecoverable, overflowResult.Lineage.QualityStatus);
        Assert.Equal(FailureCode.ParseUnrecoverableBudget, overflowResult.Lineage.TypedFailureCode);
        Assert.NotNull(overflowResult.Lineage.RawSnippet);
        Assert.True(overflowResult.Lineage.RawSnippet!.Value.Value.Length <= 120);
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
                currencyTokens: new Dictionary<NonEmptyString, CurrencyIso>
                {
                    [Ne("円")] = jpy,
                    [Ne("jpy")] = jpy,
                }));

        var multiNormalizer = new CanonicalValueNormalizer(dictionary, LanguageTag.Arabic);
        ISourceDescriptor mostaql = MostaqlSource.Instance;
        ISourceDescriptor nafezly = NafezlySource.Instance;
        ISourceDescriptor[] singleMostaql = [mostaql];
        ISourceDescriptor[] bothSources = [mostaql, nafezly];

        string tempRoot = Path.Combine(Path.GetTempPath(), "mostaqlk-stress-" + Guid.NewGuid().ToString("N"));
        var loggerOptions = new FieldDriftLoggerOptions(
            maxBytesPerFile: PositiveInt.From(PlainInt.From(5 * 1024 * 1024)),
            maxFilesPerDay: PositiveInt.From(PlainInt.From(20)),
            retentionDays: PositiveInt.From(PlainInt.From(7)),
            channelCapacity: PositiveInt.From(PlainInt.From(16_384)));

        const int totalIterations = 10_000;
        const int workerCount = 10;
        int driftEnqueued = 0;

        try
        {
            await using var logger = new FieldDriftLogger(FilePathBrand.From(PlainString.From(tempRoot)), loggerOptions);

            Task[] workers = Enumerable.Range(0, workerCount).Select(workerId => Task.Run(() =>
            {
                int perWorker = totalIterations / workerCount;
                for (int j = 0; j < perWorker; j++)
                {
                    int idx = (workerId * perWorker) + j;
                    SiteProjectId siteId = SiteProjectId.From(PlainLong.From(idx + 1));
                    switch (idx % 5)
                    {
                        case 0:
                            NormalizedField<CanonicalMoney> mostaqlBudget = multiNormalizer.NormalizeBudget(
                                mostaql.Id,
                                siteId,
                                PlainString.From("100 - 250 ر.س"),
                                MoneyShape.Range,
                                CurrencyIso.Usd,
                                ExtractionPath.Structural,
                                LanguageTag.Arabic);
                            Assert.Equal(MoneyShape.Range, mostaqlBudget.Value.Shape);
                            Assert.Equal(175m, mostaqlBudget.Value.Midpoint?.Value);
                            Assert.Equal("SAR", mostaqlBudget.Value.Currency?.ToString());
                            Assert.False(logger.TryRecord(mostaqlBudget.Lineage).Value);
                            break;

                        case 1:
                            NormalizedField<CanonicalMoney> nafezlyDrift = multiNormalizer.NormalizeBudget(
                                nafezly.Id,
                                siteId,
                                PlainString.From("$500"),
                                MoneyShape.Range,
                                CurrencyIso.Usd,
                                ExtractionPath.Inference,
                                LanguageTag.Arabic);
                            Assert.Equal(MoneyShape.Exact, nafezlyDrift.Value.Shape);
                            Assert.Equal(FieldQualityStatus.InferredDrift, nafezlyDrift.Lineage.QualityStatus);
                            if (logger.TryRecord(nafezlyDrift.Lineage).Value)
                            {
                                Interlocked.Increment(ref driftEnqueued);
                            }

                            break;

                        case 2:
                            NormalizedField<CanonicalMoney> czBudget = multiNormalizer.NormalizeBudget(
                                CzechMockSource,
                                siteId,
                                PlainString.From("1 500 - 3 000 Kč"),
                                MoneyShape.Range,
                                czk,
                                ExtractionPath.Structural,
                                csCzTag);
                            Assert.Equal("CZK", czBudget.Value.Currency?.ToString());
                            Assert.Equal(2250m, czBudget.Value.Midpoint?.Value);
                            Assert.Equal("1 500 - 3 000 kc", dictionary.NormalizeText(PlainString.From("1 500 - 3 000 Kč"), csCzTag).Value);
                            break;

                        case 3:
                            NormalizedField<CanonicalMoney> jpBudget = multiNormalizer.NormalizeBudget(
                                JpMockSource,
                                siteId,
                                PlainString.From("1000円"),
                                MoneyShape.Exact,
                                CurrencyIso.Usd,
                                ExtractionPath.Structural,
                                jaTag);
                            Assert.Equal("JPY", jpBudget.Value.Currency?.ToString());
                            Assert.Equal(1000m, jpBudget.Value.MinAmount?.Value);
                            break;

                        default:
                            NormalizedField<CanonicalMoney> badBudget = multiNormalizer.NormalizeBudget(
                                nafezly.Id,
                                siteId,
                                PlainString.From("$100 - 200 SAR"),
                                MoneyShape.Range,
                                CurrencyIso.Usd,
                                ExtractionPath.Structural,
                                LanguageTag.Arabic);
                            Assert.Equal(MoneyShape.Unset, badBudget.Value.Shape);
                            Assert.Equal(FieldQualityStatus.Unrecoverable, badBudget.Lineage.QualityStatus);
                            if (logger.TryRecord(badBudget.Lineage).Value)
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
            Assert.Equal(driftEnqueued, logger.WrittenCount.Value + logger.DroppedCount.Value + logger.OverflowSuppressedCount.Value);
            Assert.Equal(0, logger.DroppedCount.Value);
            Assert.Equal(driftEnqueued, logger.WrittenCount.Value);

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

            Assert.Equal(logger.WrittenCount.Value, parsedLines);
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
