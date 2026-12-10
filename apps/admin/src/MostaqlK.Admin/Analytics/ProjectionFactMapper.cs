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
    long InternalProjectId,
    long SourceEventId,
    string EventId,
    string SourceId,
    long SiteProjectId,
    string ProjectKey,
    string Title,
    string Url,
    string? ClientName,
    string? Description,
    string? OwnerKey,
    long? OwnerId,
    string SkillsText,
    string AssetsText,
    int PublishTimeNumber,
    string PublishTimeText,
    int ProposalCount,
    string ProposalCountText,
    int? DescriptionWordCount,
    bool HasListMarkers,
    string? BudgetRaw,
    decimal? BudgetMin,
    decimal? BudgetMax,
    decimal? BudgetMid,
    string? BudgetBand,
    int? DeliveryDays,
    string? ProjectStatus,
    string EnrichmentStatus,
    bool IsUnread,
    DateTime? DiscoveredAtUtc,
    DateTime? EnrichedAtUtc,
    DateTime ObservedAtUtc,
    string ContentHash,
    long SkillCount,
    long AssetCount,
    string? ClientMeta,
    string? ProjectType,
    string? RenewalPeriod,
    string? ExecutorName,
    string? EnrichmentError,
    DateTime? EnrichmentErrorAtUtc,
    string BudgetShape,
    string? BudgetCurrencyIso,
    string BudgetBillingUnit,
    string BudgetQualityStatus);

internal static class ProjectionFactMapper
{
    public static ProjectionFact MapCurrent(SqliteDataReader reader, SourceRegistry? registry = null)
    {
        DateTime observedAt = reader.IsDBNull(30)
            ? DateTime.UnixEpoch
            : ParseUtc(reader.GetString(30)) ?? DateTime.UnixEpoch;
        return Map(reader, reader.GetInt64(0), observedAt, eventId: null, contentHash: null, isSnapshot: false, registry);
    }

    public static ProjectionFact MapSnapshot(SqliteDataReader reader, SourceRegistry? registry = null)
    {
        if (reader.IsDBNull(29) || reader.IsDBNull(30) || reader.IsDBNull(31))
        {
            throw new InvalidDataException("An authoritative project snapshot is missing its stable event identity or observation timestamp.");
        }

        DateTime observedAt = ParseUtc(reader.GetString(30))
            ?? throw new InvalidDataException("An authoritative project snapshot has an invalid observed_at_utc value.");
        return Map(reader, reader.GetInt64(32), observedAt, reader.GetString(29), reader.GetString(31), isSnapshot: true, registry);
    }

