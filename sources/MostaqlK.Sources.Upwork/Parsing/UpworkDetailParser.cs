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

    public static ProjectDetails Parse(SiteProjectId projectId, PlainString html, TimeProvider? clock = null)
    {
        if (html.IsNullOrWhiteSpace)
        {
            throw UpworkParseErrors.EmptyHtml(NonEmptyString.From(PlainString.From(nameof(UpworkDetailParser))));
        }

        var doc = new HtmlDocument();
        doc.LoadHtml(html.Value);
        var root = doc.DocumentNode;

        // Modern Upwork pages render all job/client facts from the embedded Nuxt
        // payload; the anonymous DOM carries no client card. Prefer the payload
        // path and fall back to DOM heuristics for older/stripped pages.
        var nuxt = UpworkNuxtJobDetails.TryBuild(projectId, html.Value, doc, clock);
        if (nuxt is not null)
        {
            return nuxt;
        }

        var fields = new Dictionary<FieldKey, FieldResolution>();
        var mismatches = new List<FieldMismatch>();

        var title = ExtractTitle(root);
        if (string.IsNullOrWhiteSpace(title))
        {
            throw UpworkParseErrors.MissingTitle(projectId);
        }

        var description = ExtractDescription(root);
        var budgetText = ReadBudget(root);
        var projectType = ReadProjectType(root);
        var (proposalCount, proposalText) = ReadProposals(root);
        var (publishNumber, publishText) = ReadPosted(root);
        var skills = ExtractSkills(root);
        var clientCard = ReadClientCard(root);
        var canonicalUrl = ExtractCanonicalUrl(root);

        Record(fields, FieldKey.Title, title, ExtractionPath.Structural);
        Record(fields, FieldKey.Description, description, ExtractionPath.Structural);
        Record(fields, FieldKey.Budget, budgetText, ExtractionPath.Structural);
        Record(fields, FieldKey.ProjectType, projectType, ExtractionPath.Structural);
        Record(fields, FieldKey.ProposalCount, proposalText, ExtractionPath.Structural);
        Record(fields, FieldKey.PublishedDate, publishText, ExtractionPath.Structural);
        Record(fields, FieldKey.Skills, string.Join(", ", skills.Select(s => s.Name.Primitive.Value)), ExtractionPath.Structural);
        Record(fields, FieldKey.OwnerName, clientCard.Name, ExtractionPath.Structural);
        Record(fields, FieldKey.HireRate, clientCard.HireRate, ExtractionPath.Structural);

        var owner = new Owner
        {
            Source = UpworkSource.Instance.Id,
            Name = PlainString.From(clientCard.Name),
            // Upwork exposes no numeric owner id on public pages; a stable hash
            // of the name keys the row, falling back to the project URL so
            // anonymous clients never collapse into one shared owner.
            OwnerId = OwnerId.From(PlainLong.From(StableHash(
                string.IsNullOrWhiteSpace(clientCard.Name)
                    ? (canonicalUrl ?? projectId.ToString())
                    : clientCard.Name))),
            HiringRatePercent = ParsePercent(clientCard.HireRate),
        };
        if (!string.IsNullOrWhiteSpace(clientCard.MemberSince))
        {
            owner.RegisteredAt = NonEmptyString.From(PlainString.From(clientCard.MemberSince));
        }

        var now = UtcTimestamp.Now(clock);
        // ADR-0023 shapes: DOM budget text is unparsed display text → unknown
        // when present, unset when absent; no duration facts → unset; an empty
        // client-card name → anonymous identity (label rendered at UI layer).
        var domBudgetShape = string.IsNullOrWhiteSpace(budgetText)
            ? BudgetShapeKind.Unset
            : BudgetShapeKind.Unknown;
        var domOwnerName = clientCard.Name;
        var details = new ProjectDetails
        {
            ProjectId = projectId,
            Title = ProjectTitle.From(PlainString.From(title)),
            Url = canonicalUrl is not null
                ? ProjectUrl.From(PlainString.From(canonicalUrl))
                : default,
            Description = PlainString.From(description),
            Budget = string.IsNullOrWhiteSpace(budgetText) ? null : ScrapedText.Budget(PlainString.From(budgetText)),
            BudgetShape = domBudgetShape,
            DurationShape = DurationShapeKind.Unset,
            ClientIdentityState = string.IsNullOrWhiteSpace(domOwnerName)
                ? ClientIdentityState.Anonymous
                : ClientIdentityState.Named,
            ProjectType = ScrapedText.ProjectType(PlainString.From(projectType)),
            // A fully-rendered public job page is itself the open-state evidence: Upwork
            // drops closed/awarded posts from search and they stop resolving (see
            // UpworkStates). There is no on-page status badge to scrape.
            ProjectStatus = ScrapedText.ProjectStatus(UpworkStates.Open),
            ClientMeta = ScrapedText.ClientMeta(PlainString.From(clientCard.Meta)),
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
            Attributes = ScrapedAttributeValueFactory.FromFieldProvenance(fields)
                .Concat(ScrapedAttributeValueFactory.FromMetaTags(ExtractMetaTags(root)))
                .ToList(),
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

    /// <summary>Reads the budget/hourly figure from the job-details meta area, falling back to the page.</summary>
    private static string ReadBudget(HtmlNode root)
    {
        var scope = JobDetailsScope(root);
        var text = ScopeText(scope);
        var match = UpworkTextPatterns.Budget.Match(text);
        return match.Success ? match.Value.Trim() : string.Empty;
    }

    /// <summary>The job-details meta block; falls back to the page root when the hook is absent.</summary>
    private static HtmlNode JobDetailsScope(HtmlNode root) =>
        root.SelectSingleNode("//*[@data-test='job-details']")
        ?? root.SelectSingleNode("//div[contains(@class, 'job-details')]")
        ?? root;

    private static string ScopeText(HtmlNode scope) =>
        HtmlStructureEngine.Normalize(PlainString.From(HtmlEntity.DeEntitize(scope.InnerText))).Value;

    private static string ReadProjectType(HtmlNode root)
    {
        var text = ScopeText(JobDetailsScope(root));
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
        var text = ScopeText(JobDetailsScope(root));
        var match = UpworkTextPatterns.Proposals.Match(text);
        if (!match.Success)
        {
            return (0, string.Empty);
        }

        var digits = new[] { "a", "b", "c", "d" }
            .Select(name => match.Groups[name])
            .FirstOrDefault(g => g.Success)?.Value;
        return (int.TryParse(digits, System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : 0, match.Value.Trim());
    }

    private static (NonNegativeInt Number, string Text) ReadPosted(HtmlNode root)
    {
        var text = ScopeText(JobDetailsScope(root));
        var match = UpworkTextPatterns.Posted.Match(text);
        if (!match.Success || !int.TryParse(match.Groups["n"].Value, System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out var n))
        {
            return (NonNegativeInt.Zero, string.Empty);
        }

        return (NonNegativeInt.From(PlainInt.From(n)), match.Value.Trim());
    }

    private static List<ProjectSkill> ExtractSkills(HtmlNode root)
    {
        var skills = new List<ProjectSkill>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // Only /skills/ links are skill tags — /freelance-jobs/ links are job postings and
        // would import sibling job titles as skills.
        foreach (var link in root.SelectNodes("//a[contains(@href, '/skills/')]") ?? Enumerable.Empty<HtmlNode>())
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

    /// <summary>The client-card facts the detail model consumes; everything else stays in <see cref="Meta"/>.</summary>
    private sealed record ClientCardFacts(string Meta, string Name, string HireRate, string MemberSince);

    /// <summary>
    /// Reads the client card: the section labelled "Client" carries the name, country, payment
    /// verification, member-since, total-spent, and hire-rate facts. Only the fields the model
    /// stores are extracted — the rest remain readable inside <see cref="ClientCardFacts.Meta"/>.
    /// </summary>
    private static ClientCardFacts ReadClientCard(HtmlNode root)
    {
        var empty = new ClientCardFacts(string.Empty, string.Empty, string.Empty, string.Empty);
        var card = root.SelectSingleNode("//*[@data-test='client-info']")
                ?? root.SelectSingleNode("//div[contains(@class, 'client-info')]")
                ?? root.SelectSingleNode("//section[contains(@class, 'client-info')]")
                ?? root.SelectSingleNode("//div[contains(@class, 'freelancer-profile')]");
        if (card is null)
        {
            return empty;
        }

        var text = HtmlStructureEngine.Normalize(PlainString.From(HtmlEntity.DeEntitize(card.InnerText))).Value;

        // Client name: first heading or strong text inside the card.
        var nameNode = card.SelectSingleNode(".//h1|.//h2|.//h3|.//h4|.//strong|.//a[contains(@class, 'client')]");
        var name = nameNode is null
            ? string.Empty
            : HtmlStructureEngine.Normalize(PlainString.From(HtmlEntity.DeEntitize(nameNode.InnerText))).Value;

        return new ClientCardFacts(
            text,
            name,
            ReadLabeledValue(card, "Hire rate"),
            ReadLabeledValue(card, "Member since"));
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

    /// <summary>Reads "NN%" hire-rate text into a <see cref="PercentageDecimal"/>; unparseable → null.</summary>
    private static PercentageDecimal? ParsePercent(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var match = UpworkTextPatterns.Percent.Match(text);
        if (!match.Success
            || !decimal.TryParse(
                match.Groups["n"].Value.Replace(',', '.'),
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture,
                out var value)
            || value is < 0 or > 100)
        {
            return null;
        }

        return PercentageDecimal.From(PlainDecimal.From(value));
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
