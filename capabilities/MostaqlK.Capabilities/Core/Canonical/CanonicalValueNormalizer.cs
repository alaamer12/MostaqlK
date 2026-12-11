using MostaqlK.Core.Conventions;
using MostaqlK.Core.Languages;
using MostaqlK.Core.Primitives;
using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Canonical;

/// <summary>
/// Inference-first, schema-drift-tolerant normalizer translating raw scraped values into
/// canonical domain representations paired with <see cref="FieldLineage"/> metadata.
/// All text normalization, domain vocabularies, and currency resolution delegate to
/// <see cref="LanguageDictionaryService"/>.
/// </summary>
public sealed class CanonicalValueNormalizer : ISourceNormalizer
{
    private static readonly FieldKey CompletionMetricFieldKey = FieldKey.From(PlainString.From("completion_metric"));

    private readonly LanguageDictionaryService _dictionary;
    private readonly LanguageTag _defaultLanguage;

    /// <summary>
    /// Shared singleton normalizer instance backed by <see cref="LanguageDictionaryService.Default"/>.
    /// </summary>
    public static CanonicalValueNormalizer Default { get; } = new(LanguageDictionaryService.Default);

    /// <summary>
    /// Initializes a <see cref="CanonicalValueNormalizer"/> backed by <paramref name="dictionary"/>
    /// and an optional <paramref name="defaultLanguage"/> (defaults to <see cref="LanguageTag.Arabic"/>,
    /// inheriting <see cref="LanguageTag.English"/> and <see cref="LanguageTag.Root"/> via the
    /// dictionary fallback chain).
    /// </summary>
    public CanonicalValueNormalizer(
        LanguageDictionaryService dictionary,
        LanguageTag? defaultLanguage = null)
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        _dictionary = dictionary;
        _defaultLanguage = defaultLanguage is { } tag && !Presence.IsBlank(tag.AsPlain()).Value
            ? tag
            : LanguageTag.Arabic;
    }

    /// <inheritdoc />
    public VersionTag Version { get; } = VersionTag.From(PlainString.From("v1"));

    /// <inheritdoc />
    public NormalizedField<CanonicalMoney> NormalizeBudget(
        SourceId source,
        SiteProjectId siteProjectId,
        PlainString? raw,
        MoneyShape expectedShape,
        CurrencyIso? defaultCurrency,
        ExtractionPath extractionPath,
        LanguageTag? language = null,
        PlainString? projectType = null,
        PlainString? renewalPeriod = null,
        TimeProvider? clock = null)
    {
        UtcTimestamp observedAtUtc = CaptureUtc(clock);
        LanguageTag effectiveLanguage = ResolveLanguage(language);
        NonEmptyString normalizedExpected = NonEmptyString.From(PlainString.From(expectedShape.ToString()));
        NonEmptyString unsetShape = NonEmptyString.From(PlainString.From(nameof(MoneyShape.Unset)));
        NonEmptyString? trimmedRaw = Presence.NullIfBlank(PlainString.From(raw?.Value));
        string? trimmedRawText = trimmedRaw?.Value;

        if (trimmedRawText is null)
        {
            return new NormalizedField<CanonicalMoney>(
                new CanonicalMoney(MoneyShape.Unset, null, null, null, null, BillingUnit.Unknown, null),
                CreateAbsentLineage(source, siteProjectId, FieldKey.Budget, normalizedExpected, unsetShape, extractionPath, observedAtUtc));
        }

        bool isHourly = MatchesBudgetMarker(PlainString.From(trimmedRawText), projectType, VocabularyCategory.HourlyMarker, effectiveLanguage);
        bool isMonthly = MatchesBudgetMarker(PlainString.From(trimmedRawText), projectType, VocabularyCategory.MonthlyMarker, effectiveLanguage);
        bool isRecurring = (renewalPeriod is { } renewalPeriodValue && !Presence.IsBlank(renewalPeriodValue).Value)
            || (!isMonthly && MatchesBudgetMarker(PlainString.From(trimmedRawText), projectType, VocabularyCategory.RecurringMarker, effectiveLanguage));

        BillingUnit unit = isHourly
            ? BillingUnit.Hourly
            : isRecurring
                ? BillingUnit.Recurring
                : isMonthly
                    ? BillingUnit.Monthly
                    : BillingUnit.Unknown;

        bool hasCurrency = _dictionary.TryResolveCurrency(
            PlainString.From(trimmedRawText),
            effectiveLanguage,
            out CurrencyIso? detectedIso,
            out PlainBool hasUnrecognizedToken,
            out PlainBool hasContradictoryCurrencies).Value;

        if (hasContradictoryCurrencies.Value)
        {
            return new NormalizedField<CanonicalMoney>(
                new CanonicalMoney(MoneyShape.Unset, null, null, null, null, BillingUnit.Unknown, trimmedRaw),
                new FieldLineage(
                    source,
                    siteProjectId,
                    FieldKey.Budget,
                    normalizedExpected,
                    unsetShape,
                    extractionPath,
                    Version,
                    FieldQualityStatus.Unrecoverable,
                    FailureCode.ParseContradictoryCurrency,
                    DiagnosticMessage.From(PlainString.From("Conflicting currency markers detected in budget text")),
                    FieldLineage.SanitizeSnippet(trimmedRaw?.AsPlain()),
                    observedAtUtc));
        }

        if (hasUnrecognizedToken.Value)
        {
            return new NormalizedField<CanonicalMoney>(
                new CanonicalMoney(MoneyShape.Unset, null, null, null, null, BillingUnit.Unknown, trimmedRaw),
                new FieldLineage(
                    source,
                    siteProjectId,
                    FieldKey.Budget,
                    normalizedExpected,
                    unsetShape,
                    extractionPath,
                    Version,
                    FieldQualityStatus.Unrecoverable,
                    FailureCode.ParseUnrecognizedCurrency,
                    DiagnosticMessage.From(PlainString.From("Unrecognized or malformed currency token detected in budget text")),
                    FieldLineage.SanitizeSnippet(trimmedRaw?.AsPlain()),
                    observedAtUtc));
        }

        CurrencyIso? explicitIso = hasCurrency && detectedIso is { } explicitBrand ? explicitBrand : null;
        CurrencyIso? fallbackIso = defaultCurrency is { } defaultBrand && !Presence.IsBlank(defaultBrand.AsPlain()).Value
            ? defaultBrand
            : null;
        CurrencyIso? resolvedIso = explicitIso ?? fallbackIso;

        DecimalRange? range = DecimalRangeParser.TryParseRange(PlainString.From(trimmedRawText));
        if (range is { } amounts)
        {
            MoneyShape shape = isHourly
                ? MoneyShape.HourlyRange
                : amounts.Min == amounts.Max
                    ? MoneyShape.Exact
                    : MoneyShape.Range;

            BillingUnit resolvedUnit = unit == BillingUnit.Unknown ? BillingUnit.Fixed : unit;
            decimal midpoint = (amounts.Min + amounts.Max) / 2m;
            NonEmptyString observedShape = NonEmptyString.From(PlainString.From(shape.ToString()));

            var value = new CanonicalMoney(
                shape,
                NonNegativeDecimal.From(PlainDecimal.From(amounts.Min)),
                NonNegativeDecimal.From(PlainDecimal.From(amounts.Max)),
                NonNegativeDecimal.From(PlainDecimal.From(midpoint)),
                resolvedIso,
                resolvedUnit,
                trimmedRaw);

            FieldLineage lineage = BuildRecoveredLineage(
                source,
                siteProjectId,
                FieldKey.Budget,
                normalizedExpected,
                observedShape,
                extractionPath,
                trimmedRaw?.AsPlain(),
                observedAtUtc);

            return new NormalizedField<CanonicalMoney>(value, lineage);
        }

        if (_dictionary.MatchesVocabulary(PlainString.From(trimmedRawText), VocabularyCategory.QualitativeBudget, effectiveLanguage).Value)
        {
            NonEmptyString observedShape = NonEmptyString.From(PlainString.From(nameof(MoneyShape.Qualitative)));
            var value = new CanonicalMoney(
                MoneyShape.Qualitative,
                null,
                null,
                null,
                explicitIso,
                unit,
                trimmedRaw);

            FieldLineage lineage = BuildRecoveredLineage(
                source,
                siteProjectId,
                FieldKey.Budget,
                normalizedExpected,
                observedShape,
                extractionPath,
                trimmedRaw?.AsPlain(),
                observedAtUtc);

            return new NormalizedField<CanonicalMoney>(value, lineage);
        }

        return new NormalizedField<CanonicalMoney>(
            new CanonicalMoney(MoneyShape.Unset, null, null, null, null, BillingUnit.Unknown, trimmedRaw),
            new FieldLineage(
                source,
                siteProjectId,
                FieldKey.Budget,
                normalizedExpected,
                unsetShape,
                extractionPath,
                Version,
                FieldQualityStatus.Unrecoverable,
                FailureCode.ParseUnrecoverableBudget,
                DiagnosticMessage.From(PlainString.From("Could not extract valid monetary range or qualitative band")),
                FieldLineage.SanitizeSnippet(trimmedRaw?.AsPlain()),
                observedAtUtc));
    }

    /// <inheritdoc />
    public NormalizedField<CanonicalQuantity> NormalizeProposalCount(
        SourceId source,
        SiteProjectId siteProjectId,
        PlainString? raw,
        NonNegativeInt? parsedCount,
        ExtractionPath extractionPath,
        LanguageTag? language = null,
        TimeProvider? clock = null)
    {
        UtcTimestamp observedAtUtc = CaptureUtc(clock);
        LanguageTag effectiveLanguage = ResolveLanguage(language);
        NonEmptyString expectedShape = NonEmptyString.From(PlainString.From(nameof(QuantityShape.Exact)));
        NonEmptyString unsetShape = NonEmptyString.From(PlainString.From(nameof(QuantityShape.Unset)));
        NonEmptyString? trimmedRaw = Presence.NullIfBlank(PlainString.From(raw?.Value));
        string? trimmedRawText = trimmedRaw?.Value;

        if (trimmedRawText is null)
        {
            if (parsedCount is { } pc)
            {
                NonNegativeDecimal count = NonNegativeDecimal.From(PlainDecimal.From(pc.Value));
                var value = new CanonicalQuantity(QuantityShape.Exact, count, count, count, null, null);
                FieldLineage lineage = BuildRecoveredLineage(
                    source,
                    siteProjectId,
                    FieldKey.ProposalCount,
                    expectedShape,
                    expectedShape,
                    extractionPath,
                    null,
                    observedAtUtc);
                return new NormalizedField<CanonicalQuantity>(value, lineage);
            }

            return new NormalizedField<CanonicalQuantity>(
                new CanonicalQuantity(QuantityShape.Unset, null, null, null, null, null),
                CreateAbsentLineage(source, siteProjectId, FieldKey.ProposalCount, expectedShape, unsetShape, extractionPath, observedAtUtc));
        }

        if (_dictionary.MatchesVocabulary(PlainString.From(trimmedRawText), VocabularyCategory.ZeroProposalMarker, effectiveLanguage).Value)
        {
            if (parsedCount is { Value: 0 })
            {
                var exactZero = new CanonicalQuantity(
                    QuantityShape.Exact,
                    NonNegativeDecimal.Zero,
                    NonNegativeDecimal.Zero,
                    NonNegativeDecimal.Zero,
                    null,
                    trimmedRaw);
                FieldLineage zeroLineage = BuildRecoveredLineage(
                    source,
                    siteProjectId,
                    FieldKey.ProposalCount,
                    expectedShape,
                    expectedShape,
                    extractionPath,
                    trimmedRaw?.AsPlain(),
                    observedAtUtc);
                return new NormalizedField<CanonicalQuantity>(exactZero, zeroLineage);
            }

            var bandValue = new CanonicalQuantity(QuantityShape.QualitativeBand, null, null, null, trimmedRaw, trimmedRaw);
            FieldLineage bandLineage = BuildRecoveredLineage(
                source,
                siteProjectId,
                FieldKey.ProposalCount,
                expectedShape,
                NonEmptyString.From(PlainString.From(nameof(QuantityShape.QualitativeBand))),
                extractionPath,
                trimmedRaw?.AsPlain(),
                observedAtUtc);
            return new NormalizedField<CanonicalQuantity>(bandValue, bandLineage);
        }

        DecimalRange? range = DecimalRangeParser.TryParseRange(PlainString.From(trimmedRawText));
        if (range is { } counts)
        {
            bool hasOpenUpperBound = trimmedRawText.Contains('+', StringComparison.Ordinal)
                || _dictionary.MatchesVocabulary(PlainString.From(trimmedRawText), VocabularyCategory.OpenRangeMarker, effectiveLanguage).Value;

            if (hasOpenUpperBound || counts.Min != counts.Max)
            {
                NonNegativeDecimal? max = hasOpenUpperBound && counts.Min == counts.Max
                    ? null
                    : NonNegativeDecimal.From(PlainDecimal.From(counts.Max));
                var coarseValue = new CanonicalQuantity(
                    QuantityShape.CoarseRange,
                    null,
                    NonNegativeDecimal.From(PlainDecimal.From(counts.Min)),
                    max,
                    null,
                    trimmedRaw);
                FieldLineage coarseLineage = BuildRecoveredLineage(
                    source,
                    siteProjectId,
                    FieldKey.ProposalCount,
                    expectedShape,
                    NonEmptyString.From(PlainString.From(nameof(QuantityShape.CoarseRange))),
                    extractionPath,
                    trimmedRaw?.AsPlain(),
                    observedAtUtc);
                return new NormalizedField<CanonicalQuantity>(coarseValue, coarseLineage);
            }

            NonNegativeDecimal exactMin = NonNegativeDecimal.From(PlainDecimal.From(counts.Min));
            var exactValue = new CanonicalQuantity(QuantityShape.Exact, exactMin, exactMin, exactMin, null, trimmedRaw);
            FieldLineage exactLineage = BuildRecoveredLineage(
                source,
                siteProjectId,
                FieldKey.ProposalCount,
                expectedShape,
                expectedShape,
                extractionPath,
                trimmedRaw?.AsPlain(),
                observedAtUtc);
            return new NormalizedField<CanonicalQuantity>(exactValue, exactLineage);
        }

        NonNegativeInt? wordCount = _dictionary.TryResolveProposalWordCount(PlainString.From(trimmedRawText), effectiveLanguage);
        if (wordCount is { } resolvedWordCount)
        {
            NonNegativeDecimal count = NonNegativeDecimal.From(PlainDecimal.From(resolvedWordCount.Value));
            var wordValue = new CanonicalQuantity(QuantityShape.Exact, count, count, count, null, trimmedRaw);
            FieldLineage wordLineage = BuildRecoveredLineage(
                source,
                siteProjectId,
                FieldKey.ProposalCount,
                expectedShape,
                expectedShape,
                extractionPath,
                trimmedRaw?.AsPlain(),
                observedAtUtc);
            return new NormalizedField<CanonicalQuantity>(wordValue, wordLineage);
        }

        if (_dictionary.MatchesVocabulary(PlainString.From(trimmedRawText), VocabularyCategory.QualitativeProposal, effectiveLanguage).Value)
        {
            var qualValue = new CanonicalQuantity(QuantityShape.QualitativeBand, null, null, null, trimmedRaw, trimmedRaw);
            FieldLineage qualLineage = BuildRecoveredLineage(
                source,
                siteProjectId,
                FieldKey.ProposalCount,
                expectedShape,
                NonEmptyString.From(PlainString.From(nameof(QuantityShape.QualitativeBand))),
                extractionPath,
                trimmedRaw?.AsPlain(),
                observedAtUtc);
            return new NormalizedField<CanonicalQuantity>(qualValue, qualLineage);
        }

        return new NormalizedField<CanonicalQuantity>(
            new CanonicalQuantity(QuantityShape.Unset, null, null, null, null, trimmedRaw),
            new FieldLineage(
                source,
                siteProjectId,
                FieldKey.ProposalCount,
                expectedShape,
                unsetShape,
                extractionPath,
                Version,
                FieldQualityStatus.Unrecoverable,
                FailureCode.ParseUnrecoverableProposalCount,
                DiagnosticMessage.From(PlainString.From("Could not extract valid proposal count or qualitative band")),
                FieldLineage.SanitizeSnippet(trimmedRaw?.AsPlain()),
                observedAtUtc));
    }

    /// <inheritdoc />
    public NormalizedField<CanonicalDuration> NormalizeDuration(
        SourceId source,
        SiteProjectId siteProjectId,
        PlainString? raw,
        DurationDays? parsedDays,
        PlainString? renewalPeriod,
        ExtractionPath extractionPath,
        LanguageTag? language = null,
        TimeProvider? clock = null)
    {
        UtcTimestamp observedAtUtc = CaptureUtc(clock);
        LanguageTag effectiveLanguage = ResolveLanguage(language);
        NonEmptyString? trimmedRaw = Presence.NullIfBlank(PlainString.From(raw?.Value));
        string? trimmedRawText = trimmedRaw?.Value;
        NonEmptyString? trimmedRenewal = Presence.NullIfBlank(PlainString.From(renewalPeriod?.Value));
        NonEmptyString unsetShape = NonEmptyString.From(PlainString.From(nameof(DurationShape.Unset)));

        if (trimmedRenewal is { } renewal)
        {
            NonEmptyString expectedRecurring = NonEmptyString.From(PlainString.From(nameof(DurationShape.RecurringPeriod)));
            var recurringValue = new CanonicalDuration(
                DurationShape.RecurringPeriod,
                parsedDays,
                parsedDays,
                renewal,
                trimmedRaw ?? renewal);
            FieldLineage recurringLineage = BuildRecoveredLineage(
                source,
                siteProjectId,
                FieldKey.Duration,
                expectedRecurring,
                expectedRecurring,
                extractionPath,
                (trimmedRaw ?? renewal).AsPlain(),
                observedAtUtc);
            return new NormalizedField<CanonicalDuration>(recurringValue, recurringLineage);
        }

        NonEmptyString expectedShape = NonEmptyString.From(PlainString.From(nameof(DurationShape.ExactDays)));
        if (trimmedRawText is null)
        {
            if (parsedDays is { } daysValue)
            {
                var value = new CanonicalDuration(DurationShape.ExactDays, daysValue, daysValue, null, null);
                FieldLineage lineage = BuildRecoveredLineage(
                    source,
                    siteProjectId,
                    FieldKey.Duration,
                    expectedShape,
                    expectedShape,
                    extractionPath,
                    null,
                    observedAtUtc);
                return new NormalizedField<CanonicalDuration>(value, lineage);
            }

            return new NormalizedField<CanonicalDuration>(
                new CanonicalDuration(DurationShape.Unset, null, null, null, null),
                CreateAbsentLineage(source, siteProjectId, FieldKey.Duration, expectedShape, unsetShape, extractionPath, observedAtUtc));
        }

        if (_dictionary.MatchesVocabulary(PlainString.From(trimmedRawText), VocabularyCategory.RecurringMarker, effectiveLanguage).Value)
        {
            var recurringValue = new CanonicalDuration(
                DurationShape.RecurringPeriod,
                parsedDays,
                parsedDays,
                trimmedRaw,
                trimmedRaw);
            FieldLineage recurringLineage = BuildRecoveredLineage(
                source,
                siteProjectId,
                FieldKey.Duration,
                expectedShape,
                NonEmptyString.From(PlainString.From(nameof(DurationShape.RecurringPeriod))),
                extractionPath,
                trimmedRaw?.AsPlain(),
                observedAtUtc);
            return new NormalizedField<CanonicalDuration>(recurringValue, recurringLineage);
        }

        DecimalRange? range = DecimalRangeParser.TryParseRange(PlainString.From(trimmedRawText));
        if (range is { } span)
        {
            if (span.Min <= 0m || span.Max <= 0m)
            {
                return new NormalizedField<CanonicalDuration>(
                    new CanonicalDuration(DurationShape.Unset, null, null, null, trimmedRaw),
                    new FieldLineage(
                        source,
                        siteProjectId,
                        FieldKey.Duration,
                        expectedShape,
                        unsetShape,
                        extractionPath,
                        Version,
                        FieldQualityStatus.Unrecoverable,
                        FailureCode.ParseUnrecoverableDuration,
                        DiagnosticMessage.From(PlainString.From("Duration must be positive")),
                        FieldLineage.SanitizeSnippet(trimmedRaw?.AsPlain()),
                        observedAtUtc));
            }

            DurationUnitScale unitScale = _dictionary.ResolveDurationUnitScale(PlainString.From(trimmedRawText), effectiveLanguage);
            PositiveInt minDays = unitScale.ConvertToDays(PositiveDecimal.From(PlainDecimal.From(span.Min)));
            PositiveInt maxDays = unitScale.ConvertToDays(PositiveDecimal.From(PlainDecimal.From(span.Max)));
            if (minDays.Value > maxDays.Value)
            {
                (minDays, maxDays) = (maxDays, minDays);
            }

            DurationDays minBrand = DurationDays.From(PlainInt.From(minDays.Value));
            DurationDays maxBrand = DurationDays.From(PlainInt.From(maxDays.Value));

            if (span.Min != span.Max)
            {
                var rangeValue = new CanonicalDuration(DurationShape.RangeDays, minBrand, maxBrand, null, trimmedRaw);
                FieldLineage rangeLineage = BuildRecoveredLineage(
                    source,
                    siteProjectId,
                    FieldKey.Duration,
                    expectedShape,
                    NonEmptyString.From(PlainString.From(nameof(DurationShape.RangeDays))),
                    extractionPath,
                    trimmedRaw?.AsPlain(),
                    observedAtUtc);
                return new NormalizedField<CanonicalDuration>(rangeValue, rangeLineage);
            }

            var exactValue = new CanonicalDuration(DurationShape.ExactDays, minBrand, minBrand, null, trimmedRaw);
            FieldLineage exactLineage = BuildRecoveredLineage(
                source,
                siteProjectId,
                FieldKey.Duration,
                expectedShape,
                expectedShape,
                extractionPath,
                trimmedRaw?.AsPlain(),
                observedAtUtc);
            return new NormalizedField<CanonicalDuration>(exactValue, exactLineage);
        }

        NonNegativeInt? wordDays = _dictionary.TryResolveDurationWordDays(PlainString.From(trimmedRawText), effectiveLanguage);
        if (wordDays is { } resolvedDays && resolvedDays.Value > 0)
        {
            DurationDays wordBrand = DurationDays.From(PlainInt.From(resolvedDays.Value));
            var wordValue = new CanonicalDuration(DurationShape.ExactDays, wordBrand, wordBrand, null, trimmedRaw);
            FieldLineage wordLineage = BuildRecoveredLineage(
                source,
                siteProjectId,
                FieldKey.Duration,
                expectedShape,
                expectedShape,
                extractionPath,
                trimmedRaw?.AsPlain(),
                observedAtUtc);
            return new NormalizedField<CanonicalDuration>(wordValue, wordLineage);
        }

        if (parsedDays is { } fallbackDays)
        {
            var fallbackValue = new CanonicalDuration(DurationShape.ExactDays, fallbackDays, fallbackDays, null, trimmedRaw);
            FieldLineage fallbackLineage = BuildRecoveredLineage(
                source,
                siteProjectId,
                FieldKey.Duration,
                expectedShape,
                expectedShape,
                extractionPath,
                trimmedRaw?.AsPlain(),
                observedAtUtc);
            return new NormalizedField<CanonicalDuration>(fallbackValue, fallbackLineage);
        }

        return new NormalizedField<CanonicalDuration>(
            new CanonicalDuration(DurationShape.Unset, null, null, null, trimmedRaw),
            new FieldLineage(
                source,
                siteProjectId,
                FieldKey.Duration,
                expectedShape,
                unsetShape,
                extractionPath,
                Version,
                FieldQualityStatus.Unrecoverable,
                FailureCode.ParseUnrecoverableDuration,
                DiagnosticMessage.From(PlainString.From("Could not extract valid duration in days or recurring period")),
                FieldLineage.SanitizeSnippet(trimmedRaw?.AsPlain()),
                observedAtUtc));
    }

    /// <inheritdoc />
    public NormalizedField<CanonicalQuantity> NormalizeCompletionMetric(
        SourceId source,
        SiteProjectId siteProjectId,
        PlainString? raw,
        QuantityShape expectedShape,
        ExtractionPath extractionPath,
        LanguageTag? language = null,
        TimeProvider? clock = null)
    {
        UtcTimestamp observedAtUtc = CaptureUtc(clock);
        LanguageTag effectiveLanguage = ResolveLanguage(language);
        NonEmptyString normalizedExpected = NonEmptyString.From(PlainString.From(expectedShape.ToString()));
        NonEmptyString unsetShape = NonEmptyString.From(PlainString.From(nameof(QuantityShape.Unset)));
        NonEmptyString? trimmedRaw = Presence.NullIfBlank(PlainString.From(raw?.Value));
        string? trimmedRawText = trimmedRaw?.Value;

        if (trimmedRawText is null)
        {
            return new NormalizedField<CanonicalQuantity>(
                new CanonicalQuantity(QuantityShape.Unset, null, null, null, null, null),
                CreateAbsentLineage(source, siteProjectId, CompletionMetricFieldKey, normalizedExpected, unsetShape, extractionPath, observedAtUtc));
        }

        if (_dictionary.MatchesVocabulary(PlainString.From(trimmedRawText), VocabularyCategory.CompletionPlaceholder, effectiveLanguage).Value)
        {
            return new NormalizedField<CanonicalQuantity>(
                new CanonicalQuantity(QuantityShape.Unset, null, null, null, null, trimmedRaw),
                new FieldLineage(
                    source,
                    siteProjectId,
                    CompletionMetricFieldKey,
                    normalizedExpected,
                    unsetShape,
                    extractionPath,
                    Version,
                    FieldQualityStatus.Absent,
                    null,
                    null,
                    FieldLineage.SanitizeSnippet(trimmedRaw?.AsPlain()),
                    observedAtUtc));
        }

        DecimalRange? range = DecimalRangeParser.TryParseRange(PlainString.From(trimmedRawText));
        if (range is { } pct)
        {
            if (pct.Min < 0m || pct.Max > 100m)
            {
                return new NormalizedField<CanonicalQuantity>(
                    new CanonicalQuantity(QuantityShape.Unset, null, null, null, null, trimmedRaw),
                    new FieldLineage(
                        source,
                        siteProjectId,
                        CompletionMetricFieldKey,
                        normalizedExpected,
                        unsetShape,
                        extractionPath,
                        Version,
                        FieldQualityStatus.Unrecoverable,
                        FailureCode.ParseUnrecoverableCompletion,
                        DiagnosticMessage.From(PlainString.From("Completion percentage must be within 0..100")),
                        FieldLineage.SanitizeSnippet(trimmedRaw?.AsPlain()),
                        observedAtUtc));
            }

            if (pct.Min == pct.Max)
            {
                NonNegativeDecimal exactPct = NonNegativeDecimal.From(PlainDecimal.From(pct.Min));
                var exactValue = new CanonicalQuantity(QuantityShape.Exact, exactPct, exactPct, exactPct, null, trimmedRaw);
                FieldLineage exactLineage = BuildRecoveredLineage(
                    source,
                    siteProjectId,
                    CompletionMetricFieldKey,
                    normalizedExpected,
                    NonEmptyString.From(PlainString.From(nameof(QuantityShape.Exact))),
                    extractionPath,
                    trimmedRaw?.AsPlain(),
                    observedAtUtc);
                return new NormalizedField<CanonicalQuantity>(exactValue, exactLineage);
            }

            var rangeValue = new CanonicalQuantity(
                QuantityShape.CoarseRange,
                null,
                NonNegativeDecimal.From(PlainDecimal.From(pct.Min)),
                NonNegativeDecimal.From(PlainDecimal.From(pct.Max)),
                null,
                trimmedRaw);
            FieldLineage rangeLineage = BuildRecoveredLineage(
                source,
                siteProjectId,
                CompletionMetricFieldKey,
                normalizedExpected,
                NonEmptyString.From(PlainString.From(nameof(QuantityShape.CoarseRange))),
                extractionPath,
                trimmedRaw?.AsPlain(),
                observedAtUtc);
            return new NormalizedField<CanonicalQuantity>(rangeValue, rangeLineage);
        }

        if (_dictionary.MatchesVocabulary(PlainString.From(trimmedRawText), VocabularyCategory.QualitativeCompletion, effectiveLanguage).Value)
        {
            var qualValue = new CanonicalQuantity(QuantityShape.QualitativeBand, null, null, null, trimmedRaw, trimmedRaw);
            FieldLineage qualLineage = BuildRecoveredLineage(
                source,
                siteProjectId,
                CompletionMetricFieldKey,
                normalizedExpected,
                NonEmptyString.From(PlainString.From(nameof(QuantityShape.QualitativeBand))),
                extractionPath,
                trimmedRaw?.AsPlain(),
                observedAtUtc);
            return new NormalizedField<CanonicalQuantity>(qualValue, qualLineage);
        }

        return new NormalizedField<CanonicalQuantity>(
            new CanonicalQuantity(QuantityShape.Unset, null, null, null, null, trimmedRaw),
            new FieldLineage(
                source,
                siteProjectId,
                CompletionMetricFieldKey,
                normalizedExpected,
                unsetShape,
                extractionPath,
                Version,
                FieldQualityStatus.Unrecoverable,
                FailureCode.ParseUnrecoverableCompletion,
                DiagnosticMessage.From(PlainString.From("Could not extract completion percentage or qualitative band")),
                FieldLineage.SanitizeSnippet(trimmedRaw?.AsPlain()),
                observedAtUtc));
    }

    private LanguageTag ResolveLanguage(LanguageTag? language) =>
        language is { } tag && !Presence.IsBlank(tag.AsPlain()).Value ? tag : _defaultLanguage;

    private bool MatchesBudgetMarker(
        PlainString raw,
        PlainString? projectType,
        VocabularyCategory category,
        LanguageTag language) =>
        _dictionary.MatchesVocabulary(raw, category, language).Value
        || (projectType is { } typedProjectType
            && !Presence.IsBlank(typedProjectType).Value
            && _dictionary.MatchesVocabulary(typedProjectType, category, language).Value);

    private static UtcTimestamp CaptureUtc(TimeProvider? clock) =>
        UtcTimestamp.Now(clock);

    private FieldLineage CreateAbsentLineage(
        SourceId source,
        SiteProjectId siteProjectId,
        FieldKey fieldKey,
        NonEmptyString expectedShape,
        NonEmptyString observedShape,
        ExtractionPath extractionPath,
        UtcTimestamp observedAtUtc) =>
        new(
            source,
            siteProjectId,
            fieldKey,
            expectedShape,
            observedShape,
            extractionPath,
            Version,
            FieldQualityStatus.Absent,
            null,
            null,
            null,
            observedAtUtc);

    private FieldLineage BuildRecoveredLineage(
        SourceId source,
        SiteProjectId siteProjectId,
        FieldKey fieldKey,
        NonEmptyString expectedShape,
        NonEmptyString observedShape,
        ExtractionPath extractionPath,
        PlainString? raw,
        UtcTimestamp observedAtUtc)
    {
        string extractionPathString = extractionPath.ToWire().Value;
        bool shapeChanged = !string.Equals(observedShape.Value, expectedShape.Value, StringComparison.OrdinalIgnoreCase);
        bool usedInference = extractionPath == ExtractionPath.Inference;

        if (!shapeChanged && !usedInference)
        {
            return new FieldLineage(
                source,
                siteProjectId,
                fieldKey,
                expectedShape,
                observedShape,
                extractionPath,
                Version,
                FieldQualityStatus.Valid,
                null,
                null,
                FieldLineage.SanitizeSnippet(raw),
                observedAtUtc);
        }

        FailureCode failureCode = shapeChanged
            ? FailureCode.DriftShapeChanged
            : FailureCode.DriftExtractionInference;
        DiagnosticMessage note = DiagnosticMessage.From(PlainString.From(
            $"Expected {expectedShape}, observed {observedShape}; recovered via {extractionPathString}"));

        return new FieldLineage(
            source,
            siteProjectId,
            fieldKey,
            expectedShape,
            observedShape,
            extractionPath,
            Version,
            FieldQualityStatus.InferredDrift,
            failureCode,
            note,
            FieldLineage.SanitizeSnippet(raw),
            observedAtUtc);
    }
}
