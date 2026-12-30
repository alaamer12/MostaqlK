using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using MostaqlK.Admin.Contracts;
using MostaqlK.Core.Business;
using MostaqlK.Core.Canonical;
using MostaqlK.Core.Conventions;
using MostaqlK.Core.Primitives;
using MostaqlK.Core.Shorthands;
using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Analytics;

internal sealed record ProjectionFact(
    InternalProjectId InternalProjectId,
    PlainLong SourceEventId,
    NonEmptyString EventId,
    NonEmptyString SourceId,
    SiteProjectId SiteProjectId,
    EntityCompositeKey ProjectKey,
    PlainString Title,
    PlainString Url,
    PlainString? ClientName,
    PlainString? Description,
    EntityCompositeKey? OwnerKey,
    OwnerId? OwnerId,
    PlainString SkillsText,
    PlainString AssetsText,
    PlainInt PublishTimeNumber,
    PlainString PublishTimeText,
    PlainInt ProposalCount,
    PlainString ProposalCountText,
    PlainInt? DescriptionWordCount,
    PlainBool HasListMarkers,
    PlainString? BudgetRaw,
    PlainDecimal? BudgetMin,
    PlainDecimal? BudgetMax,
    PlainDecimal? BudgetMid,
    BudgetBandKey? BudgetBand,
    PlainInt? DeliveryDays,
    PlainString? ProjectStatus,
    PlainString EnrichmentStatus,
    PlainBool IsUnread,
    UtcInstant? DiscoveredAtUtc,
    UtcInstant? EnrichedAtUtc,
    UtcInstant ObservedAtUtc,
    NonEmptyString ContentHash,
    PlainLong SkillCount,
    PlainLong AssetCount,
    PlainString? ClientMeta,
    PlainString? ProjectType,
    PlainString? RenewalPeriod,
    PlainString? ExecutorName,
    PlainString? EnrichmentError,
    UtcInstant? EnrichmentErrorAtUtc,
    PlainString BudgetShape,
    PlainString? BudgetCurrencyIso,
    PlainString BudgetBillingUnit,
    PlainString BudgetQualityStatus);

internal static class ProjectionFactMapper
{
    public static ProjectionFact MapCurrent(SqliteDataReader reader, SourceRegistry? registry = null)
    {
        UtcInstant observedAt = ParseUtc(reader.IsDBNull(37) ? null : PlainString.From(reader.GetString(37)))
            ?? UtcInstant.From(new DateTimeOffset(DateTime.UnixEpoch));
        return Map(reader, reader.GetInt64(0), observedAt, eventId: null, contentHash: null, isSnapshot: false, registry);
    }

    public static ProjectionFact MapSnapshot(SqliteDataReader reader, SourceRegistry? registry = null)
    {
        if (reader.IsDBNull(33) || reader.IsDBNull(34) || reader.IsDBNull(35))
        {
            throw new InvalidDataException("An authoritative project snapshot is missing its stable event identity or observation timestamp.");
        }

        UtcInstant observedAt = ParseUtc(PlainString.From(reader.GetString(34)))
            ?? throw new InvalidDataException("An authoritative project snapshot has an invalid observed_at_utc value.");
        return Map(reader, reader.GetInt64(36), observedAt, reader.GetString(33), reader.GetString(35), isSnapshot: true, registry);
    }

