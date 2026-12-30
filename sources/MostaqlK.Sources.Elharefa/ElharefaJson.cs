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
/// raw AND mapped through <see cref="Codes"/>/verified i18n labels recovered
/// from the site's own Angular bundle and locale files — unknown codes still
/// persist as raw-code attributes only.
/// </summary>
internal sealed class ElharefaJob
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

/// <summary>
/// Envelope of the paginated jobs listing (<c>GET /jobs?Index={i}&amp;Size={n}</c>).
/// Every <see cref="Items"/> entry is a complete job payload — the same shape
/// <c>find-by-permalink</c> returns — so bulk discovery needs no per-job calls.
/// </summary>
internal sealed class ElharefaJobListResponse
{
    [JsonPropertyName("items")] public List<ElharefaJob>? Items { get; set; }
    [JsonPropertyName("index")] public int? Index { get; set; }
    [JsonPropertyName("size")] public int? Size { get; set; }
    [JsonPropertyName("totalItems")] public int? TotalItems { get; set; }
    [JsonPropertyName("totalPages")] public int? TotalPages { get; set; }
}

internal sealed class ElharefaJobSkill
{
    [JsonPropertyName("id")] public string? Id { get; set; }
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("order")] public int? Order { get; set; }
}

internal sealed class ElharefaAttachment
{
    [JsonPropertyName("id")] public string? Id { get; set; }
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("url")] public string? Url { get; set; }
    [JsonPropertyName("size")] public long? Size { get; set; }
}

