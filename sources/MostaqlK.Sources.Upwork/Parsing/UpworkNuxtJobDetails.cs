using System.Globalization;
using HtmlAgilityPack;
using MostaqlK.Core.Formatting;
using MostaqlK.Core.Parsing;
using MostaqlK.Core.Primitives;
using MostaqlK.Models;
using MostaqlK.Sources.Upwork.Persistence;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Sources.Upwork.Parsing;

/// <summary>
/// Builds <see cref="ProjectDetails"/> from Upwork's embedded Nuxt SSR payload
/// (<c>__NUXT_DATA__</c> → <c>vuex.jobDetails</c>). The modern job page renders
/// client facts (budget, engagement, buyer stats) exclusively from this payload —
/// the anonymous DOM no longer carries a client card or numeric budget — so this
/// path is the authoritative detail source when present. Every payload fact that
/// has no canonical column is emitted as a typed attribute (ADR-0022); nothing is
/// guessed: absent payload fields stay absent.
/// </summary>
internal static class UpworkNuxtJobDetails
{
    public static ProjectDetails? TryBuild(
        SiteProjectId projectId,
        string html,
        HtmlDocument doc,
        TimeProvider? clock)
    {
        var root = UpworkNuxtData.TryLoad(html);
        var jobDetails = UpworkNuxtData.Map(UpworkNuxtData.At(root, "vuex.jobDetails"));
        var job = UpworkNuxtData.Map(UpworkNuxtData.At(jobDetails, "job"));
        if (job is null)
        {
            return null;
        }

        var seo = UpworkNuxtData.Map(UpworkNuxtData.At(jobDetails, "seo"));
        var buyer = UpworkNuxtData.Map(UpworkNuxtData.At(jobDetails, "buyer"));
        var activity = UpworkNuxtData.Map(UpworkNuxtData.At(job, "clientActivity"));
        var budgetInfo = UpworkNuxtData.Map(UpworkNuxtData.At(job, "budget"));
        var extendedBudget = UpworkNuxtData.Map(UpworkNuxtData.At(job, "extendedBudgetInfo"));
        var engagement = UpworkNuxtData.Map(UpworkNuxtData.At(job, "engagementDuration"));
        var category = UpworkNuxtData.Map(UpworkNuxtData.At(job, "category"));
        var categoryGroup = UpworkNuxtData.Map(UpworkNuxtData.At(job, "categoryGroup"));
        var segmentation = UpworkNuxtData.List(UpworkNuxtData.At(job, "segmentationData"));
        var qualifications = UpworkNuxtData.Map(UpworkNuxtData.At(job, "qualifications"));
        var company = UpworkNuxtData.Map(UpworkNuxtData.At(buyer, "company"));
        var companyProfile = UpworkNuxtData.Map(UpworkNuxtData.At(company, "profile"));
        var buyerStats = UpworkNuxtData.Map(UpworkNuxtData.At(buyer, "stats"));
        var buyerLocation = UpworkNuxtData.Map(UpworkNuxtData.At(buyer, "location"));
        var buyerJobs = UpworkNuxtData.Map(UpworkNuxtData.At(buyer, "jobs"));

        var fields = new Dictionary<FieldKey, FieldResolution>();
        var mismatches = new List<FieldMismatch>();
        var attributes = new List<ScrapedAttributeValue>();

        EmitPayloadAttributes(job, activity, extendedBudget, budgetInfo, engagement,
            category, categoryGroup, segmentation, qualifications, attributes);

        // ---- Canonical fields -------------------------------------------------

        var title = UpworkNuxtData.Str(UpworkNuxtData.At(job, "title"));
        if (string.IsNullOrWhiteSpace(title))
        {
            title = UpworkNuxtData.Str(UpworkNuxtData.At(seo, "title"));
        }

        if (string.IsNullOrWhiteSpace(title))
        {
            return null;
        }

        var description = UpworkNuxtData.Str(UpworkNuxtData.At(job, "description")) ?? string.Empty;
        var canonicalUrl = UpworkNuxtData.Str(UpworkNuxtData.At(seo, "url"))
            ?? UpworkDetailParserDomCanonical(doc);

        var currency = UpworkNuxtData.Str(UpworkNuxtData.At(budgetInfo, "currencyCode")) ?? "USD";
        var budgetAmount = UpworkNuxtData.Num(UpworkNuxtData.At(budgetInfo, "amount"));
        var hourlyMin = UpworkNuxtData.Num(UpworkNuxtData.At(extendedBudget, "hourlyBudgetMin"));
        var hourlyMax = UpworkNuxtData.Num(UpworkNuxtData.At(extendedBudget, "hourlyBudgetMax"));
        var hideBudget = UpworkNuxtData.Bool(UpworkNuxtData.At(job, "hideBudget"));

        var projectType = ReadDisplayedEngagementType(doc)
            ?? InferEngagementType(job, budgetAmount, hourlyMin, hourlyMax);
        // When Upwork withholds the amount (hourlyBudgetType=NOT_PROVIDED,
        // contract-to-hire), the page's pricing slot still displays the
        // engagement descriptor ("Hourly"/"Fixed-price") — store that verbatim
        // rather than dropping the row, and let the typed budget_* attributes
        // carry the absent amounts.
        var budgetText = BuildBudgetText(budgetAmount, hourlyMin, hourlyMax, currency, hideBudget)
            ?? projectType;
        if (string.IsNullOrWhiteSpace(budgetText))
        {
            budgetText = null;
        }


        var (proposalCount, proposalText) = ReadProposalsFromPayload(activity);
        var publishIso = UpworkNuxtData.Str(UpworkNuxtData.At(job, "publishTime"))
            ?? UpworkNuxtData.Str(UpworkNuxtData.At(job, "postedOn"));
        var (publishNumber, publishText) = ParsePublishTime(publishIso);

        var engagementWeeks = UpworkNuxtData.Num(UpworkNuxtData.At(engagement, "weeks"));
        DurationDays? deliveryDays = engagementWeeks is > 0
            ? DurationDays.From(PlainInt.From((int)Math.Min(engagementWeeks.Value * 7, int.MaxValue)))
            : null;


        Record(fields, FieldKey.Title, title, ExtractionPath.Structural);
        Record(fields, FieldKey.Description, description, ExtractionPath.Structural);
        Record(fields, FieldKey.Budget, budgetText, ExtractionPath.Structural);
        Record(fields, FieldKey.ProjectType, projectType, ExtractionPath.Structural);
        Record(fields, FieldKey.ProposalCount, proposalText, ExtractionPath.Structural);
        Record(fields, FieldKey.PublishedDate, publishText, ExtractionPath.Structural);
        Record(fields, FieldKey.Skills, string.Join(", ", ExtractSkillsFromPayload(job)), ExtractionPath.Structural);

        // ---- Owner ------------------------------------------------------------
        // Upwork hides individual-client names from anonymous visitors; the company
        // name is used when the site exposes it, otherwise an honest generic label.
        // OwnerId keys on a buyer fingerprint (location + contract date + spend +
        // profile) so distinct anonymous clients do not collapse into one row.

        var buyerCountry = UpworkNuxtData.Str(UpworkNuxtData.At(buyerLocation, "country"));
        var buyerCity = UpworkNuxtData.Str(UpworkNuxtData.At(buyerLocation, "city"));
        var companyName = UpworkNuxtData.Str(UpworkNuxtData.At(company, "name"));
        // Upwork hides individual-client names from anonymous visitors; a
        // company name is used when exposed, otherwise identity is honestly
        // 'anonymous' — the display layer renders the label (ADR-0023).
        var ownerName = companyName ?? string.Empty;
        var fingerprint = string.Join("|",
            companyName ?? string.Empty,
            UpworkNuxtData.Str(UpworkNuxtData.At(company, "companyId")) ?? string.Empty,
            buyerCountry ?? string.Empty,
            buyerCity ?? string.Empty,
            UpworkNuxtData.Str(UpworkNuxtData.At(company, "contractDate")) ?? string.Empty,
            UpworkNuxtData.Num(UpworkNuxtData.At(UpworkNuxtData.Map(UpworkNuxtData.At(buyerStats, "totalCharges")), "amount"))?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            UpworkNuxtData.Str(UpworkNuxtData.At(companyProfile, "industry")) ?? string.Empty,
            UpworkNuxtData.Num(UpworkNuxtData.At(companyProfile, "size"))?.ToString(CultureInfo.InvariantCulture) ?? string.Empty);
        if (fingerprint.Trim('|').Length == 0)
        {
            // No buyer facts at all: key the anonymous identity on the project
            // itself so distinct clients never collapse into one owner row.
            fingerprint = canonicalUrl ?? projectId.ToString();
        }

        Record(fields, FieldKey.OwnerName, ownerName, ExtractionPath.Structural);

        var owner = new Owner
        {
            Source = UpworkSource.Instance.Id,
            Name = PlainString.From(ownerName),
            OwnerId = OwnerId.From(PlainLong.From(StableHash(fingerprint))),
            Rating = RatingFromScore(UpworkNuxtData.Num(UpworkNuxtData.At(buyerStats, "score"))),
            CompletedProjectsCount = CountFrom(UpworkNuxtData.At(buyerStats, "totalAssignments")),
            RegisteredAt = DateOnlyFrom(UpworkNuxtData.Str(UpworkNuxtData.At(company, "contractDate"))),
            Attributes = BuildOwnerAttributes(buyer, buyerStats, buyerLocation, company, companyProfile, buyerJobs, fingerprint),
        };

        var clientMeta = string.Join(", ", new[] { buyerCity, buyerCountry }
            .Where(s => !string.IsNullOrWhiteSpace(s)));

        // Canonical shapes (ADR-0023) via the shared owner also used by the
        // Bronze projector — live writes and re-projection cannot disagree.
        var shapes = UpworkShapes.Derive(
            budgetAmount is > 0 ? (decimal)budgetAmount.Value : null,
            hourlyMin is > 0 ? (decimal)hourlyMin.Value : null,
            hourlyMax is > 0 ? (decimal)hourlyMax.Value : null,
            currency, budgetText is not null,
            engagementWeeks is > 0 ? (decimal)engagementWeeks.Value : null,
            !string.IsNullOrWhiteSpace(ownerName));

        var now = UtcTimestamp.Now(clock);
        var details = new ProjectDetails
        {
            ProjectId = projectId,
            Title = ProjectTitle.From(PlainString.From(title)),
            Url = ProjectUrl.TryFrom(PlainString.From(canonicalUrl ?? string.Empty), out var parsedUrl)
                ? parsedUrl
                : default,
            Description = PlainString.From(description),
            Budget = string.IsNullOrWhiteSpace(budgetText) ? null : ScrapedText.Budget(PlainString.From(budgetText)),
            BudgetShape = shapes.BudgetShape,
            BudgetMin = shapes.BudgetMin,
            BudgetMax = shapes.BudgetMax,
            BudgetCurrency = shapes.BudgetCurrency,
            DurationShape = shapes.DurationShape,
            ClientIdentityState = shapes.ClientIdentity,
            ProjectType = string.IsNullOrWhiteSpace(projectType) ? null : ScrapedText.ProjectType(PlainString.From(projectType)),
            ProjectStatus = ScrapedText.ProjectStatus(UpworkStates.Open),
            DeliveryDays = deliveryDays,
            ClientMeta = string.IsNullOrWhiteSpace(clientMeta) ? null : ScrapedText.ClientMeta(PlainString.From(clientMeta)),
            PublishTimeNumber = publishNumber,
            PublishTimeText = PlainString.From(publishText),
            ProposalCount = ProposalCount.From(PlainInt.From(Math.Max(0, proposalCount))),
            ProposalCountText = PlainString.From(proposalText),
            Skills = MergeSkills(ExtractSkillsFromPayload(job), ExtractSkills(doc)),
            Owner = owner,
            Attachments = [],
            Bidders = [],
            EnrichmentStatus = EnrichmentStatus.Enriched,
            DiscoveredAt = now,
            EnrichedAt = now,
            FieldProvenance = fields,
            Mismatches = mismatches,
        };

        details.Attributes = attributes
            .Concat(ScrapedAttributeValueFactory.FromMetaTags(ExtractMetaTags(doc.DocumentNode)))
            .ToList();
        return details;
    }