    private static ProjectionFact Map(
        SqliteDataReader reader,
        long sourceEventId,
        UtcInstant observedAtUtc,
        string? eventId,
        string? contentHash,
        bool isSnapshot,
        SourceRegistry? registry)
    {
        string source = reader.GetString(1);
        long siteProjectId = reader.GetInt64(2);
        string title = reader.GetString(3);
        string url = reader.GetString(4);
        string? clientName = reader.IsDBNull(5) ? null : reader.GetString(5);
        int publishTimeNumber = reader.IsDBNull(6) ? 0 : reader.GetInt32(6);
        string publishTimeText = reader.IsDBNull(7) ? string.Empty : reader.GetString(7);
        int proposalCount = reader.IsDBNull(8) ? 0 : reader.GetInt32(8);
        string proposalCountText = reader.IsDBNull(9) ? string.Empty : reader.GetString(9);
        string? description = reader.IsDBNull(10) ? null : reader.GetString(10);
        string? budgetRaw = reader.IsDBNull(11) ? null : reader.GetString(11);
        int? deliveryDays = reader.IsDBNull(12) ? null : reader.GetInt32(12);
        string? projectStatus = reader.IsDBNull(13) ? null : reader.GetString(13);
        string enrichmentStatus = reader.IsDBNull(14) ? "Pending" : reader.GetString(14);
        long? ownerId = reader.IsDBNull(15) ? null : reader.GetInt64(15);
        bool isUnread = !reader.IsDBNull(16) && reader.GetInt64(16) != 0;
        string? discoveredRaw = reader.IsDBNull(17) ? null : reader.GetString(17);
        string? enrichedRaw = reader.IsDBNull(18) ? null : reader.GetString(18);
        long skillCount = reader.GetInt64(19);
        long assetCount = reader.GetInt64(20);
        string skillHash = reader.GetString(21);
        string assetHash = reader.GetString(22);
        string? clientMeta = reader.IsDBNull(23) ? null : reader.GetString(23);
        string? projectType = reader.IsDBNull(24) ? null : reader.GetString(24);
        string? renewalPeriod = reader.IsDBNull(25) ? null : reader.GetString(25);
        string? executorName = reader.IsDBNull(26) ? null : reader.GetString(26);
        string? enrichmentError = reader.IsDBNull(27) ? null : reader.GetString(27);
        string? enrichmentErrorAtRaw = reader.IsDBNull(28) ? null : reader.GetString(28);
        string? persistedBudgetShape = isSnapshot && reader.FieldCount > 40 && !reader.IsDBNull(37) ? reader.GetString(37) : null;
        string? persistedBudgetCurrencyIso = isSnapshot && reader.FieldCount > 40 && !reader.IsDBNull(38) ? reader.GetString(38) : null;
        string? persistedBudgetBillingUnit = isSnapshot && reader.FieldCount > 40 && !reader.IsDBNull(39) ? reader.GetString(39) : null;
        string? persistedBudgetQualityStatus = isSnapshot && reader.FieldCount > 40 && !reader.IsDBNull(40) ? reader.GetString(40) : null;

        // Silver canonical budget shape (ADR-0023): columns 29-32 carry
        // projects.budget_shape/budget_min/budget_max/budget_currency for
        // live current rows ONLY. Historical snapshots must never pull mutable
        // current `projects` budget shape/bounds (prevents retroactive edits
        // from rewriting immutable snapshot history).
        string? silverBudgetShape = !isSnapshot && !reader.IsDBNull(29) ? reader.GetString(29) : null;
        decimal? silverBudgetMin = !isSnapshot && !reader.IsDBNull(30) ? (decimal)reader.GetDouble(30) : null;
        decimal? silverBudgetMax = !isSnapshot && !reader.IsDBNull(31) ? (decimal)reader.GetDouble(31) : null;
        string? silverBudgetCurrency = !isSnapshot && !reader.IsDBNull(32) ? reader.GetString(32) : null;

        UtcInstant? discoveredAt = ParseUtc(discoveredRaw is null ? null : PlainString.From(discoveredRaw));
        UtcInstant? enrichedAt = ParseUtc(enrichedRaw is null ? null : PlainString.From(enrichedRaw));
        UtcInstant? enrichmentErrorAt = ParseUtc(enrichmentErrorAtRaw is null ? null : PlainString.From(enrichmentErrorAtRaw));
        (
            decimal? budgetMin,
            decimal? budgetMax,
            decimal? budgetMid,
            BudgetBandKey? budgetBand,
            string budgetShape,
            string? budgetCurrencyIso,
            string billingUnit,
            string budgetQualityStatus) = NormalizeBudget(
                source,
                siteProjectId,
                budgetRaw,
                projectType,
                renewalPeriod,
                persistedBudgetShape,
                persistedBudgetCurrencyIso,
                persistedBudgetBillingUnit,
                persistedBudgetQualityStatus,
                silverBudgetShape,
                silverBudgetMin,
                silverBudgetMax,
                silverBudgetCurrency,
                registry);
        EntityCompositeKey? ownerKey = OwnerKey(source, ownerId, clientName);
        SiteProjectId siteId = SiteProjectId.TryFrom(PlainLong.From(siteProjectId), out SiteProjectId parsedSiteId)
            ? parsedSiteId
            : SiteProjectId.From(PlainLong.From(1));
        EntityCompositeKey projectKey = CanonicalEntityKey.ProjectKey(
            NonEmptyString.From(PlainString.From(source)),
            siteId);
        string effectiveContentHash = contentHash ?? Hash(
            source, siteProjectId.ToString(CultureInfo.InvariantCulture), title, url, clientName, clientMeta,
            publishTimeNumber.ToString(CultureInfo.InvariantCulture), publishTimeText,
            proposalCount.ToString(CultureInfo.InvariantCulture), proposalCountText, description,
            budgetRaw, budgetShape, budgetCurrencyIso, billingUnit, budgetQualityStatus,
            projectType, renewalPeriod, deliveryDays?.ToString(CultureInfo.InvariantCulture),
            projectStatus, executorName, enrichmentStatus, enrichmentError, enrichmentErrorAtRaw,
            ownerId?.ToString(CultureInfo.InvariantCulture), isUnread.ToString(),
            discoveredRaw, enrichedRaw, skillCount.ToString(CultureInfo.InvariantCulture),
            assetCount.ToString(CultureInfo.InvariantCulture), skillHash, assetHash);
        string effectiveEventId = eventId
            ?? $"project:{reader.GetInt64(0).ToString(CultureInfo.InvariantCulture)}:{observedAtUtc.Value.UtcTicks.ToString(CultureInfo.InvariantCulture)}:{effectiveContentHash}";

        const int maximumDescriptionCharacters = 100_000;
        bool truncated = description is { Length: > maximumDescriptionCharacters };
        string? countableDescription = truncated ? description![..maximumDescriptionCharacters] : description;
        int? wordCount = Presence.IsBlank(PlainString.From(countableDescription)).Value
            ? null
            : countableDescription!.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        bool hasListMarkers = !string.IsNullOrEmpty(countableDescription) && (
            countableDescription.Contains('\n') || countableDescription.Contains("•") || countableDescription.Contains("، "));

        return new ProjectionFact(
            InternalProjectId.From(PlainLong.From(reader.GetInt64(0))),
            PlainLong.From(sourceEventId),
            NonEmptyString.From(PlainString.From(effectiveEventId)),
            NonEmptyString.From(PlainString.From(source)),
            siteId,
            projectKey,
            PlainString.From(title),
            PlainString.From(url),
            clientName is null ? null : PlainString.From(clientName),
            description is null ? null : PlainString.From(description),
            ownerKey,
            ownerId is { } parsedOwnerId && OwnerId.TryFrom(PlainLong.From(parsedOwnerId), out OwnerId typedOwnerId)
                ? typedOwnerId
                : null,
            PlainString.From(skillHash),
            PlainString.From(assetHash),
            PlainInt.From(publishTimeNumber),
            PlainString.From(Required(publishTimeText, 128)),
            PlainInt.From(proposalCount),
            PlainString.From(Required(proposalCountText, 128)),
            wordCount is { } parsedWordCount ? PlainInt.From(parsedWordCount) : null,
            PlainBool.From(hasListMarkers),
            Bounded(PlainString.From(budgetRaw), PlainInt.From(512)),
            budgetMin is { } parsedBudgetMin ? PlainDecimal.From(parsedBudgetMin) : null,
            budgetMax is { } parsedBudgetMax ? PlainDecimal.From(parsedBudgetMax) : null,
            budgetMid is { } parsedBudgetMid ? PlainDecimal.From(parsedBudgetMid) : null,
            budgetBand,
            deliveryDays is { } parsedDeliveryDays ? PlainInt.From(parsedDeliveryDays) : null,
            Bounded(PlainString.From(projectStatus), PlainInt.From(128)),
            PlainString.From(Required(enrichmentStatus, 64)),
            PlainBool.From(isUnread),
            discoveredAt,
            enrichedAt,
            observedAtUtc,
            NonEmptyString.From(PlainString.From(effectiveContentHash)),
            PlainLong.From(skillCount),
            PlainLong.From(assetCount),
            Bounded(PlainString.From(clientMeta), PlainInt.From(512)),
            Bounded(PlainString.From(projectType), PlainInt.From(128)),
            Bounded(PlainString.From(renewalPeriod), PlainInt.From(128)),
            Bounded(PlainString.From(executorName), PlainInt.From(256)),
            Bounded(PlainString.From(enrichmentError), PlainInt.From(1_000)),
            enrichmentErrorAt,
            Bounded(PlainString.From(budgetShape), PlainInt.From(32)) ?? PlainString.From("unset"),
            Bounded(PlainString.From(budgetCurrencyIso), PlainInt.From(16)),
            Bounded(PlainString.From(billingUnit), PlainInt.From(32)) ?? PlainString.From("unknown"),
            Bounded(PlainString.From(budgetQualityStatus), PlainInt.From(32)) ?? CanonicalLineageMapping.Valid);
    }