    private static ProjectionFact Map(
        SqliteDataReader reader,
        long sourceEventId,
        DateTime observedAtUtc,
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
        string? persistedBudgetShape = isSnapshot && reader.FieldCount > 33 && !reader.IsDBNull(33) ? reader.GetString(33) : null;
        string? persistedBudgetCurrencyIso = isSnapshot && reader.FieldCount > 34 && !reader.IsDBNull(34) ? reader.GetString(34) : null;
        string? persistedBudgetBillingUnit = isSnapshot && reader.FieldCount > 35 && !reader.IsDBNull(35) ? reader.GetString(35) : null;
        string? persistedBudgetQualityStatus = isSnapshot && reader.FieldCount > 36 && !reader.IsDBNull(36) ? reader.GetString(36) : null;

        DateTime? discoveredAt = ParseUtc(discoveredRaw);
        DateTime? enrichedAt = ParseUtc(enrichedRaw);
        DateTime? enrichmentErrorAt = ParseUtc(enrichmentErrorAtRaw);
        (
            decimal? budgetMin,
            decimal? budgetMax,
            decimal? budgetMid,
            string? budgetBand,
            string budgetShape,
            string? budgetCurrencyIso,
            string budgetBillingUnit,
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
                registry);
        string? ownerKey = OwnerKey(source, ownerId, clientName);
        string projectKey = CanonicalEntityKey.ProjectKey(source, siteProjectId);
        string effectiveContentHash = contentHash ?? Hash(
            source, siteProjectId.ToString(CultureInfo.InvariantCulture), title, url, clientName, clientMeta,
            publishTimeNumber.ToString(CultureInfo.InvariantCulture), publishTimeText,
            proposalCount.ToString(CultureInfo.InvariantCulture), proposalCountText, description,
            budgetRaw, budgetShape, budgetCurrencyIso, budgetBillingUnit, budgetQualityStatus,
            projectType, renewalPeriod, deliveryDays?.ToString(CultureInfo.InvariantCulture),
            projectStatus, executorName, enrichmentStatus, enrichmentError, enrichmentErrorAtRaw,
            ownerId?.ToString(CultureInfo.InvariantCulture), isUnread.ToString(),
            discoveredRaw, enrichedRaw, skillCount.ToString(CultureInfo.InvariantCulture),
            assetCount.ToString(CultureInfo.InvariantCulture), skillHash, assetHash);
        string effectiveEventId = eventId
            ?? $"project:{reader.GetInt64(0).ToString(CultureInfo.InvariantCulture)}:{observedAtUtc.Ticks.ToString(CultureInfo.InvariantCulture)}:{effectiveContentHash}";

        const int maximumDescriptionCharacters = 100_000;
        bool truncated = description is { Length: > maximumDescriptionCharacters };
        string? countableDescription = truncated ? description![..maximumDescriptionCharacters] : description;
        int? wordCount = Presence.IsBlank(countableDescription)
            ? null
            : countableDescription.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        bool hasListMarkers = !string.IsNullOrEmpty(countableDescription) && (
            countableDescription.Contains('\n') || countableDescription.Contains("•") || countableDescription.Contains("، "));

        return new ProjectionFact(
            reader.GetInt64(0), sourceEventId, effectiveEventId, source, siteProjectId, projectKey,
            title ?? string.Empty, url ?? string.Empty, clientName, description, ownerKey, ownerId,
            skillHash, assetHash,
            publishTimeNumber, Required(publishTimeText, 128), proposalCount, Required(proposalCountText, 128),
            wordCount, hasListMarkers, Bounded(budgetRaw, 512), budgetMin, budgetMax, budgetMid, budgetBand,
            deliveryDays, Bounded(projectStatus, 128), Required(enrichmentStatus, 64), isUnread,
            discoveredAt, enrichedAt, observedAtUtc, effectiveContentHash, skillCount, assetCount,
            Bounded(clientMeta, 512), Bounded(projectType, 128), Bounded(renewalPeriod, 128),
            Bounded(executorName, 256), Bounded(enrichmentError, 1_000), enrichmentErrorAt,
            Bounded(budgetShape, 32) ?? "unset",
            Bounded(budgetCurrencyIso, 16),
            Bounded(budgetBillingUnit, 32) ?? "unknown",
            Bounded(budgetQualityStatus, 32) ?? CanonicalLineageMapping.Valid);
    }

    public static DateTime? ParseUtc(string? value) =>
        CanonicalTimestamp.TryParseUtc(value, out DateTimeOffset parsed)
            ? parsed.UtcDateTime
            : null;

