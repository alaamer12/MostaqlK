using System.Text.Json;
using System.Text.Json.Serialization;
using MostaqlK.Models;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Sources.Elharefa;

/// <summary>
/// Typed DTO for the public Elharefa job payload
/// (<c>GET https://api.elharefa.com/jobs/find-by-permalink/{slug}</c> and
/// <c>/jobs/{id}</c>). Field names are the API's own camelCase contract,
/// verified against live responses (ADR-0022 probe capture). Numeric enum
/// fields (<c>jobType</c>, <c>category</c>, <c>experience</c>,
/// <c>commitment</c>, <c>duration</c>, <c>status</c>, <c>currency</c>) are kept
/// raw — their code maps are not public, so they persist as attributes rather
/// than guessed labels.
/// </summary>
public sealed class ElharefaJob
{
    [JsonPropertyName("id")] public string? Id { get; set; }
    [JsonPropertyName("ownerId")] public string? OwnerId { get; set; }
    [JsonPropertyName("title")] public string? Title { get; set; }
    [JsonPropertyName("details")] public string? Details { get; set; }
    [JsonPropertyName("category")] public int? Category { get; set; }
    [JsonPropertyName("experience")] public int? Experience { get; set; }
    [JsonPropertyName("commitment")] public int? Commitment { get; set; }
    [JsonPropertyName("jobType")] public int? JobType { get; set; }
    [JsonPropertyName("duration")] public int? Duration { get; set; }
    [JsonPropertyName("deadline")] public string? Deadline { get; set; }
    [JsonPropertyName("budgetFrom")] public decimal? BudgetFrom { get; set; }
    [JsonPropertyName("budgetTo")] public decimal? BudgetTo { get; set; }
    [JsonPropertyName("currency")] public int? Currency { get; set; }
    [JsonPropertyName("status")] public int? Status { get; set; }
    [JsonPropertyName("totalProposals")] public int? TotalProposals { get; set; }
    [JsonPropertyName("permaLink")] public string? PermaLink { get; set; }
    [JsonPropertyName("commission")] public decimal? Commission { get; set; }
    [JsonPropertyName("tax")] public decimal? Tax { get; set; }
    [JsonPropertyName("created")] public string? Created { get; set; }
    [JsonPropertyName("lastModified")] public string? LastModified { get; set; }
    [JsonPropertyName("totalRating")] public decimal? TotalRating { get; set; }
    [JsonPropertyName("totalReviews")] public int? TotalReviews { get; set; }
    [JsonPropertyName("jobSkills")] public List<ElharefaJobSkill>? JobSkills { get; set; }
    [JsonPropertyName("attachments")] public List<ElharefaAttachment>? Attachments { get; set; }
}

public sealed class ElharefaJobSkill
{
    [JsonPropertyName("id")] public string? Id { get; set; }
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("order")] public int? Order { get; set; }
}

public sealed class ElharefaAttachment
{
    [JsonPropertyName("id")] public string? Id { get; set; }
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("url")] public string? Url { get; set; }
    [JsonPropertyName("size")] public long? Size { get; set; }
}