    public static UtcInstant? ParseUtc(PlainString? value) =>
        value is { } text && CanonicalTimestamp.TryParseUtc(text.Value, out DateTimeOffset parsed)
            ? UtcInstant.From(parsed)
            : null;

    private static (
        decimal? Min,
        decimal? Max,
        decimal? Mid,
        BudgetBandKey? Band,
        string Shape,
        string? CurrencyIso,
        string BillingUnit,
        string QualityStatus) NormalizeBudget(
            string source,
            long siteProjectId,
            string? raw,
            string? projectType,
            string? renewalPeriod,
            string? persistedShape,
            string? persistedCurrencyIso,
            string? persistedBillingUnit,
            string? persistedQualityStatus,
            string? silverBudgetShape,
            decimal? silverBudgetMin,
            decimal? silverBudgetMax,
            string? silverBudgetCurrency,
            SourceRegistry? registry)
    {
        // ADR-0023: a declared Silver shape is authoritative over display-text
        // normalization. 'unset' yields no bounds (anti-poisoning); numeric
        // shapes carry their own min/max; anything unrecognized falls through
        // to the legacy text pipeline.
        if (TryMapSilverBudget(silverBudgetShape, silverBudgetMin, silverBudgetMax, silverBudgetCurrency)
            is { } silverResult)
        {
            return silverResult;
        }

        ISourceDescriptor? descriptor = registry is not null
            && SourceId.TryFrom(PlainString.From(source), out SourceId parsedId)
            && registry.TryGet(parsedId, out ISourceDescriptor? found).Value
            ? found
            : null;
        ISourceNormalizer normalizer = descriptor?.Normalizer ?? CanonicalValueNormalizer.Default;
        MoneyShape expectedShape = CanonicalEnum.TryParseOrDefault(
            PlainString.From(descriptor?.ExpectedBudgetShape.Value),
            MoneyShape.Range,
            ignoreCase: PlainBool.True);
        CurrencyIso defaultCurrency = descriptor?.Currency ?? CurrencyIso.Usd;
        LanguageTag primaryLanguage = descriptor?.PrimaryLanguage ?? LanguageTag.Arabic;
        SourceId resolvedSource = SourceId.TryFrom(PlainString.From(source), out SourceId validSource)
            ? validSource
            : SourceId.LegacyDefaultSource;

        SiteProjectId resolvedSiteProjectId = SiteProjectId.TryFrom(PlainLong.From(siteProjectId), out var parsedSiteId)
            ? parsedSiteId
            : SiteProjectId.From(PlainLong.From(1));
        NormalizedField<CanonicalMoney> normalized = normalizer.NormalizeBudget(
            resolvedSource,
            resolvedSiteProjectId,
            raw is null ? null : PlainString.From(raw),
            expectedShape,
            defaultCurrency,
            ExtractionPath.Projection,
            primaryLanguage,
            projectType is null ? null : PlainString.From(projectType),
            renewalPeriod is null ? null : PlainString.From(renewalPeriod));

        bool hasPersistedShape = !Presence.IsBlank(PlainString.From(persistedShape)).Value;
        string shape = hasPersistedShape
            ? TextNormalization.CanonicalKey(PlainString.From(persistedShape!)).Value
            : CanonicalLineageMapping.ToBudgetShapeCode(normalized.Value.Shape).Value;
        string? currencyIso = hasPersistedShape
            ? Presence.NullIfBlank(PlainString.From(persistedCurrencyIso))?.Value
            : normalized.Value.Currency?.ToString();
        string billingUnit = hasPersistedShape
            ? Presence.NullIfBlank(PlainString.From(persistedBillingUnit))?.Value ?? CanonicalLineageMapping.ToBillingUnitCode(normalized.Value.Unit).Value
            : CanonicalLineageMapping.ToBillingUnitCode(normalized.Value.Unit).Value;
        string qualityStatus = hasPersistedShape
            ? CanonicalLineageMapping.NormalizeQualityStatusCode(PlainString.From(persistedQualityStatus)).Value
            : CanonicalLineageMapping.ToQualityStatusCode(normalized.Lineage.QualityStatus).Value;

        if (string.Equals(qualityStatus, CanonicalLineageMapping.Unrecoverable.Value, StringComparison.Ordinal)
            || normalized.Lineage.QualityStatus == FieldQualityStatus.Unrecoverable
            || normalized.Value.MinAmount is not { } minAmount
            || normalized.Value.MaxAmount is not { } maxAmount)
        {
            return (null, null, null, null, shape, currencyIso, billingUnit, qualityStatus);
        }

        const decimal maxDecimal18Scale2 = 9_999_999_999_999_999.99m;
        decimal minDecimal = minAmount.Value;
        decimal maxDecimal = maxAmount.Value;
        if (minDecimal > maxDecimal18Scale2 || maxDecimal > maxDecimal18Scale2)
        {
            return (null, null, null, null, shape, currencyIso, billingUnit, qualityStatus);
        }

        decimal mid = normalized.Value.Midpoint?.Value ?? ((minDecimal + maxDecimal) / 2m);
        BudgetBandKey? band = BudgetBandProfile.ResolveBand(new DecimalRange(minDecimal, maxDecimal));
        return (minDecimal, maxDecimal, mid, band, shape, currencyIso, billingUnit, qualityStatus);
    }