    // ---- Payload → canonical helpers ----------------------------------------

    private static string? BuildBudgetText(
        double? amount, double? hourlyMin, double? hourlyMax, string currency, bool hideBudget)
    {
        if (hideBudget)
        {
            return "Budget hidden";
        }

        if (hourlyMin is > 0 || hourlyMax is > 0)
        {
            var min = hourlyMin is > 0 ? FormatMoney(hourlyMin.Value, currency, "/hr") : string.Empty;
            var max = hourlyMax is > 0 ? FormatMoney(hourlyMax.Value, currency, "/hr") : string.Empty;
            if (min.Length > 0 && max.Length > 0)
            {
                return $"{min} – {max}";
            }

            return min.Length > 0 ? min : max;
        }

        if (amount is > 0)
        {
            return FormatMoney(amount.Value, currency, string.Empty);
        }

        return null;
    }

    private static string FormatMoney(double value, string currency, string suffix)
    {
        var formatted = FormatDecimal(value);
        var symbol = string.Equals(currency, "USD", StringComparison.OrdinalIgnoreCase) ? "$" : string.Empty;
        var amount = symbol.Length > 0
            ? (string.Equals(suffix, string.Empty, StringComparison.Ordinal) ? $"{symbol}{formatted} {currency}" : $"{symbol}{formatted}")
            : $"{formatted} {currency}";
        return string.IsNullOrEmpty(suffix) ? amount : $"{amount}{suffix}";
    }

