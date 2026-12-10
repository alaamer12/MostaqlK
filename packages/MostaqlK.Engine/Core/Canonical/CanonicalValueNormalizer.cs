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
        _defaultLanguage = defaultLanguage is { } tag && !Presence.IsBlank(tag.ToString())
            ? tag
            : LanguageTag.Arabic;
    }

    /// <inheritdoc />
    public string Version => "v1";

    /// <inheritdoc />
    public NormalizedField<CanonicalMoney> NormalizeBudget(
        SourceId source,
        long siteProjectId,
        string? raw,
        string expectedShape,
        string defaultCurrencyIso,
        string extractionPath,
        string? projectType = null,
        string? renewalPeriod = null,
        TimeProvider? clock = null)
    {
        MoneyShape parsedExpected = CanonicalEnum.TryParseOrDefault(expectedShape, MoneyShape.Range, ignoreCase: true);
        CurrencyIso? parsedCurrency = CurrencyIso.TryFrom(PlainString.From(defaultCurrencyIso), out CurrencyIso currency)
            ? currency
            : null;
        ExtractionPath parsedPath = CanonicalEnum.TryParseOrDefault(extractionPath, ExtractionPath.Unknown, ignoreCase: true);

        return NormalizeBudget(
            source,
            siteProjectId,
            raw,
            parsedExpected,
            parsedCurrency,
            parsedPath,
            language: null,
            projectType,
            renewalPeriod,
            clock);
    }

    /// <inheritdoc />
    public NormalizedField<CanonicalMoney> NormalizeBudget(
        SourceId source,
        long siteProjectId,
        string? raw,
        MoneyShape expectedShape,
        CurrencyIso? defaultCurrency,
        ExtractionPath extractionPath,
        LanguageTag? language = null,
        string? projectType = null,
        string? renewalPeriod = null,
        TimeProvider? clock = null)
    {
        DateTimeOffset observedAtUtc = CaptureUtc(clock);
        LanguageTag effectiveLanguage = ResolveLanguage(language);
        string normalizedPath = extractionPath.ToWire().Value;
        string normalizedExpected = expectedShape.ToString();
        string? trimmedRaw = Presence.NullIfBlank(raw);

        if (trimmedRaw is null)
        {
            return new NormalizedField<CanonicalMoney>(
                new CanonicalMoney(MoneyShape.Unset, null, null, null, null, BillingUnit.Unknown, null),
                CreateAbsentLineage(source, siteProjectId, FieldKey.Budget, normalizedExpected, nameof(MoneyShape.Unset), normalizedPath, observedAtUtc));
        }

        bool isHourly = MatchesBudgetMarker(trimmedRaw, projectType, VocabularyCategory.HourlyMarker, effectiveLanguage);
        bool isMonthly = MatchesBudgetMarker(trimmedRaw, projectType, VocabularyCategory.MonthlyMarker, effectiveLanguage);
        bool isRecurring = !Presence.IsBlank(renewalPeriod)
            || (!isMonthly && MatchesBudgetMarker(trimmedRaw, projectType, VocabularyCategory.RecurringMarker, effectiveLanguage));

        BillingUnit unit = isHourly
            ? BillingUnit.Hourly
            : isRecurring
                ? BillingUnit.Recurring
                : isMonthly
                    ? BillingUnit.Monthly
                    : BillingUnit.Unknown;

        bool hasCurrency = _dictionary.TryResolveCurrency(
            trimmedRaw,
            effectiveLanguage,
            out CurrencyIso? detectedIso,
            out bool hasUnrecognizedToken,
            out bool hasContradictoryCurrencies);

        if (hasContradictoryCurrencies)
        {
            return new NormalizedField<CanonicalMoney>(
                new CanonicalMoney(MoneyShape.Unset, null, null, null, null, BillingUnit.Unknown, trimmedRaw),
                new FieldLineage(
                    source,
                    siteProjectId,
                    FieldKey.Budget.ToString(),
                    normalizedExpected,
                    nameof(MoneyShape.Unset),
                    normalizedPath,
                    Version,
                    FieldQualityStatus.Unrecoverable,
                    FailureCode.ParseContradictoryCurrency.ToString(),
                    "Conflicting currency markers detected in budget text",
                    FieldLineage.SanitizeSnippet(trimmedRaw),
                    observedAtUtc));
        }

        if (hasUnrecognizedToken)
        {
            return new NormalizedField<CanonicalMoney>(
                new CanonicalMoney(MoneyShape.Unset, null, null, null, null, BillingUnit.Unknown, trimmedRaw),
                new FieldLineage(
                    source,
                    siteProjectId,
                    FieldKey.Budget.ToString(),
                    normalizedExpected,
                    nameof(MoneyShape.Unset),
                    normalizedPath,
                    Version,
                    FieldQualityStatus.Unrecoverable,
                    FailureCode.ParseUnrecognizedCurrency.ToString(),
                    "Unrecognized or malformed currency token detected in budget text",
                    FieldLineage.SanitizeSnippet(trimmedRaw),
                    observedAtUtc));
        }

        string? explicitIso = hasCurrency && detectedIso is { } explicitBrand ? explicitBrand.ToString() : null;
        string? fallbackIso = defaultCurrency is { } defaultBrand && !Presence.IsBlank(defaultBrand.ToString())
            ? defaultBrand.ToString()
            : null;
        string? resolvedIso = explicitIso ?? fallbackIso;

        DecimalRange? range = DecimalRangeParser.TryParseRange(trimmedRaw);
        if (range is { } amounts)
        {
            MoneyShape shape = isHourly
                ? MoneyShape.HourlyRange
                : amounts.Min == amounts.Max
                    ? MoneyShape.Exact
                    : MoneyShape.Range;

            BillingUnit resolvedUnit = unit == BillingUnit.Unknown ? BillingUnit.Fixed : unit;
            decimal midpoint = (amounts.Min + amounts.Max) / 2m;
            string observedShape = shape.ToString();

            var value = new CanonicalMoney(
                shape,
                amounts.Min,
                amounts.Max,
                midpoint,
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
                trimmedRaw,
                observedAtUtc);

            return new NormalizedField<CanonicalMoney>(value, lineage);
        }

        if (_dictionary.MatchesVocabulary(trimmedRaw, VocabularyCategory.QualitativeBudget, effectiveLanguage))
        {
            string observedShape = nameof(MoneyShape.Qualitative);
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
                trimmedRaw,
                observedAtUtc);

            return new NormalizedField<CanonicalMoney>(value, lineage);
        }

        return new NormalizedField<CanonicalMoney>(
            new CanonicalMoney(MoneyShape.Unset, null, null, null, null, BillingUnit.Unknown, trimmedRaw),
            new FieldLineage(
                source,
                siteProjectId,
                FieldKey.Budget.ToString(),
                normalizedExpected,
                nameof(MoneyShape.Unset),
                normalizedPath,
                Version,
                FieldQualityStatus.Unrecoverable,
                FailureCode.ParseUnrecoverableBudget.ToString(),
                "Could not extract valid monetary range or qualitative band",
                FieldLineage.SanitizeSnippet(trimmedRaw),
                observedAtUtc));
    }

    /// <inheritdoc />
    public NormalizedField<CanonicalQuantity> NormalizeProposalCount(
        SourceId source,
        long siteProjectId,
        string? raw,
        int? parsedCount,
        string extractionPath,
        TimeProvider? clock = null)
    {
        ExtractionPath parsedPath = CanonicalEnum.TryParseOrDefault(extractionPath, ExtractionPath.Unknown, ignoreCase: true);

        return NormalizeProposalCount(
            source,
            siteProjectId,
            raw,
            parsedCount,
            parsedPath,
            language: null,
            clock);
    }

    /// <inheritdoc />
    public NormalizedField<CanonicalQuantity> NormalizeProposalCount(
        SourceId source,
        long siteProjectId,
        string? raw,
        int? parsedCount,
        ExtractionPath extractionPath,
        LanguageTag? language = null,
        TimeProvider? clock = null)
    {
        DateTimeOffset observedAtUtc = CaptureUtc(clock);
        LanguageTag effectiveLanguage = ResolveLanguage(language);
        string normalizedPath = extractionPath.ToWire().Value;
        const string expectedShape = nameof(QuantityShape.Exact);
        string? trimmedRaw = Presence.NullIfBlank(raw);

        if (trimmedRaw is null)
        {
            if (parsedCount is >= 0)
            {
                decimal count = parsedCount.Value;
                var value = new CanonicalQuantity(QuantityShape.Exact, count, count, count, null, null);
                FieldLineage lineage = BuildRecoveredLineage(
                    source,
                    siteProjectId,
                    FieldKey.ProposalCount,
                    expectedShape,
                    nameof(QuantityShape.Exact),
                    extractionPath,
                    null,
                    observedAtUtc);
                return new NormalizedField<CanonicalQuantity>(value, lineage);
            }

            if (parsedCount is < 0)
            {
                return new NormalizedField<CanonicalQuantity>(
                    new CanonicalQuantity(QuantityShape.Unset, null, null, null, null, null),
                    new FieldLineage(
                        source,
                        siteProjectId,
                        FieldKey.ProposalCount.ToString(),
                        expectedShape,
                        nameof(QuantityShape.Unset),
                        normalizedPath,
                        Version,
                        FieldQualityStatus.Unrecoverable,
                        FailureCode.ParseUnrecoverableProposalCount.ToString(),
                        "Parsed proposal count cannot be negative",
                        null,
                        observedAtUtc));
            }

            return new NormalizedField<CanonicalQuantity>(
                new CanonicalQuantity(QuantityShape.Unset, null, null, null, null, null),
                CreateAbsentLineage(source, siteProjectId, FieldKey.ProposalCount, expectedShape, nameof(QuantityShape.Unset), normalizedPath, observedAtUtc));
        }

        if (_dictionary.MatchesVocabulary(trimmedRaw, VocabularyCategory.ZeroProposalMarker, effectiveLanguage))
        {
            if (parsedCount == 0)
            {
                var exactZero = new CanonicalQuantity(QuantityShape.Exact, 0m, 0m, 0m, null, trimmedRaw);
                FieldLineage zeroLineage = BuildRecoveredLineage(
                    source,
                    siteProjectId,
                    FieldKey.ProposalCount,
                    expectedShape,
                    nameof(QuantityShape.Exact),
                    extractionPath,
                    trimmedRaw,
                    observedAtUtc);
                return new NormalizedField<CanonicalQuantity>(exactZero, zeroLineage);
            }

            var bandValue = new CanonicalQuantity(QuantityShape.QualitativeBand, null, null, null, trimmedRaw, trimmedRaw);
            FieldLineage bandLineage = BuildRecoveredLineage(
                source,
                siteProjectId,
                FieldKey.ProposalCount,
                expectedShape,
                nameof(QuantityShape.QualitativeBand),
                extractionPath,
                trimmedRaw,
                observedAtUtc);
            return new NormalizedField<CanonicalQuantity>(bandValue, bandLineage);
        }

        DecimalRange? range = DecimalRangeParser.TryParseRange(trimmedRaw);
        if (range is { } counts)
        {
            bool hasOpenUpperBound = trimmedRaw.Contains('+', StringComparison.Ordinal)
                || _dictionary.MatchesVocabulary(trimmedRaw, VocabularyCategory.OpenRangeMarker, effectiveLanguage);

            if (hasOpenUpperBound || counts.Min != counts.Max)
            {
                decimal? max = hasOpenUpperBound && counts.Min == counts.Max ? null : counts.Max;
                var coarseValue = new CanonicalQuantity(QuantityShape.CoarseRange, null, counts.Min, max, null, trimmedRaw);
                FieldLineage coarseLineage = BuildRecoveredLineage(
                    source,
                    siteProjectId,
                    FieldKey.ProposalCount,
                    expectedShape,
                    nameof(QuantityShape.CoarseRange),
                    extractionPath,
                    trimmedRaw,
                    observedAtUtc);
                return new NormalizedField<CanonicalQuantity>(coarseValue, coarseLineage);
            }

            var exactValue = new CanonicalQuantity(QuantityShape.Exact, counts.Min, counts.Min, counts.Min, null, trimmedRaw);
            FieldLineage exactLineage = BuildRecoveredLineage(
                source,
                siteProjectId,
                FieldKey.ProposalCount,
                expectedShape,
                nameof(QuantityShape.Exact),
                extractionPath,
                trimmedRaw,
                observedAtUtc);
            return new NormalizedField<CanonicalQuantity>(exactValue, exactLineage);
        }

        int? wordCount = _dictionary.TryResolveProposalWordCount(trimmedRaw, effectiveLanguage);
        if (wordCount is { } resolvedWordCount)
        {
            decimal count = resolvedWordCount;
            var wordValue = new CanonicalQuantity(QuantityShape.Exact, count, count, count, null, trimmedRaw);
            FieldLineage wordLineage = BuildRecoveredLineage(
                source,
                siteProjectId,
                FieldKey.ProposalCount,
                expectedShape,
                nameof(QuantityShape.Exact),
                extractionPath,
                trimmedRaw,
                observedAtUtc);
            return new NormalizedField<CanonicalQuantity>(wordValue, wordLineage);
        }

        if (_dictionary.MatchesVocabulary(trimmedRaw, VocabularyCategory.QualitativeProposal, effectiveLanguage))
        {
            var qualValue = new CanonicalQuantity(QuantityShape.QualitativeBand, null, null, null, trimmedRaw, trimmedRaw);
            FieldLineage qualLineage = BuildRecoveredLineage(
                source,
                siteProjectId,
                FieldKey.ProposalCount,
                expectedShape,
                nameof(QuantityShape.QualitativeBand),
                extractionPath,
                trimmedRaw,
                observedAtUtc);
            return new NormalizedField<CanonicalQuantity>(qualValue, qualLineage);
        }

        return new NormalizedField<CanonicalQuantity>(
            new CanonicalQuantity(QuantityShape.Unset, null, null, null, null, trimmedRaw),
            new FieldLineage(
                source,
                siteProjectId,
                FieldKey.ProposalCount.ToString(),
                expectedShape,
                nameof(QuantityShape.Unset),
                normalizedPath,
                Version,
                FieldQualityStatus.Unrecoverable,
                FailureCode.ParseUnrecoverableProposalCount.ToString(),
                "Could not extract valid proposal count or qualitative band",
                FieldLineage.SanitizeSnippet(trimmedRaw),
                observedAtUtc));
    }

    /// <inheritdoc />
    public NormalizedField<CanonicalDuration> NormalizeDuration(
        SourceId source,
        long siteProjectId,
        string? raw,
        int? parsedDays,
        string? renewalPeriod,
        string extractionPath,
        TimeProvider? clock = null)
    {
        ExtractionPath parsedPath = CanonicalEnum.TryParseOrDefault(extractionPath, ExtractionPath.Unknown, ignoreCase: true);

        return NormalizeDuration(
            source,
            siteProjectId,
            raw,
            parsedDays,
            renewalPeriod,
            parsedPath,
            language: null,
            clock);
    }

    /// <inheritdoc />
    public NormalizedField<CanonicalDuration> NormalizeDuration(
        SourceId source,
        long siteProjectId,
        string? raw,
        int? parsedDays,
        string? renewalPeriod,
        ExtractionPath extractionPath,
        LanguageTag? language = null,
        TimeProvider? clock = null)
    {
        DateTimeOffset observedAtUtc = CaptureUtc(clock);
        LanguageTag effectiveLanguage = ResolveLanguage(language);
        string normalizedPath = extractionPath.ToWire().Value;
        string? trimmedRaw = Presence.NullIfBlank(raw);
        string? trimmedRenewal = Presence.NullIfBlank(renewalPeriod);

        if (trimmedRenewal is not null)
        {
            const string expectedRecurring = nameof(DurationShape.RecurringPeriod);
            int? days = parsedDays is > 0 ? parsedDays : null;
            var recurringValue = new CanonicalDuration(
                DurationShape.RecurringPeriod,
                days,
                days,
                trimmedRenewal,
                trimmedRaw ?? trimmedRenewal);
            FieldLineage recurringLineage = BuildRecoveredLineage(
                source,
                siteProjectId,
                FieldKey.Duration,
                expectedRecurring,
                nameof(DurationShape.RecurringPeriod),
                extractionPath,
                trimmedRaw ?? trimmedRenewal,
                observedAtUtc);
            return new NormalizedField<CanonicalDuration>(recurringValue, recurringLineage);
        }

        const string expectedShape = nameof(DurationShape.ExactDays);
        if (trimmedRaw is null)
        {
            if (parsedDays is > 0)
            {
                var value = new CanonicalDuration(DurationShape.ExactDays, parsedDays.Value, parsedDays.Value, null, null);
                FieldLineage lineage = BuildRecoveredLineage(
                    source,
                    siteProjectId,
                    FieldKey.Duration,
                    expectedShape,
                    nameof(DurationShape.ExactDays),
                    extractionPath,
                    null,
                    observedAtUtc);
                return new NormalizedField<CanonicalDuration>(value, lineage);
            }

            if (parsedDays is <= 0)
            {
                return new NormalizedField<CanonicalDuration>(
                    new CanonicalDuration(DurationShape.Unset, null, null, null, null),
                    new FieldLineage(
                        source,
                        siteProjectId,
                        FieldKey.Duration.ToString(),
                        expectedShape,
                        nameof(DurationShape.Unset),
                        normalizedPath,
                        Version,
                        FieldQualityStatus.Unrecoverable,
                        FailureCode.ParseUnrecoverableDuration.ToString(),
                        "Parsed duration in days must be positive",
                        null,
                        observedAtUtc));
            }

            return new NormalizedField<CanonicalDuration>(
                new CanonicalDuration(DurationShape.Unset, null, null, null, null),
                CreateAbsentLineage(source, siteProjectId, FieldKey.Duration, expectedShape, nameof(DurationShape.Unset), normalizedPath, observedAtUtc));
        }

        if (_dictionary.MatchesVocabulary(trimmedRaw, VocabularyCategory.RecurringMarker, effectiveLanguage))
        {
            var recurringValue = new CanonicalDuration(
                DurationShape.RecurringPeriod,
                parsedDays is > 0 ? parsedDays : null,
                parsedDays is > 0 ? parsedDays : null,
                trimmedRaw,
                trimmedRaw);
            FieldLineage recurringLineage = BuildRecoveredLineage(
                source,
                siteProjectId,
                FieldKey.Duration,
                expectedShape,
                nameof(DurationShape.RecurringPeriod),
                extractionPath,
                trimmedRaw,
                observedAtUtc);
            return new NormalizedField<CanonicalDuration>(recurringValue, recurringLineage);
        }

        DecimalRange? range = DecimalRangeParser.TryParseRange(trimmedRaw);
        if (range is { } span)
        {
            if (span.Min <= 0m || span.Max <= 0m)
            {
                return new NormalizedField<CanonicalDuration>(
                    new CanonicalDuration(DurationShape.Unset, null, null, null, trimmedRaw),
                    new FieldLineage(
                        source,
                        siteProjectId,
                        FieldKey.Duration.ToString(),
                        expectedShape,
                        nameof(DurationShape.Unset),
                        normalizedPath,
                        Version,
                        FieldQualityStatus.Unrecoverable,
                        FailureCode.ParseUnrecoverableDuration.ToString(),
                        "Duration must be positive",
                        FieldLineage.SanitizeSnippet(trimmedRaw),
                        observedAtUtc));
            }

            DurationUnitScale unitScale = _dictionary.ResolveDurationUnitScale(trimmedRaw, effectiveLanguage);
            int minDays = unitScale.ConvertToDays(span.Min);
            int maxDays = unitScale.ConvertToDays(span.Max);
            if (minDays > maxDays)
            {
                (minDays, maxDays) = (maxDays, minDays);
            }

            if (span.Min != span.Max)
            {
                var rangeValue = new CanonicalDuration(DurationShape.RangeDays, minDays, maxDays, null, trimmedRaw);
                FieldLineage rangeLineage = BuildRecoveredLineage(
                    source,
                    siteProjectId,
                    FieldKey.Duration,
                    expectedShape,
                    nameof(DurationShape.RangeDays),
                    extractionPath,
                    trimmedRaw,
                    observedAtUtc);
                return new NormalizedField<CanonicalDuration>(rangeValue, rangeLineage);
            }

            var exactValue = new CanonicalDuration(DurationShape.ExactDays, minDays, minDays, null, trimmedRaw);
            FieldLineage exactLineage = BuildRecoveredLineage(
                source,
                siteProjectId,
                FieldKey.Duration,
                expectedShape,
                nameof(DurationShape.ExactDays),
                extractionPath,
                trimmedRaw,
                observedAtUtc);
            return new NormalizedField<CanonicalDuration>(exactValue, exactLineage);
        }

        int? wordDays = _dictionary.TryResolveDurationWordDays(trimmedRaw, effectiveLanguage)
            ?? (parsedDays is > 0 ? parsedDays : null);
        if (wordDays is > 0)
        {
            var wordValue = new CanonicalDuration(DurationShape.ExactDays, wordDays.Value, wordDays.Value, null, trimmedRaw);
            FieldLineage wordLineage = BuildRecoveredLineage(
                source,
                siteProjectId,
                FieldKey.Duration,
                expectedShape,
                nameof(DurationShape.ExactDays),
                extractionPath,
                trimmedRaw,
                observedAtUtc);
            return new NormalizedField<CanonicalDuration>(wordValue, wordLineage);
        }

        return new NormalizedField<CanonicalDuration>(
            new CanonicalDuration(DurationShape.Unset, null, null, null, trimmedRaw),
            new FieldLineage(
                source,
                siteProjectId,
                FieldKey.Duration.ToString(),
                expectedShape,
                nameof(DurationShape.Unset),
                normalizedPath,
                Version,
                FieldQualityStatus.Unrecoverable,
                FailureCode.ParseUnrecoverableDuration.ToString(),
                "Could not extract valid duration in days or recurring period",
                FieldLineage.SanitizeSnippet(trimmedRaw),
                observedAtUtc));
    }

    /// <inheritdoc />
    public NormalizedField<CanonicalQuantity> NormalizeCompletionMetric(
        SourceId source,
        long siteProjectId,
        string? raw,
        string expectedShape,
        string extractionPath,
        TimeProvider? clock = null)
    {
        QuantityShape parsedExpected = CanonicalEnum.TryParseOrDefault(expectedShape, QuantityShape.Exact, ignoreCase: true);
        ExtractionPath parsedPath = CanonicalEnum.TryParseOrDefault(extractionPath, ExtractionPath.Unknown, ignoreCase: true);

        return NormalizeCompletionMetric(
            source,
            siteProjectId,
            raw,
            parsedExpected,
            parsedPath,
            language: null,
            clock);
    }

    /// <inheritdoc />
    public NormalizedField<CanonicalQuantity> NormalizeCompletionMetric(
        SourceId source,
        long siteProjectId,
        string? raw,
        QuantityShape expectedShape,
        ExtractionPath extractionPath,
        LanguageTag? language = null,
        TimeProvider? clock = null)
    {
        DateTimeOffset observedAtUtc = CaptureUtc(clock);
        LanguageTag effectiveLanguage = ResolveLanguage(language);
        string normalizedPath = extractionPath.ToWire().Value;
        string normalizedExpected = expectedShape.ToString();
        string? trimmedRaw = Presence.NullIfBlank(raw);

        if (trimmedRaw is null)
        {
            return new NormalizedField<CanonicalQuantity>(
                new CanonicalQuantity(QuantityShape.Unset, null, null, null, null, null),
                CreateAbsentLineage(source, siteProjectId, CompletionMetricFieldKey, normalizedExpected, nameof(QuantityShape.Unset), normalizedPath, observedAtUtc));
        }

        if (_dictionary.MatchesVocabulary(trimmedRaw, VocabularyCategory.CompletionPlaceholder, effectiveLanguage))
        {
            return new NormalizedField<CanonicalQuantity>(
                new CanonicalQuantity(QuantityShape.Unset, null, null, null, null, trimmedRaw),
                new FieldLineage(
                    source,
                    siteProjectId,
                    CompletionMetricFieldKey.ToString(),
                    normalizedExpected,
                    nameof(QuantityShape.Unset),
                    normalizedPath,
                    Version,
                    FieldQualityStatus.Absent,
                    null,
                    null,
                    FieldLineage.SanitizeSnippet(trimmedRaw),
                    observedAtUtc));
        }

        DecimalRange? range = DecimalRangeParser.TryParseRange(trimmedRaw);
        if (range is { } pct)
        {
            if (pct.Min < 0m || pct.Max > 100m)
            {
                return new NormalizedField<CanonicalQuantity>(
                    new CanonicalQuantity(QuantityShape.Unset, null, null, null, null, trimmedRaw),
                    new FieldLineage(
                        source,
                        siteProjectId,
                        CompletionMetricFieldKey.ToString(),
                        normalizedExpected,
                        nameof(QuantityShape.Unset),
                        normalizedPath,
                        Version,
                        FieldQualityStatus.Unrecoverable,
                        FailureCode.ParseUnrecoverableCompletion.ToString(),
                        "Completion percentage must be within 0..100",
                        FieldLineage.SanitizeSnippet(trimmedRaw),
                        observedAtUtc));
            }

            if (pct.Min == pct.Max)
            {
                var exactValue = new CanonicalQuantity(QuantityShape.Exact, pct.Min, pct.Min, pct.Min, null, trimmedRaw);
                FieldLineage exactLineage = BuildRecoveredLineage(
                    source,
                    siteProjectId,
                    CompletionMetricFieldKey,
                    normalizedExpected,
                    nameof(QuantityShape.Exact),
                    extractionPath,
                    trimmedRaw,
                    observedAtUtc);
                return new NormalizedField<CanonicalQuantity>(exactValue, exactLineage);
            }

            var rangeValue = new CanonicalQuantity(QuantityShape.CoarseRange, null, pct.Min, pct.Max, null, trimmedRaw);
            FieldLineage rangeLineage = BuildRecoveredLineage(
                source,
                siteProjectId,
                CompletionMetricFieldKey,
                normalizedExpected,
                nameof(QuantityShape.CoarseRange),
                extractionPath,
                trimmedRaw,
                observedAtUtc);
            return new NormalizedField<CanonicalQuantity>(rangeValue, rangeLineage);
        }

        if (_dictionary.MatchesVocabulary(trimmedRaw, VocabularyCategory.QualitativeCompletion, effectiveLanguage))
        {
            var qualValue = new CanonicalQuantity(QuantityShape.QualitativeBand, null, null, null, trimmedRaw, trimmedRaw);
            FieldLineage qualLineage = BuildRecoveredLineage(
                source,
                siteProjectId,
                CompletionMetricFieldKey,
                normalizedExpected,
                nameof(QuantityShape.QualitativeBand),
                extractionPath,
                trimmedRaw,
                observedAtUtc);
            return new NormalizedField<CanonicalQuantity>(qualValue, qualLineage);
        }

        return new NormalizedField<CanonicalQuantity>(
            new CanonicalQuantity(QuantityShape.Unset, null, null, null, null, trimmedRaw),
            new FieldLineage(
                source,
                siteProjectId,
                CompletionMetricFieldKey.ToString(),
                normalizedExpected,
                nameof(QuantityShape.Unset),
                normalizedPath,
                Version,
                FieldQualityStatus.Unrecoverable,
                FailureCode.ParseUnrecoverableCompletion.ToString(),
                "Could not extract completion percentage or qualitative band",
                FieldLineage.SanitizeSnippet(trimmedRaw),
                observedAtUtc));
    }

    private LanguageTag ResolveLanguage(LanguageTag? language) =>
        language is { } tag && !Presence.IsBlank(tag.ToString()) ? tag : _defaultLanguage;

    private bool MatchesBudgetMarker(
        string raw,
        string? projectType,
        VocabularyCategory category,
        LanguageTag language) =>
        _dictionary.MatchesVocabulary(raw, category, language)
        || (!Presence.IsBlank(projectType) && _dictionary.MatchesVocabulary(projectType, category, language));

    private static DateTimeOffset CaptureUtc(TimeProvider? clock) =>
        (clock ?? TimeProvider.System).GetUtcNow().ToUniversalTime();

    private FieldLineage CreateAbsentLineage(
        SourceId source,
        long siteProjectId,
        FieldKey fieldKey,
        string expectedShape,
        string observedShape,
        string extractionPath,
        DateTimeOffset observedAtUtc) =>
        new(
            source,
            siteProjectId,
            fieldKey.ToString(),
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
        long siteProjectId,
        FieldKey fieldKey,
        string expectedShape,
        string observedShape,
        ExtractionPath extractionPath,
        string? raw,
        DateTimeOffset observedAtUtc)
    {
        string extractionPathString = extractionPath.ToWire().Value;
        bool shapeChanged = !string.Equals(observedShape, expectedShape, StringComparison.OrdinalIgnoreCase);
        bool usedInference = extractionPath == ExtractionPath.Inference;

        if (!shapeChanged && !usedInference)
        {
            return new FieldLineage(
                source,
                siteProjectId,
                fieldKey.ToString(),
                expectedShape,
                observedShape,
                extractionPathString,
                Version,
                FieldQualityStatus.Valid,
                null,
                null,
                FieldLineage.SanitizeSnippet(raw),
                observedAtUtc);
        }

        string failureCode = shapeChanged
            ? FailureCode.DriftShapeChanged.ToString()
            : FailureCode.DriftExtractionInference.ToString();
        string note = $"Expected {expectedShape}, observed {observedShape}; recovered via {extractionPathString}";

        return new FieldLineage(
            source,
            siteProjectId,
            fieldKey.ToString(),
            expectedShape,
            observedShape,
            extractionPathString,
            Version,
            FieldQualityStatus.InferredDrift,
            failureCode,
            note,
            FieldLineage.SanitizeSnippet(raw),
            observedAtUtc);
    }
}