    /// <summary>
    /// Maps a Silver <c>budget_shape</c> declaration to analytics budget facts.
    /// Returns null for 'unknown'/absent shapes so the legacy text-normalization
    /// path still applies. Numeric shapes keep their stored bounds verbatim —
    /// analytics never re-derives money the source already declared.
    /// </summary>
    private static (
        decimal? Min,
        decimal? Max,
        decimal? Mid,
        BudgetBandKey? Band,
        string Shape,
        string? CurrencyIso,
        string BillingUnit,
        string QualityStatus)? TryMapSilverBudget(
            string? silverBudgetShape,
            decimal? silverBudgetMin,
            decimal? silverBudgetMax,
            string? silverBudgetCurrency)
    {
        var shape = Presence.NullIfBlank(PlainString.From(silverBudgetShape))?.Value;
        if (shape is null || string.Equals(shape, "unknown", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var currency = Presence.NullIfBlank(PlainString.From(silverBudgetCurrency))?.Value;
        return shape.ToLowerInvariant() switch
        {
            "unset" => (null, null, null, null, "unset", currency, "unknown", "valid"),
            "qualitative" => (null, null, null, null, "qualitative", currency, "unknown", "valid"),
            "exact" or "range" or "hourly_range" => MapSilverNumeric(shape, silverBudgetMin, silverBudgetMax, currency),
            _ => null,
        };
    }

    private static (
        decimal? Min,
        decimal? Max,
        decimal? Mid,
        BudgetBandKey? Band,
        string Shape,
        string? CurrencyIso,
        string BillingUnit,
        string QualityStatus) MapSilverNumeric(
            string shape,
            decimal? min,
            decimal? max,
            string? currency)
    {
        var canonical = shape.ToLowerInvariant() switch
        {
            "exact" => "exact",
            "range" => "range",
            _ => "hourly_range",
        };
        if (min is not { } lo || max is not { } hi)
        {
            // Declared numeric shape without bounds: keep the shape honest but
            // contribute no values to aggregates.
            return (null, null, null, null, canonical, currency,
                string.Equals(canonical, "hourly_range", StringComparison.Ordinal) ? "hourly" : "unknown", "valid");
        }

        var orderedMin = Math.Min(lo, hi);
        var orderedMax = Math.Max(lo, hi);
        var mid = (orderedMin + orderedMax) / 2m;
        var band = BudgetBandProfile.ResolveBand(new DecimalRange(orderedMin, orderedMax));
        return (orderedMin, orderedMax, mid, band, canonical, currency,
            string.Equals(canonical, "hourly_range", StringComparison.Ordinal) ? "hourly" : "unknown", "valid");
    }

    private static string Required(string? value, int maximumLength) => Bounded(PlainString.From(value), PlainInt.From(maximumLength))?.Value ?? string.Empty;

    internal static PlainString? Bounded(PlainString? value, PlainInt maximumLength)
    {
        if (value is not { } text || text.Length <= maximumLength.Value)
        {
            return value;
        }

        int length = maximumLength.Value;
        if (length > 0 && char.IsHighSurrogate(text.Value[length - 1]) && length < text.Value.Length && char.IsLowSurrogate(text.Value[length]))
        {
            length--;
        }

        return PlainString.From(text.Value[..length]);
    }

    private static EntityCompositeKey? OwnerKey(string source, long? ownerId, string? clientName)
    {
        if (ownerId is { } id && OwnerId.TryFrom(PlainLong.From(id), out OwnerId typedOwnerId))
        {
            return CanonicalEntityKey.OwnerKey(
                NonEmptyString.From(PlainString.From(source)),
                typedOwnerId);
        }

        if (Presence.IsBlank(PlainString.From(clientName)).Value)
        {
            return null;
        }

        string canonicalSource = TextNormalization.CanonicalKey(PlainString.From(source)).Value;
        byte[] digest = SHA256.HashData(Encoding.UTF8.GetBytes(canonicalSource + "\n" + TextNormalization.CanonicalKey(PlainString.From(clientName!)).Value));
        return EntityCompositeKey.From(PlainString.From($"{canonicalSource}:name:{Convert.ToHexStringLower(digest)[..16]}"));
    }

    private static string Hash(params string?[] values)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (string? value in values)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(value ?? string.Empty);
            hash.AppendData(BitConverter.GetBytes(bytes.Length));
            hash.AppendData(bytes);
        }

        return Convert.ToHexString(hash.GetHashAndReset());
    }
}
