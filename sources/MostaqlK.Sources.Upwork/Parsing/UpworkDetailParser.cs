using System.Text.RegularExpressions;
using HtmlAgilityPack;
using MostaqlK.Core.Formatting;
using MostaqlK.Core.Parsing;
using MostaqlK.Models;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Sources.Upwork.Parsing;

/// <summary>
/// Parses an Upwork job-posting page into <see cref="ProjectDetails"/>. Best-effort against the
/// site's public English UI: title from <c>h1</c>/<c>og:title</c>, meta facts from the
/// job-details label/value rows and JSON-LD when present, description from the job-description
/// container, and the client card (name, country, hire rate, total spent, member since) from the
/// client section. No capture manifest exists yet — fields the page does not yield stay null and
/// are recorded in <see cref="ProjectDetails.FieldProvenance"/> as Unknown rather than guessed.
/// </summary>
public static class UpworkDetailParser
{
    private static ParseProfile Profile => UpworkParseProfile.Profile;
    private static SelectorMap S => UpworkSelectors.Selectors;

    private static readonly Regex BudgetRegex = new(
        @"\$\s*([\d,]+(?:\.\d{1,2})?)\s*(?:-|–|—|to)\s*\$?\s*([\d,]+(?:\.\d{1,2})?)\s*(?:/hr|/hour|per hour)?|\$\s*([\d,]+(?:\.\d{1,2})?)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));

    private static readonly Regex ProposalsRegex = new(
        @"(\d+)\s*(?:to\s*(\d+)\s*)?proposals?|less than\s*(\d+)\s*proposals?|proposals?\s*[:\-–]?\s*(\d+)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));

    private static readonly Regex PostedRegex = new(
        @"(\d+)\s*(minute|hour|day|week|month)s?\s+ago",
        RegexOptions.Compiled | RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));

    private static readonly Regex JsonLdRegex = new(
        @"<script[^>]*type\s*=\s*[""']application/ld\+json[""'][^>]*>(.*?)</script>",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Singleline, TimeSpan.FromSeconds(1));

    public static ProjectDetails Parse(SiteProjectId projectId, PlainString html, TimeProvider? clock = null)
    {
        if (html.IsNullOrWhiteSpace)
        {
            throw UpworkParseErrors.EmptyHtml(NonEmptyString.From(PlainString.From(nameof(UpworkDetailParser))));
        }

        var doc = new HtmlDocument();
        doc.LoadHtml(html.Value);
        var root = doc.DocumentNode;

        var fields = new Dictionary<FieldKey, FieldResolution>();
        var mismatches = new List<FieldMismatch>();

        var title = ExtractTitle(root);
        if (string.IsNullOrWhiteSpace(title))
        {
            throw UpworkParseErrors.MissingTitle(projectId);
        }

        var description = ExtractDescription(root);
        var (budget, budgetText) = ReadBudget(root);
        var projectType = ReadProjectType(root);
        var (proposalCount, proposalText) = ReadProposals(root);
        var (publishNumber, publishText) = ReadPosted(root);
        var skills = ExtractSkills(root);
        var clientMeta = ReadClientCard(root, out var ownerName, out var ownerCountry, out var hireRate, out var totalSpent, out var memberSince);
        var canonicalUrl = ExtractCanonicalUrl(root);

        Record(fields, FieldKey.Title, title, ExtractionPath.Structural);
        Record(fields, FieldKey.Description, description, ExtractionPath.Structural);
        Record(fields, FieldKey.Budget, budgetText, ExtractionPath.Structural);
        Record(fields, FieldKey.ProjectType, projectType, ExtractionPath.Structural);
        Record(fields, FieldKey.ProposalCount, proposalText, ExtractionPath.Structural);
        Record(fields, FieldKey.PublishedDate, publishText, ExtractionPath.Structural);
        Record(fields, FieldKey.Skills, string.Join(", ", skills.Select(s => s.Name.Primitive.Value)), ExtractionPath.Structural);
        Record(fields, FieldKey.OwnerName, ownerName, ExtractionPath.Structural);
        Record(fields, FieldKey.HireRate, hireRate, ExtractionPath.Structural);

        var owner = new Owner
        {
            Source = UpworkSource.Instance.Id,
            Name = PlainString.From(ownerName),
            // Upwork exposes no numeric owner id on public pages; a stable name hash keys the row.
            OwnerId = OwnerId.From(PlainLong.From(StableHash(ownerName))),
        };
        if (!string.IsNullOrWhiteSpace(memberSince))
        {
            owner.RegisteredAt = NonEmptyString.From(PlainString.From(memberSince));
        }

        var now = UtcTimestamp.Now(clock);
        var details = new ProjectDetails
        {
            ProjectId = projectId,
            Title = ProjectTitle.From(PlainString.From(title)),
            Url = canonicalUrl is not null
                ? ProjectUrl.From(PlainString.From(canonicalUrl))
                : default,
            Description = PlainString.From(description),
            Budget = ScrapedText.Budget(PlainString.From(budget)),
            ProjectType = ScrapedText.ProjectType(PlainString.From(projectType)),
            ProjectStatus = ScrapedText.ProjectStatus(null),
            ClientMeta = ScrapedText.ClientMeta(PlainString.From(clientMeta)),
            PublishTimeNumber = publishNumber,
            PublishTimeText = PlainString.From(publishText),
            ProposalCount = ProposalCount.From(PlainInt.From(Math.Max(0, proposalCount))),
            ProposalCountText = PlainString.From(proposalText),
            Skills = skills,
            Owner = owner,
            Attachments = [],
            Bidders = [],
            EnrichmentStatus = EnrichmentStatus.Enriched,
            DiscoveredAt = now,
            EnrichedAt = now,
            FieldProvenance = fields,
            Mismatches = mismatches,
        };

        return details;
    }

    private static void Record(Dictionary<FieldKey, FieldResolution> fields, FieldKey field, string? value, ExtractionPath path)
    {
        fields[field] = new FieldResolution(
            string.IsNullOrWhiteSpace(value) ? null : PlainString.From(value),
            string.IsNullOrWhiteSpace(value) ? ExtractionPath.Unknown : path,
            UnitIntervalDouble.One);
    }

    private static string ExtractTitle(HtmlNode root)
    {
        var h1 = root.SelectSingleNode("//h1");
        var title = h1 is not null
            ? HtmlStructureEngine.Normalize(PlainString.From(HtmlEntity.DeEntitize(h1.InnerText))).Value
            : string.Empty;
        if (!string.IsNullOrWhiteSpace(title))
        {
            return title;
        }

        var og = root.SelectSingleNode("//meta[@property='og:title' or @name='og:title']");
        var ogTitle = og?.GetAttributeValue("content", string.Empty) ?? string.Empty;
        return HtmlStructureEngine.Normalize(PlainString.From(HtmlEntity.DeEntitize(ogTitle))).Value;
    }

    private static string ExtractDescription(HtmlNode root)
    {
        var node = root.SelectSingleNode("//*[@data-test='job-description']")
                   ?? root.SelectSingleNode("//*[@data-test='JobDescription']")
                   ?? root.SelectSingleNode("//div[contains(@class, 'job-description')]")
                   ?? root.SelectSingleNode("//section[contains(@class, 'job-description')]");
        if (node is null)
        {
            return string.Empty;
        }

        return HtmlStructureEngine.Normalize(PlainString.From(HtmlEntity.DeEntitize(node.InnerText))).Value;
    }

    /// <summary>Reads the budget/hourly figure from the job-details meta area or JSON-LD.</summary>
    private static (string Budget, string Text) ReadBudget(HtmlNode root)
    {
        var scope = root.SelectSingleNode("//*[@data-test='job-details']")
                 ?? root.SelectSingleNode("//div[contains(@class, 'job-details')]")
                 ?? root;
        var text = HtmlStructureEngine.Normalize(PlainString.From(HtmlEntity.DeEntitize(scope.InnerText))).Value;
        var match = BudgetRegex.Match(text);
        return match.Success ? (match.Value.Trim(), match.Value.Trim()) : (string.Empty, string.Empty);
    }

    private static string ReadProjectType(HtmlNode root)
    {
        var scope = root.SelectSingleNode("//*[@data-test='job-details']")
                 ?? root.SelectSingleNode("//div[contains(@class, 'job-details')]")
                 ?? root;
        var text = HtmlStructureEngine.Normalize(PlainString.From(HtmlEntity.DeEntitize(scope.InnerText))).Value;
        if (text.Contains("Hourly", StringComparison.OrdinalIgnoreCase))
        {
            return "Hourly";
        }

        if (text.Contains("Fixed-price", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Fixed price", StringComparison.OrdinalIgnoreCase))
        {
            return "Fixed-price";
        }

        return string.Empty;
    }

    private static (int Count, string Text) ReadProposals(HtmlNode root)
    {
        var scope = root.SelectSingleNode("//*[@data-test='job-details']")
                 ?? root.SelectSingleNode("//div[contains(@class, 'job-details')]")
                 ?? root;
        var text = HtmlStructureEngine.Normalize(PlainString.From(HtmlEntity.DeEntitize(scope.InnerText))).Value;
        var match = ProposalsRegex.Match(text);
        if (!match.Success)
        {
            return (0, string.Empty);
        }

        var digits = match.Groups.Cast<Group>().Skip(1).FirstOrDefault(g => g.Success)?.Value;
        return (int.TryParse(digits, out var n) ? n : 0, match.Value.Trim());
    }

    private static (NonNegativeInt Number, string Text) ReadPosted(HtmlNode root)
    {
        var scope = root.SelectSingleNode("//*[@data-test='job-details']")
                 ?? root.SelectSingleNode("//div[contains(@class, 'job-details')]")
                 ?? root;
        var text = HtmlStructureEngine.Normalize(PlainString.From(HtmlEntity.DeEntitize(scope.InnerText))).Value;
        var match = PostedRegex.Match(text);
        if (!match.Success || !int.TryParse(match.Groups[1].Value, out var n))
        {
            return (NonNegativeInt.Zero, string.Empty);
        }

        return (NonNegativeInt.From(PlainInt.From(n)), match.Value.Trim());
    }

    private static List<ProjectSkill> ExtractSkills(HtmlNode root)
    {
        var skills = new List<ProjectSkill>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var link in root.SelectNodes("//a[contains(@href, '/skills/') or contains(@href, '/freelance-jobs/')]") ?? Enumerable.Empty<HtmlNode>())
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

    /// <summary>
    /// Reads the client card: the section labelled "Client" carries the name, country, payment
    /// verification, member-since, total-spent, and hire-rate facts. Returns the card's display
    /// meta line plus the individual fields via out params.
    /// </summary>
    private static string ReadClientCard(HtmlNode root, out string ownerName, out string ownerCountry, out string hireRate, out string totalSpent, out string memberSince)
    {
        ownerName = ownerCountry = hireRate = totalSpent = memberSince = string.Empty;

        var card = root.SelectSingleNode("//*[@data-test='client-info']")
                ?? root.SelectSingleNode("//div[contains(@class, 'client-info')]")
                ?? root.SelectSingleNode("//section[contains(@class, 'client-info')]")
                ?? root.SelectSingleNode("//div[contains(@class, 'freelancer-profile')]");
        if (card is null)
        {
            return string.Empty;
        }

        var text = HtmlStructureEngine.Normalize(PlainString.From(HtmlEntity.DeEntitize(card.InnerText))).Value;

        // Client name: first heading or strong text inside the card.
        var nameNode = card.SelectSingleNode(".//h1|.//h2|.//h3|.//h4|.//strong|.//a[contains(@class, 'client')]");
        ownerName = nameNode is null
            ? string.Empty
            : HtmlStructureEngine.Normalize(PlainString.From(HtmlEntity.DeEntitize(nameNode.InnerText))).Value;

        ownerCountry = ReadLabeledValue(card, "Country");
        hireRate = ReadLabeledValue(card, "Hire rate");
        totalSpent = ReadLabeledValue(card, "Total spent");
        memberSince = ReadLabeledValue(card, "Member since");

        return text;
    }

    /// <summary>Reads the value cell next to a label inside the client card.</summary>
    private static string ReadLabeledValue(HtmlNode card, string label)
    {
        var node = card.SelectSingleNode($".//*[contains(text(), '{label}')]");
        if (node is null)
        {
            return string.Empty;
        }

        // Prefer the next sibling element's text, else the parent's remaining text.
        var sibling = node.NextSibling;
        while (sibling is not null && string.IsNullOrWhiteSpace(sibling.InnerText))
        {
            sibling = sibling.NextSibling;
        }

        var value = sibling is not null
            ? sibling.InnerText
            : node.ParentNode?.InnerText?.Replace(label, string.Empty, StringComparison.Ordinal) ?? string.Empty;
        return HtmlStructureEngine.Normalize(PlainString.From(HtmlEntity.DeEntitize(value))).Value;
    }

    private static string? ExtractCanonicalUrl(HtmlNode root)
    {
        var link = root.SelectSingleNode("//link[@rel='canonical']");
        var href = link?.GetAttributeValue("href", string.Empty);
        return string.IsNullOrEmpty(href) ? null : HtmlEntity.DeEntitize(href);
    }

    private static long StableHash(string value)
    {
        unchecked
        {
            var hash = 17;
            foreach (var c in value)
            {
                hash = hash * 31 + c;
            }

            return hash & 0x7FFFFFFF;
        }
    }
}
