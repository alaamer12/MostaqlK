using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using MostaqlK.Core.Business;
using MostaqlK.Core.Conventions;
using MostaqlK.Core.Primitives;
using MostaqlK.Core.Shorthands;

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
    DateTime? EnrichmentErrorAtUtc);

internal static class ProjectionFactMapper
{
    public static ProjectionFact MapCurrent(SqliteDataReader reader)
    {
        DateTime observedAt = reader.IsDBNull(30)
            ? DateTime.UnixEpoch
            : ParseUtc(reader.GetString(30)) ?? DateTime.UnixEpoch;
        return Map(reader, reader.GetInt64(0), observedAt, eventId: null, contentHash: null);
    }

    public static ProjectionFact MapSnapshot(SqliteDataReader reader)
    {
        if (reader.IsDBNull(29) || reader.IsDBNull(30) || reader.IsDBNull(31))
        {
            throw new InvalidDataException("An authoritative project snapshot is missing its stable event identity or observation timestamp.");
        }

        DateTime observedAt = ParseUtc(reader.GetString(30))
            ?? throw new InvalidDataException("An authoritative project snapshot has an invalid observed_at_utc value.");
        return Map(reader, reader.GetInt64(32), observedAt, reader.GetString(29), reader.GetString(31));
    }

    private static ProjectionFact Map(
        SqliteDataReader reader,
        long sourceEventId,
        DateTime observedAtUtc,
        string? eventId,
        string? contentHash)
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

        DateTime? discoveredAt = ParseUtc(discoveredRaw);
        DateTime? enrichedAt = ParseUtc(enrichedRaw);
        DateTime? enrichmentErrorAt = ParseUtc(enrichmentErrorAtRaw);
        (decimal? budgetMin, decimal? budgetMax, decimal? budgetMid, string? budgetBand) = ParseBudget(budgetRaw);
        string? ownerKey = OwnerKey(source, ownerId, clientName);
        string projectKey = CanonicalEntityKey.ProjectKey(source, siteProjectId);
        string effectiveContentHash = contentHash ?? Hash(
            source, siteProjectId.ToString(CultureInfo.InvariantCulture), title, url, clientName, clientMeta,
            publishTimeNumber.ToString(CultureInfo.InvariantCulture), publishTimeText,
            proposalCount.ToString(CultureInfo.InvariantCulture), proposalCountText, description,
            budgetRaw, projectType, renewalPeriod, deliveryDays?.ToString(CultureInfo.InvariantCulture),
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
            Bounded(executorName, 256), Bounded(enrichmentError, 1_000), enrichmentErrorAt);
    }

    public static DateTime? ParseUtc(string? value) =>
        CanonicalTimestamp.TryParseUtc(value, out DateTimeOffset parsed)
            ? parsed.UtcDateTime
            : null;

    private static (decimal? Min, decimal? Max, decimal? Mid, string? Band) ParseBudget(string? raw)
    {
        if (DecimalRangeParser.TryParseRange(raw) is not { } range)
        {
            return (null, null, null, null);
        }

        const decimal maxDecimal18Scale2 = 9_999_999_999_999_999.99m;
        if (range.Min > maxDecimal18Scale2 || range.Max > maxDecimal18Scale2)
        {
            return (null, null, null, null);
        }

        decimal mid = (range.Min + range.Max) / 2m;
        string? band = BudgetBandProfile.ResolveBand(range);
        return (range.Min, range.Max, mid, band);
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
