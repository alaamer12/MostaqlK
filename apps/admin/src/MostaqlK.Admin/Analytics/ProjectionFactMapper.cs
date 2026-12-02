using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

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
    long AssetCount);

internal static class ProjectionFactMapper
{
    private static readonly Regex AmountPattern = new(@"\d[\d,]*(?:\.\d+)?", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static ProjectionFact MapCurrent(SqliteDataReader reader)
    {
        var observedAt = reader.IsDBNull(24)
            ? DateTime.UnixEpoch
            : ParseUtc(reader.GetString(24)) ?? DateTime.UnixEpoch;
        return Map(reader, reader.GetInt64(0), observedAt, eventId: null, contentHash: null);
    }

    public static ProjectionFact MapSnapshot(SqliteDataReader reader)
    {
        if (reader.IsDBNull(23) || reader.IsDBNull(24) || reader.IsDBNull(25))
        {
            throw new InvalidDataException("An authoritative project snapshot is missing its stable event identity or observation timestamp.");
        }

        var observedAt = ParseUtc(reader.GetString(24))
            ?? throw new InvalidDataException("An authoritative project snapshot has an invalid observed_at_utc value.");
        return Map(reader, reader.GetInt64(26), observedAt, reader.GetString(23), reader.GetString(25));
    }

    private static ProjectionFact Map(
        SqliteDataReader reader,
        long sourceEventId,
        DateTime observedAtUtc,
        string? eventId,
        string? contentHash)
    {
        var source = reader.GetString(1);
        var siteProjectId = reader.GetInt64(2);
        var title = reader.GetString(3);
        var url = reader.GetString(4);
        var clientName = reader.IsDBNull(5) ? null : reader.GetString(5);
        var publishTimeNumber = reader.IsDBNull(6) ? 0 : reader.GetInt32(6);
        var publishTimeText = reader.IsDBNull(7) ? string.Empty : reader.GetString(7);
        var proposalCount = reader.IsDBNull(8) ? 0 : reader.GetInt32(8);
        var proposalCountText = reader.IsDBNull(9) ? string.Empty : reader.GetString(9);
        var description = reader.IsDBNull(10) ? null : reader.GetString(10);
        var budgetRaw = reader.IsDBNull(11) ? null : reader.GetString(11);
        var deliveryDays = reader.IsDBNull(12) ? (int?)null : reader.GetInt32(12);
        var projectStatus = reader.IsDBNull(13) ? null : reader.GetString(13);
        var enrichmentStatus = reader.IsDBNull(14) ? "Pending" : reader.GetString(14);
        var ownerId = reader.IsDBNull(15) ? (long?)null : reader.GetInt64(15);
        var isUnread = !reader.IsDBNull(16) && reader.GetInt64(16) != 0;
        var discoveredRaw = reader.IsDBNull(17) ? null : reader.GetString(17);
        var enrichedRaw = reader.IsDBNull(18) ? null : reader.GetString(18);
        var skillCount = reader.GetInt64(19);
        var assetCount = reader.GetInt64(20);
        var skillHash = reader.GetString(21);
        var assetHash = reader.GetString(22);

        var discoveredAt = ParseUtc(discoveredRaw);
        var enrichedAt = ParseUtc(enrichedRaw);
        var (budgetMin, budgetMax, budgetMid, budgetBand) = ParseBudget(budgetRaw);
        var ownerKey = OwnerKey(source, ownerId, clientName);
        var projectKey = $"{source}:{siteProjectId.ToString(CultureInfo.InvariantCulture)}";
        var effectiveContentHash = contentHash ?? Hash(
            source, siteProjectId.ToString(CultureInfo.InvariantCulture), title, url, clientName,
            publishTimeNumber.ToString(CultureInfo.InvariantCulture), publishTimeText,
            proposalCount.ToString(CultureInfo.InvariantCulture), proposalCountText, description,
            budgetRaw, deliveryDays?.ToString(CultureInfo.InvariantCulture), projectStatus,
            enrichmentStatus, ownerId?.ToString(CultureInfo.InvariantCulture), isUnread.ToString(),
            discoveredRaw, enrichedRaw, skillCount.ToString(CultureInfo.InvariantCulture),
            assetCount.ToString(CultureInfo.InvariantCulture), skillHash, assetHash);
        var effectiveEventId = eventId
            ?? $"project:{reader.GetInt64(0).ToString(CultureInfo.InvariantCulture)}:{observedAtUtc.Ticks.ToString(CultureInfo.InvariantCulture)}:{effectiveContentHash}";

        const int maximumDescriptionCharacters = 100_000;
        var truncated = description is { Length: > maximumDescriptionCharacters };
        var countableDescription = truncated ? description![..maximumDescriptionCharacters] : description;
        var wordCount = countableDescription is null || string.IsNullOrWhiteSpace(countableDescription)
            ? (int?)null
            : countableDescription.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        var hasListMarkers = !string.IsNullOrEmpty(countableDescription) && (
            countableDescription.Contains('\n') || countableDescription.Contains("•") || countableDescription.Contains("، "));

        return new ProjectionFact(
            reader.GetInt64(0), sourceEventId, effectiveEventId, source, siteProjectId, projectKey,
            title ?? string.Empty, url ?? string.Empty, clientName, description, ownerKey, ownerId,
            skillHash, assetHash,
            publishTimeNumber, Required(publishTimeText, 128), proposalCount, Required(proposalCountText, 128),
            wordCount, hasListMarkers, Bounded(budgetRaw, 512), budgetMin, budgetMax, budgetMid, budgetBand,
            deliveryDays, Bounded(projectStatus, 128), Required(enrichmentStatus, 64), isUnread,
            discoveredAt, enrichedAt, observedAtUtc, effectiveContentHash, skillCount, assetCount);
    }

    public static DateTime? ParseUtc(string? value) =>
        DateTime.TryParse(value, CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var parsed)
            ? DateTime.SpecifyKind(parsed, DateTimeKind.Utc)
            : null;

    private static (decimal? Min, decimal? Max, decimal? Mid, string? Band) ParseBudget(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return (null, null, null, null);
        }

        var amounts = new List<decimal>(2);
        foreach (Match match in AmountPattern.Matches(raw))
        {
            if (decimal.TryParse(match.Value.Replace(",", string.Empty), NumberStyles.Any,
                    CultureInfo.InvariantCulture, out var amount))
            {
                amounts.Add(amount);
                if (amounts.Count == 2)
                {
                    break;
                }
            }
        }

        if (amounts.Count == 0 || amounts.Any(amount => amount > 9_999_999_999_999_999.99m))
        {
            return (null, null, null, null);
        }

        var min = amounts.Count == 1 ? amounts[0] : Math.Min(amounts[0], amounts[1]);
        var max = amounts.Count == 1 ? amounts[0] : Math.Max(amounts[0], amounts[1]);
        var mid = (min + max) / 2m;
        var band = mid < 100m ? "lt_100" : mid < 500m ? "100_499" : mid < 1000m ? "500_999" : "gte_1000";
        return (min, max, mid, band);
    }

    private static string Required(string? value, int maximumLength) => Bounded(value, maximumLength) ?? string.Empty;

    internal static string? Bounded(string? value, int maximumLength)
    {
        if (value is null || value.Length <= maximumLength)
        {
            return value;
        }

        var length = maximumLength;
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
            return $"{source}:owner:{id.ToString(CultureInfo.InvariantCulture)}";
        }

        if (string.IsNullOrWhiteSpace(clientName))
        {
            return null;
        }

        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(source + "\n" + clientName.Trim().ToLowerInvariant()));
        return $"{source}:name:{Convert.ToHexString(digest)[..16].ToLowerInvariant()}";
    }

    private static string Hash(params string?[] values)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var value in values)
        {
            var bytes = Encoding.UTF8.GetBytes(value ?? string.Empty);
            hash.AppendData(BitConverter.GetBytes(bytes.Length));
            hash.AppendData(bytes);
        }

        return Convert.ToHexString(hash.GetHashAndReset());
    }
}