    private static string FormatDecimal(double value) =>
        value % 1 == 0
            ? value.ToString("0", CultureInfo.InvariantCulture)
            : value.ToString("0.00", CultureInfo.InvariantCulture);

    private static string? FormatDecimalOrNull(double? value) =>
        value is { } d ? FormatDecimal(d) : null;

    private static string? ReadDisplayedEngagementType(HtmlDocument doc)
    {
        var scope = doc.DocumentNode.SelectSingleNode("//*[@data-test='job-details']")
            ?? doc.DocumentNode.SelectSingleNode("//div[contains(@class, 'job-details')]")
            ?? doc.DocumentNode;
        // Visible text only — script/style bodies (incl. the Nuxt payload's
        // hourlyBudget* keys) must not feed keyword matching.
        var builder = new System.Text.StringBuilder();
        foreach (var textNode in scope.SelectNodes(".//text()") ?? Enumerable.Empty<HtmlAgilityPack.HtmlNode>())
        {
            if (textNode.ParentNode?.Name is "script" or "style")
            {
                continue;
            }

            builder.Append(textNode.InnerText).Append(' ');
        }

        var text = HtmlStructureEngine.Normalize(PlainString.From(HtmlEntity.DeEntitize(builder.ToString()))).Value;
        if (text.Contains("Fixed-price", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Fixed price", StringComparison.OrdinalIgnoreCase))
        {
            return "Fixed-price";
        }

        if (text.Contains("Hourly", StringComparison.OrdinalIgnoreCase))
        {
            return "Hourly";
        }

        return null;
    }

    private static string? InferEngagementType(
        IReadOnlyDictionary<string, object?> job,
        double? budgetAmount,
        double? hourlyMin,
        double? hourlyMax)
    {
        if (hourlyMin is > 0 || hourlyMax is > 0)
        {
            return "Hourly";
        }

        if (budgetAmount is > 0)
        {
            return "Fixed-price";
        }

        var workload = UpworkNuxtData.Str(UpworkNuxtData.At(job, "workload"));
        if (workload?.Contains("hrs/week", StringComparison.OrdinalIgnoreCase) == true)
        {
            return "Hourly";
        }

        return null;
    }

    private static (int Count, string Text) ReadProposalsFromPayload(
        IReadOnlyDictionary<string, object?>? activity)
    {
        var total = UpworkNuxtData.Int64(UpworkNuxtData.At(activity, "totalApplicants"));
        if (total is null)
        {
            return (0, string.Empty);
        }

        var count = (int)Math.Clamp(total.Value, 0, int.MaxValue);
        return (count, count == 1 ? "1 proposal" : $"{count} proposals");
    }

    private static (NonNegativeInt Number, string Text) ParsePublishTime(string? iso)
    {
        if (string.IsNullOrWhiteSpace(iso)
            || !CanonicalTimestamp.TryParseUtc(iso, out var timestamp))
        {
            return (NonNegativeInt.Zero, string.Empty);
        }

        var unix = Math.Max(0L, timestamp.ToUnixTimeSeconds());
        return (NonNegativeInt.From(PlainInt.From((int)Math.Min(unix, int.MaxValue))),
            timestamp.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
    }

    private static RatingScore? RatingFromScore(double? score) =>
        score is >= 0 and <= 5 ? RatingScore.From(PlainDouble.From(score.Value)) : null;

    private static NonNegativeInt? CountFrom(object? value) =>
        UpworkNuxtData.Int64(value) is { } n && n >= 0
            ? NonNegativeInt.From(PlainInt.From((int)Math.Min(n, int.MaxValue)))
            : null;

    private static NonEmptyString? DateOnlyFrom(string? iso) =>
        !string.IsNullOrWhiteSpace(iso) && iso.Length >= 10
            ? NonEmptyString.From(PlainString.From(iso[..10]))
            : null;

    private static string? UpworkDetailParserDomCanonical(HtmlDocument doc) =>
        doc.DocumentNode.SelectSingleNode("//link[@rel='canonical']")?.GetAttributeValue("href", string.Empty) is { Length: > 0 } href
            ? HtmlEntity.DeEntitize(href)
            : null;

    private static List<ProjectSkill> ExtractSkills(HtmlDocument doc)
    {
        var skills = new List<ProjectSkill>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var link in doc.DocumentNode.SelectNodes("//a[contains(@href, '/skills/')]") ?? Enumerable.Empty<HtmlNode>())
        {
            var name = HtmlStructureEngine.Normalize(PlainString.From(HtmlEntity.DeEntitize(link.InnerText))).Value;
            if (string.IsNullOrWhiteSpace(name) || name.Length > 80 || !seen.Add(name))
            {
                continue;
            }

            var href = link.GetAttributeValue("href", string.Empty);
            skills.Add(new ProjectSkill
            {
                Name = SkillName.From(PlainString.From(name)),
                Url = string.IsNullOrEmpty(href) ? null : UpworkSource.Instance.BuildAbsoluteUrl(PlainString.From(href)),
            });
        }

        return skills;
    }

    private static List<ProjectSkill> MergeSkills(
        IEnumerable<string> payloadSkillNames,
        List<ProjectSkill> domSkills)
    {
        var merged = new List<ProjectSkill>(domSkills.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var skill in domSkills)
        {
            if (seen.Add(skill.Name.Primitive.Value))
            {
                merged.Add(skill);
            }
        }

        foreach (var rawName in payloadSkillNames)
        {
            var trimmed = rawName.Trim();
            if (trimmed.Length > 0 && trimmed.Length <= 80 && seen.Add(trimmed))
            {
                merged.Add(new ProjectSkill
                {
                    Name = SkillName.From(PlainString.From(trimmed)),
                });
            }
        }

        return merged;
    }

    private static IEnumerable<string> ExtractSkillsFromPayload(IReadOnlyDictionary<string, object?> job)
    {
        var tools = UpworkNuxtData.List(UpworkNuxtData.At(job, "tools"));
        if (tools is null)
        {
            yield break;
        }

        foreach (var tool in tools)
        {
            if (UpworkNuxtData.Map(tool) is { } map
                && UpworkNuxtData.Str(UpworkNuxtData.At(map, "name")) is { Length: > 0 } name)
            {
                yield return name;
            }
        }
    }

    private static List<ScrapedAttributeValue> BuildOwnerAttributes(
        IReadOnlyDictionary<string, object?>? buyer,
        IReadOnlyDictionary<string, object?>? stats,
        IReadOnlyDictionary<string, object?>? location,
        IReadOnlyDictionary<string, object?>? company,
        IReadOnlyDictionary<string, object?>? companyProfile,
        IReadOnlyDictionary<string, object?>? jobs,
        string fingerprint)
    {
        var attributes = new List<ScrapedAttributeValue>();
        var ordinals = new Dictionary<string, int>(StringComparer.Ordinal);
        const AttributeSectionKind section = AttributeSectionKind.Client;

        int NextOrdinal(string key)
        {
            var next = ordinals.TryGetValue(key, out var current) ? current : 0;
            ordinals[key] = next + 1;
            return next;
        }

        void Add(string key, string? raw, AttributeValueKind kind = AttributeValueKind.Text,
            string? normalized = null, string? unit = null)
        {
            var attribute = kind == AttributeValueKind.Text
                ? ScrapedAttributeValueFactory.Text(key, section, raw, normalized, unit, NextOrdinal(key))
                : ScrapedAttributeValueFactory.Numeric(key, section, kind, raw, normalized, unit, NextOrdinal(key));
            if (attribute is not null)
            {
                attributes.Add(attribute);
            }
        }

        void AddBool(string key, bool? value)
        {
            var attribute = ScrapedAttributeValueFactory.Boolean(key, section, value, ordinal: NextOrdinal(key));
            if (attribute is not null)
            {
                attributes.Add(attribute);
            }
        }

        AddBool("payment_method_verified", NullableBool(UpworkNuxtData.At(buyer, "isPaymentMethodVerified")));
        AddBool("is_top_client", NullableBool(UpworkNuxtData.At(buyer, "isTopClient")));
        AddBool("is_enterprise", NullableBool(UpworkNuxtData.At(buyer, "isEnterprise")));
        Add("country", UpworkNuxtData.Str(UpworkNuxtData.At(location, "country")));
        Add("city", UpworkNuxtData.Str(UpworkNuxtData.At(location, "city")));
        Add("timezone", UpworkNuxtData.Str(UpworkNuxtData.At(location, "countryTimezone")));
        Add("member_since", UpworkNuxtData.Str(UpworkNuxtData.At(company, "contractDate")), AttributeValueKind.Date);
        Add("industry", UpworkNuxtData.Str(UpworkNuxtData.At(companyProfile, "industry")));
        Add("company_size", NumStr(UpworkNuxtData.At(companyProfile, "size")));
        var totalCharges = UpworkNuxtData.Map(UpworkNuxtData.At(stats, "totalCharges"));
        Add("total_spent", NumStr(UpworkNuxtData.At(totalCharges, "amount")),
            AttributeValueKind.Money, FormatDecimalOrNull(UpworkNuxtData.Num(UpworkNuxtData.At(totalCharges, "amount"))),
            "USD");
        AddCount("total_assignments", UpworkNuxtData.At(stats, "totalAssignments"));
        AddCount("active_assignments", UpworkNuxtData.At(stats, "activeAssignmentsCount"));
        AddCount("feedback_count", UpworkNuxtData.At(stats, "feedbackCount"));
        Add("rating_score", FormatDecimalOrNull(UpworkNuxtData.Num(UpworkNuxtData.At(stats, "score"))),
            AttributeValueKind.Decimal);
        AddCount("total_jobs_with_hires", UpworkNuxtData.At(stats, "totalJobsWithHires"));
        Add("avg_hourly_rate", FormatDecimalOrNull(UpworkNuxtData.Num(UpworkNuxtData.At(buyer, "avgHourlyJobsRate"))),
            AttributeValueKind.Money);
        AddCount("jobs_posted_count", UpworkNuxtData.At(jobs, "postedCount"));
        AddCount("jobs_open_count", UpworkNuxtData.At(jobs, "openCount"));

        // Bronze owner-facts key (ADR-0023): the buyer fingerprint that keys
        // owner_attributes rows so re-projection never depends on Silver.
        var ownerKey = ScrapedAttributeValueFactory.Text(
            "owner_key", section, fingerprint, fingerprint, ordinal: NextOrdinal("owner_key"));
        if (ownerKey is not null)
        {
            attributes.Add(ownerKey);
        }

        void AddCount(string key, object? value)
        {
            if (UpworkNuxtData.Int64(value) is { } n)
            {
                Add(key, n.ToString(CultureInfo.InvariantCulture), AttributeValueKind.Count, n.ToString(CultureInfo.InvariantCulture));
            }
        }

        return attributes;
    }

    private static bool? NullableBool(object? value) => value switch
    {
        bool b => b,
        _ => null,
    };

    private static void Record(Dictionary<FieldKey, FieldResolution> fields, FieldKey field, string? value, ExtractionPath path)
    {
        fields[field] = new FieldResolution(
            string.IsNullOrWhiteSpace(value) ? null : PlainString.From(value),
            string.IsNullOrWhiteSpace(value) ? ExtractionPath.Unknown : path,
            UnitIntervalDouble.One);
    }

    private static IEnumerable<(string Key, string? Content)> ExtractMetaTags(HtmlNode root)
    {
        var nodes = root.SelectNodes("//meta[@content]");
        if (nodes is null)
        {
            yield break;
        }

        foreach (var node in nodes)
        {
            var key = node.GetAttributeValue("property", string.Empty);
            if (key.Length == 0)
            {
                key = node.GetAttributeValue("name", string.Empty);
            }

            yield return (key, node.GetAttributeValue("content", string.Empty));
        }
    }

    /// <summary>Emits every payload fact that has no canonical column as a typed attribute.</summary>
    private static void EmitPayloadAttributes(
        IReadOnlyDictionary<string, object?> job,
        IReadOnlyDictionary<string, object?>? activity,
        IReadOnlyDictionary<string, object?>? extendedBudget,
        IReadOnlyDictionary<string, object?>? budgetInfo,
        IReadOnlyDictionary<string, object?>? engagement,
        IReadOnlyDictionary<string, object?>? category,
        IReadOnlyDictionary<string, object?>? categoryGroup,
        IReadOnlyList<object?>? segmentation,
        IReadOnlyDictionary<string, object?>? qualifications,
        List<ScrapedAttributeValue> attributes)
    {
        const AttributeSectionKind detail = AttributeSectionKind.Detail;
        const AttributeSectionKind budget = AttributeSectionKind.Budget;
        const AttributeSectionKind client = AttributeSectionKind.Client;
        const AttributeSectionKind requirements = AttributeSectionKind.Requirements;
        var ordinals = new Dictionary<(AttributeSectionKind, string), int>();

        int NextOrdinal(AttributeSectionKind section, string key)
        {
            var slot = (section, key);
            var next = ordinals.TryGetValue(slot, out var current) ? current : 0;
            ordinals[slot] = next + 1;
            return next;
        }

        void T(string key, AttributeSectionKind section, string? raw,
            AttributeValueKind kind = AttributeValueKind.Text, string? normalized = null)
        {
            var attribute = kind == AttributeValueKind.Text
                ? ScrapedAttributeValueFactory.Text(key, section, raw, normalized, ordinal: NextOrdinal(section, key))
                : ScrapedAttributeValueFactory.Numeric(key, section, kind, raw, normalized, ordinal: NextOrdinal(section, key));
            if (attribute is not null)
            {
                attributes.Add(attribute);
            }
        }

        void N(string key, AttributeSectionKind section, string? raw, AttributeValueKind kind,
            string? normalized = null, string? unit = null)
        {
            var attribute = ScrapedAttributeValueFactory.Numeric(key, section, kind, raw, normalized, unit, NextOrdinal(section, key));
            if (attribute is not null)
            {
                attributes.Add(attribute);
            }
        }

        void B(string key, AttributeSectionKind section, bool? value)
        {
            var attribute = ScrapedAttributeValueFactory.Boolean(key, section, value, ordinal: NextOrdinal(section, key));
            if (attribute is not null)
            {
                attributes.Add(attribute);
            }
        }

        // Budget facts.
        var budgetCurrency = UpworkNuxtData.Str(UpworkNuxtData.At(budgetInfo, "currencyCode")) ?? "USD";
        N("budget_amount", budget, NumStr(UpworkNuxtData.At(budgetInfo, "amount")), AttributeValueKind.Money,
            FormatDecimalOrNull(UpworkNuxtData.Num(UpworkNuxtData.At(budgetInfo, "amount"))),
            budgetCurrency);
        T("budget_currency", budget, UpworkNuxtData.Str(UpworkNuxtData.At(budgetInfo, "currencyCode")));
        N("hourly_budget_min", budget, NumStr(UpworkNuxtData.At(extendedBudget, "hourlyBudgetMin")), AttributeValueKind.Money,
            FormatDecimalOrNull(UpworkNuxtData.Num(UpworkNuxtData.At(extendedBudget, "hourlyBudgetMin"))), budgetCurrency);
        N("hourly_budget_max", budget, NumStr(UpworkNuxtData.At(extendedBudget, "hourlyBudgetMax")), AttributeValueKind.Money,
            FormatDecimalOrNull(UpworkNuxtData.Num(UpworkNuxtData.At(extendedBudget, "hourlyBudgetMax"))), budgetCurrency);
        T("hourly_budget_type", budget, UpworkNuxtData.Str(UpworkNuxtData.At(extendedBudget, "hourlyBudgetType")));
        B("hide_budget", budget, NullableBool(UpworkNuxtData.At(job, "hideBudget")));
        N("weekly_retainer_budget", budget, NumStr(UpworkNuxtData.At(job, "weeklyRetainerBudget")), AttributeValueKind.Money,
            FormatDecimalOrNull(UpworkNuxtData.Num(UpworkNuxtData.At(job, "weeklyRetainerBudget"))));
        N("connects_cost", budget, NumStr(UpworkNuxtData.At(job, "connectPrice") ?? UpworkNuxtData.At(job, "connectsCost")), AttributeValueKind.Count);

        // Engagement / job facts.
        T("engagement_type_code", detail, NumStr(UpworkNuxtData.At(job, "type")));
        N("contractor_tier", detail, NumStr(UpworkNuxtData.At(job, "contractorTier")), AttributeValueKind.Count);
        B("hiring_now", detail, NullableBool(UpworkNuxtData.At(job, "hiringNow")));
        N("positions_to_hire", detail, NumStr(UpworkNuxtData.At(job, "numberOfPositionsToHire")), AttributeValueKind.Count);
        B("is_contract_to_hire", detail, NullableBool(UpworkNuxtData.At(job, "isContractToHire")));
        B("was_renewed", detail, NullableBool(UpworkNuxtData.At(job, "wasRenewed")));
        T("duration_label", detail, UpworkNuxtData.Str(UpworkNuxtData.At(job, "durationLabel")));
        T("engagement_duration_label", detail, UpworkNuxtData.Str(UpworkNuxtData.At(engagement, "label")));
        N("engagement_duration_weeks", detail, NumStr(UpworkNuxtData.At(engagement, "weeks")), AttributeValueKind.Count);
        T("workload", detail, UpworkNuxtData.Str(UpworkNuxtData.At(job, "workload")));
        T("category", detail, UpworkNuxtData.Str(UpworkNuxtData.At(category, "name")));
        T("category_slug", detail, UpworkNuxtData.Str(UpworkNuxtData.At(category, "urlSlug")));
        T("category_group", detail, UpworkNuxtData.Str(UpworkNuxtData.At(categoryGroup, "name")));
        T("deadline", detail, UpworkNuxtData.Str(UpworkNuxtData.At(job, "deadline")), AttributeValueKind.Date);
        T("start_date", detail, UpworkNuxtData.Str(UpworkNuxtData.At(job, "startDate")), AttributeValueKind.Date);
        T("delivery_date", detail, UpworkNuxtData.Str(UpworkNuxtData.At(job, "deliveryDate")), AttributeValueKind.Date);
        T("created_on", detail, UpworkNuxtData.Str(UpworkNuxtData.At(job, "createdOn")), AttributeValueKind.Date);
        T("posted_on", detail, UpworkNuxtData.Str(UpworkNuxtData.At(job, "postedOn")), AttributeValueKind.Date);
        T("publish_time", detail, UpworkNuxtData.Str(UpworkNuxtData.At(job, "publishTime")), AttributeValueKind.Date);
        T("duration_id", detail, NumStr(UpworkNuxtData.At(job, "durationIdV3")));
        T("job_access", detail, NumStr(UpworkNuxtData.At(job, "access")));

        // Client-side activity on this posting.
        T("last_buyer_activity", client, UpworkNuxtData.Str(UpworkNuxtData.At(activity, "lastBuyerActivity")), AttributeValueKind.Date);
        N("total_applicants", client, NumStr(UpworkNuxtData.At(activity, "totalApplicants")), AttributeValueKind.Count);
        N("total_hired", client, NumStr(UpworkNuxtData.At(activity, "totalHired")), AttributeValueKind.Count);
        N("total_invited_to_interview", client, NumStr(UpworkNuxtData.At(activity, "totalInvitedToInterview")), AttributeValueKind.Count);
        N("unanswered_invites", client, NumStr(UpworkNuxtData.At(activity, "unansweredInvites")), AttributeValueKind.Count);
        N("invitations_sent", client, NumStr(UpworkNuxtData.At(activity, "invitationsSent")), AttributeValueKind.Count);

        // Segmentation + qualification requirements.
        if (segmentation is not null)
        {
            foreach (var entry in segmentation)
            {
                if (UpworkNuxtData.Map(entry) is not { } seg)
                {
                    continue;
                }

                var label = UpworkNuxtData.Str(UpworkNuxtData.At(seg, "label"));
                var name = UpworkNuxtData.Str(UpworkNuxtData.At(seg, "name"));
                var type = UpworkNuxtData.Str(UpworkNuxtData.At(seg, "type"));
                var combined = string.Join(" · ", new[] { label, name, type }.Where(s => !string.IsNullOrWhiteSpace(s)));
                if (!string.IsNullOrWhiteSpace(combined))
                {
                    T("segmentation", requirements, combined, AttributeValueKind.Text, combined);
                }
            }
        }

        // Screening questions when present in the payload.
        if (UpworkNuxtData.List(UpworkNuxtData.At(job, "questions")) is { } questions)
        {
            foreach (var entry in questions)
            {
                var questionText = UpworkNuxtData.Map(entry) is { } qMap
                    ? UpworkNuxtData.Str(UpworkNuxtData.At(qMap, "question"))
                    : UpworkNuxtData.Str(entry);
                if (!string.IsNullOrWhiteSpace(questionText))
                {
                    T("screening_question", requirements, questionText, AttributeValueKind.Text, questionText);
                }
            }
        }

        if (qualifications is not null)
        {
            N("min_job_success_score", requirements, NumStr(UpworkNuxtData.At(qualifications, "minJobSuccessScore")), AttributeValueKind.Count);
            N("min_hours_per_week", requirements, NumStr(UpworkNuxtData.At(qualifications, "minHoursWeek")), AttributeValueKind.Count);
            N("min_upwork_hours", requirements, NumStr(UpworkNuxtData.At(qualifications, "minOdeskHours")), AttributeValueKind.Count);
            N("preferred_english_skill", requirements, NumStr(UpworkNuxtData.At(qualifications, "prefEnglishSkill")), AttributeValueKind.Count);
            B("local_market_only", requirements, NullableBool(UpworkNuxtData.At(qualifications, "localMarket")));
            B("rising_talent_preferred", requirements, NullableBool(UpworkNuxtData.At(qualifications, "risingTalent")));
            B("portfolio_required", requirements, NullableBool(UpworkNuxtData.At(qualifications, "shouldHavePortfolio")));
            B("ready_to_start_today", requirements, NullableBool(UpworkNuxtData.At(qualifications, "readyToStartToday")));
            B("location_check_required", requirements, NullableBool(UpworkNuxtData.At(qualifications, "locationCheckRequired")));
        }
    }

    private static string? NumStr(object? value) => value switch
    {
        long l => l.ToString(CultureInfo.InvariantCulture),
        int i => i.ToString(CultureInfo.InvariantCulture),
        double d => d.ToString(CultureInfo.InvariantCulture),
        _ => null,
    };

    private static long StableHash(string value) => UpworkOwnerHash.Compute(value);
}