    private static (
        decimal? Min,
        decimal? Max,
        decimal? Mid,
        string? Band,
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
            SourceRegistry? registry)
    {
        ISourceDescriptor? descriptor = registry is not null
            && SourceId.TryFrom(PlainString.From(source), out SourceId parsedId)
            && registry.TryGet(parsedId, out ISourceDescriptor? found)
            ? found
            : null;
        ISourceNormalizer normalizer = descriptor?.Normalizer ?? CanonicalValueNormalizer.Default;
        MoneyShape expectedShape = CanonicalEnum.TryParseOrDefault(
            descriptor?.ExpectedBudgetShape,
            MoneyShape.Range,
            ignoreCase: true);
        CurrencyIso defaultCurrency = descriptor?.Currency ?? CurrencyIso.Usd;
        LanguageTag primaryLanguage = descriptor?.PrimaryLanguage ?? LanguageTag.Arabic;
        SourceId resolvedSource = SourceId.TryFrom(PlainString.From(source), out SourceId validSource)
            ? validSource
            : SourceId.LegacyDefaultSource;

        NormalizedField<CanonicalMoney> normalized = normalizer.NormalizeBudget(
            resolvedSource,
            siteProjectId,
            raw,
            expectedShape,
            defaultCurrency,
            ExtractionPath.Projection,
            primaryLanguage,
            projectType,
            renewalPeriod);

        bool hasPersistedShape = !Presence.IsBlank(persistedShape);
        string shape = hasPersistedShape
            ? TextNormalization.CanonicalKey(persistedShape)
            : CanonicalLineageMapping.ToBudgetShapeCode(normalized.Value.Shape);
        string? currencyIso = hasPersistedShape
            ? Presence.NullIfBlank(persistedCurrencyIso)
            : normalized.Value.Currency?.ToString();
        string billingUnit = hasPersistedShape
            ? Presence.NullIfBlank(persistedBillingUnit) ?? CanonicalLineageMapping.ToBillingUnitCode(normalized.Value.Unit)
            : CanonicalLineageMapping.ToBillingUnitCode(normalized.Value.Unit);
        string qualityStatus = hasPersistedShape
            ? CanonicalLineageMapping.NormalizeQualityStatusCode(persistedQualityStatus)
            : CanonicalLineageMapping.ToQualityStatusCode(normalized.Lineage.QualityStatus);

        if (string.Equals(qualityStatus, CanonicalLineageMapping.Unrecoverable, StringComparison.Ordinal)
            || normalized.Lineage.QualityStatus == FieldQualityStatus.Unrecoverable
            || normalized.Value.MinAmount is not { } minAmount
            || normalized.Value.MaxAmount is not { } maxAmount)
        {
            return (null, null, null, null, shape, currencyIso, billingUnit, qualityStatus);
        }

        const decimal maxDecimal18Scale2 = 9_999_999_999_999_999.99m;
        if (minAmount > maxDecimal18Scale2 || maxAmount > maxDecimal18Scale2)
        {
            return (null, null, null, null, shape, currencyIso, billingUnit, qualityStatus);
        }

        decimal mid = normalized.Value.Midpoint ?? ((minAmount + maxAmount) / 2m);
        string? band = BudgetBandProfile.ResolveBand(new DecimalRange(minAmount, maxAmount))?.ToString();
        return (minAmount, maxAmount, mid, band, shape, currencyIso, billingUnit, qualityStatus);
    }

    private static string Required(string? value, int maximumLength) => Bounded(value, maximumLength) ?? string.Empty;

    internal static string? Bounded(string? value, int maximumLength)
    {
        if (value is null || value.Length <= maximumLength)
        {
            return value;
        }

        int length = maximumLength;
        if (length > 0 && char.IsHighSurrogate(value[length - 1]) && length < value.Length && char.IsLowSurrogate(value[length]))
        {
            length--;
        }

        return value[..length];
    }

    private static string? OwnerKey(string source, long? ownerId, string? clientName)
    {
        if (ownerId is { } id)
        {
            return CanonicalEntityKey.OwnerKey(source, id);
        }

        if (Presence.IsBlank(clientName))
        {
            return null;
        }

        string canonicalSource = TextNormalization.CanonicalKey(source);
        byte[] digest = SHA256.HashData(Encoding.UTF8.GetBytes(canonicalSource + "\n" + TextNormalization.CanonicalKey(clientName)));
        return $"{canonicalSource}:name:{Convert.ToHexStringLower(digest)[..16]}";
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