/// <summary>JSON boundary helpers — parse once, map to domain models.</summary>
internal static class ElharefaJson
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

    /// <summary>Parses a paginated <c>/jobs</c> envelope; returns null on malformed JSON.</summary>
    public static ElharefaJobListResponse? ParseJobList(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<ElharefaJobListResponse>(json, Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Verified enum maps recovered from the site's own Angular bundle
    /// (<c>main.*.js</c>, captured 2026-12-27) — the client maps these exact
    /// integer codes to the i18n labels in <c>assets/en-US.json</c>. Unknown
    /// codes return null so callers keep the raw code as an attribute instead
    /// of guessing semantics.
    /// </summary>
    public static class Codes
    {
        /// <summary><c>duration</c> — how long the freelancer is engaged.</summary>
        public static string? DurationLabel(int? code) => code switch
        {
            1 => "Immediately",
            2 => "Less than 1 month",
            3 => "1 - 3 months",
            4 => "3 - 6 months",
            5 => "More than 6 months",
            _ => null,
        };

        /// <summary><c>experience</c> — required freelancer seniority.</summary>
        public static string? ExperienceLabel(int? code) => code switch
        {
            1 => "Entry Level",
            2 => "Expert Level",
            3 => "Professional Level",
            _ => null,
        };

        /// <summary><c>commitment</c> — engagement arrangement.</summary>
        public static string? CommitmentLabel(int? code) => code switch
        {
            1 => "Freelance",
            2 => "Part Time - Work From Home",
            3 => "Full Time - Work From Home",
            _ => null,
        };

        /// <summary><c>jobType</c> — one-time project vs monthly engagement.</summary>
        public static string? JobTypeLabel(int? code) => code switch
        {
            1 => "Not Sure",
            2 => "One-Time Project",
            3 => "Monthly Project",
            _ => null,
        };

        /// <summary><c>currency</c> — ISO-style label for the numeric code.</summary>
        public static string? CurrencyLabel(int? code) => code switch
        {
            1 => "EGP",
            2 => "USD",
            3 => "SAR",
            4 => "AED",
            _ => null,
        };
    }

    /// <summary>Budget display text from the API's from/to pair plus currency, e.g. "8,000 - 12,000 EGP".
    /// An all-zero pair is the API's "no budget set" sentinel and yields null so the
    /// enrichment contract treats it as honest absence rather than a fake "0 - 0".</summary>
    public static string? BudgetText(ElharefaJob job)
    {
        decimal? from = job.BudgetFrom is > 0 ? job.BudgetFrom : null;
        decimal? to = job.BudgetTo is > 0 ? job.BudgetTo : null;
        if (from is null && to is null)
        {
            return null;
        }

        string range = (from, to) switch
        {
            ({ } lo, { } hi) when lo != hi => $"{FormatAmount(lo)} - {FormatAmount(hi)}",
            ({ } lo, _) => FormatAmount(lo),
            (_, { } hi) => FormatAmount(hi),
            _ => string.Empty,
        };
        return Codes.CurrencyLabel(job.Currency) is { } currency ? $"{range} {currency}" : range;
    }

    private static string FormatAmount(decimal value) =>
        value % 1 == 0
            ? value.ToString("0", System.Globalization.CultureInfo.InvariantCulture)
            : value.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Budget brand for domain mapping; null when <see cref="BudgetText(ElharefaJob)"/> yields no budget.</summary>
    public static MostaqlK.Types.Brands.BudgetText? BudgetValue(ElharefaJob job) =>
        BudgetText(job) is { } text ? MostaqlK.Types.Brands.BudgetText.From(PlainString.From(text)) : null;

    /// <summary>Display title: the API title, falling back to the permalink slug; trimmed, may be empty.</summary>
    public static string TitleText(ElharefaJob job, string slug) => (job.Title ?? slug).Trim();

    /// <summary>Proposal-count display text in invariant digits (empty when the API omits the field).</summary>
    public static PlainString ProposalCountText(ElharefaJob job) =>
        PlainString.From(job.TotalProposals?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty);

    /// <summary>
    /// Job-status code → Arabic display text, verified against the site's own
    /// <c>assets/ar-EG.json</c> <c>job_state</c> section and the Angular bundle's
    /// status enum (<c>0=Pending … 4=Deactivated, 5=Won→"success", 6=Lost,
    /// 7=NotCompleted, 8/9=Old*</c>). Unknown codes return null so enrichment
    /// fails honestly instead of guessing semantics.
    /// </summary>
    public static string? StatusText(int? status) => status switch
    {
        0 => "قيد الانتظار",
        1 => "مرفوض",
        2 => "مقبول",
        3 => "نشط",
        4 => "معطل",
        5 => "نجاح",
        6 => "لم يبدأ",
        7 => "غير مكتمل",
        8 => "غير محددة الحالة",
        9 => "غير محددة الحالة",
        _ => null,
    };

    /// <summary>Builds the lossless attribute rows for every non-canonical API field.</summary>
    public static List<ScrapedAttributeValue> BuildAttributes(ElharefaJob job, string slug, int ordinalSeed = 0)
    {
        var attributes = new List<ScrapedAttributeValue>();
        var ordinals = new Dictionary<(AttributeSectionKind, string), int>();

        int NextOrdinal(AttributeSectionKind section, string key)
        {
            var slot = (section, key);
            var next = ordinals.TryGetValue(slot, out var current) ? current : ordinalSeed;
            ordinals[slot] = next + 1;
            return next;
        }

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
                key, section, kind, raw, raw, unit, NextOrdinal(section, key));
            if (attribute is not null)
            {
                attributes.Add(attribute);
            }
        }

        void AddText(string key, AttributeSectionKind section, string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return;
            }

            var attribute = ScrapedAttributeValueFactory.Text(
                key, section, value, value, ordinal: NextOrdinal(section, key));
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
        AddText("job_type_label", AttributeSectionKind.Detail, Codes.JobTypeLabel(job.JobType));
        AddText("experience_label", AttributeSectionKind.Requirements, Codes.ExperienceLabel(job.Experience));
        AddText("commitment_label", AttributeSectionKind.Detail, Codes.CommitmentLabel(job.Commitment));
        AddText("duration_label", AttributeSectionKind.Detail, Codes.DurationLabel(job.Duration));
        AddText("currency_label", AttributeSectionKind.Budget, Codes.CurrencyLabel(job.Currency));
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
        var ordinals = new Dictionary<string, int>(StringComparer.Ordinal);

        int NextOrdinal(string key)
        {
            var next = ordinals.TryGetValue(key, out var current) ? current : 0;
            ordinals[key] = next + 1;
            return next;
        }

        void Add(string key, AttributeValueKind kind, object? value, string? unit = null)
        {
            if (value is null)
            {
                return;
            }

            var raw = System.Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture);
            var attribute = ScrapedAttributeValueFactory.Numeric(
                key, AttributeSectionKind.Client, kind, raw, raw, unit, NextOrdinal(key));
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