/// <summary>JSON boundary helpers — parse once, map to domain models.</summary>
public static class ElharefaJson
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    /// <summary>Parses an API job payload; returns null on malformed JSON.</summary>
    public static ElharefaJob? ParseJob(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<ElharefaJob>(json, Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Extracts job slugs from <c>jobs-sitemap.xml</c>: every
    /// <c>&lt;loc&gt;…/{lang}/jobs/o/{slug}&lt;/loc&gt;</c> entry, deduplicated
    /// across the ar/en locale twins, preserving document order.
    /// </summary>
    public static IReadOnlyList<string> ExtractJobSlugs(string sitemapXml, int maxCount = 12)
    {
        var slugs = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var searchFrom = 0;
        while (slugs.Count < maxCount)
        {
            var open = sitemapXml.IndexOf("<loc>", searchFrom, StringComparison.OrdinalIgnoreCase);
            if (open < 0)
            {
                break;
            }

            var close = sitemapXml.IndexOf("</loc>", open + 5, StringComparison.OrdinalIgnoreCase);
            if (close < 0)
            {
                break;
            }

            searchFrom = close + 6;
            var url = sitemapXml[(open + 5)..close].Trim();
            var cut = url.IndexOfAny(['?', '#']);
            var path = (cut < 0 ? url : url[..cut]).TrimEnd('/');
            const string marker = "/jobs/o/";
            var index = path.LastIndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (index < 0)
            {
                continue;
            }

            var slug = path[(index + marker.Length)..];
            if (slug.Length > 0 && seen.Add(slug))
            {
                slugs.Add(slug);
            }
        }

        return slugs;
    }

    /// <summary>Budget display text from the API's from/to pair, e.g. "8,000 - 12,000".</summary>
    public static string? BudgetText(ElharefaJob job)
    {
        if (job.BudgetFrom is null && job.BudgetTo is null)
        {
            return null;
        }

        var from = job.BudgetFrom?.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) ?? "0";
        var to = job.BudgetTo?.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        return to is null ? from : $"{from} - {to}";
    }

    /// <summary>
    /// Status code → display text. Only the open-job code observed live
    /// (<c>status: 2</c>) is mapped; every other code returns null so the
    /// enrichment contract fails honestly instead of guessing semantics.
    /// </summary>
    public static string? StatusText(int? status) => status switch
    {
        2 => "مفتوحة",
        _ => null,
    };

    /// <summary>Builds the lossless attribute rows for every non-canonical API field.</summary>
    public static List<ScrapedAttributeValue> BuildAttributes(ElharefaJob job, string slug, int ordinalSeed = 0)
    {
        var attributes = new List<ScrapedAttributeValue>();
        var ordinal = ordinalSeed;

        void Add(string key, AttributeSectionKind section, AttributeValueKind kind, object? value, string? unit = null)
        {
            if (value is null)
            {
                return;
            }

            var raw = value is string s ? s : System.Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture);
            if (string.IsNullOrWhiteSpace(raw))
            {
                return;
            }

            var attribute = ScrapedAttributeValueFactory.Numeric(
                key, section, kind, raw, raw, unit, ordinal++);
            if (attribute is not null)
            {
                attributes.Add(attribute);
            }
        }

        Add("job_type", AttributeSectionKind.Detail, AttributeValueKind.Count, job.JobType, "code");
        Add("category", AttributeSectionKind.Requirements, AttributeValueKind.Count, job.Category, "code");
        Add("experience", AttributeSectionKind.Requirements, AttributeValueKind.Count, job.Experience, "code");
        Add("commitment", AttributeSectionKind.Detail, AttributeValueKind.Count, job.Commitment, "code");
        Add("duration", AttributeSectionKind.Detail, AttributeValueKind.Count, job.Duration, "code");
        Add("status", AttributeSectionKind.Detail, AttributeValueKind.Count, job.Status, "code");
        Add("currency", AttributeSectionKind.Budget, AttributeValueKind.Count, job.Currency, "code");
        Add("budget_from", AttributeSectionKind.Budget, AttributeValueKind.Money, job.BudgetFrom);
        Add("budget_to", AttributeSectionKind.Budget, AttributeValueKind.Money, job.BudgetTo);
        Add("commission", AttributeSectionKind.Budget, AttributeValueKind.Decimal, job.Commission, "%");
        Add("tax", AttributeSectionKind.Budget, AttributeValueKind.Decimal, job.Tax, "%");
        Add("deadline", AttributeSectionKind.Detail, AttributeValueKind.Date, job.Deadline);
        Add("created", AttributeSectionKind.Detail, AttributeValueKind.Date, job.Created);
        Add("last_modified", AttributeSectionKind.Detail, AttributeValueKind.Date, job.LastModified);
        Add("perma_link", AttributeSectionKind.Meta, AttributeValueKind.Reference, job.PermaLink);
        Add("job_slug", AttributeSectionKind.Meta, AttributeValueKind.Reference, slug);
        Add("owner_key", AttributeSectionKind.Client, AttributeValueKind.Reference, job.OwnerId);
        Add("total_rating", AttributeSectionKind.Client, AttributeValueKind.Decimal, job.TotalRating);
        Add("total_reviews", AttributeSectionKind.Client, AttributeValueKind.Count, job.TotalReviews);

        return attributes;
    }

    /// <summary>Owner-side attribute rows (client counters embedded in the job payload).</summary>
    public static List<ScrapedAttributeValue> BuildOwnerAttributes(ElharefaJob job)
    {
        var attributes = new List<ScrapedAttributeValue>();
        void Add(string key, AttributeValueKind kind, object? value, string? unit = null)
        {
            if (value is null)
            {
                return;
            }

            var raw = System.Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture);
            var attribute = ScrapedAttributeValueFactory.Numeric(
                key, AttributeSectionKind.Client, kind, raw, raw, unit, attributes.Count);
            if (attribute is not null)
            {
                attributes.Add(attribute);
            }
        }

        Add("total_rating", AttributeValueKind.Decimal, job.TotalRating);
        Add("total_reviews", AttributeValueKind.Count, job.TotalReviews);
        return attributes;
    }
}
