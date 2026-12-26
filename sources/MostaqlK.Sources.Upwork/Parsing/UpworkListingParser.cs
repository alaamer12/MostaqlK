using System.Text.RegularExpressions;
using HtmlAgilityPack;
using MostaqlK.Core.Formatting;
using MostaqlK.Core.Parsing;
using MostaqlK.Models;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Sources.Upwork.Parsing;

/// <summary>
/// Parses the Upwork jobs-search page into <see cref="ProjectSummary"/> rows. Order of operations
/// over the shared <see cref="HtmlStructureEngine"/> helpers + the upwork
/// <see cref="UpworkSelectors"/>/<see cref="UpworkParseProfile"/> data. No capture manifest
/// exists yet, so the row grammar is best-effort: canonical <c>/jobs/…_~{id}</c> links are the
/// anchor, and budget/proposal/publish facts are regex-read from the surrounding tile text.
/// </summary>
public static class UpworkListingParser
{
    private static ParseProfile Profile => UpworkParseProfile.Profile;
    private static SelectorMap S => UpworkSelectors.Selectors;

    internal static IReadOnlyList<NonEmptyString> StateVocabulary => UpworkStates.All;

    private static readonly Regex ProjectIdRegex =
        new(S.ProjectIdUrlPattern.Value, RegexOptions.Compiled, TimeSpan.FromSeconds(1));

    private static readonly Regex BudgetRegex = new(
        @"\$\s*([\d,]+(?:\.\d{1,2})?)\s*(?:-|–|—|to)\s*\$?\s*([\d,]+(?:\.\d{1,2})?)\s*(?:/hr|/hour|per hour)?|\$\s*([\d,]+(?:\.\d{1,2})?)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));

    private static readonly Regex ProposalsRegex = new(
        @"(\d+)\s*(?:to\s*(\d+)\s*)?proposals?|less than\s*(\d+)\s*proposals?|proposals?\s*[:\-–]?\s*(\d+)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));

    private static readonly Regex PostedRegex = new(
        @"(\d+)\s*(minute|hour|day|week|month)s?\s+ago",
        RegexOptions.Compiled | RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));

    public static IReadOnlyList<ProjectSummary> Parse(PlainString html, TimeProvider? clock = null)
    {
        if (html.IsNullOrWhiteSpace)
        {
            throw UpworkParseErrors.EmptyHtml(NonEmptyString.From(PlainString.From(nameof(UpworkListingParser))));
        }

        var doc = new HtmlDocument();
        doc.LoadHtml(html.Value);
        var root = doc.DocumentNode;

        var summaries = new List<ProjectSummary>();
        var seenIds = new HashSet<long>();

        // Primary path: anchors whose href carries the canonical _~{id} shape.
        foreach (var link in root.SelectNodes($"//a[contains(@href, '{S.ProjectHrefPathSegment}')]") ?? Enumerable.Empty<HtmlNode>())
        {
            var href = link.GetAttributeValue("href", string.Empty);
            var id = ExtractProjectIdFromUrl(href);
            var title = ExtractTitle(link);
            if (id <= 0 || string.IsNullOrWhiteSpace(title) || !seenIds.Add(id))
            {
                continue;
            }

            var tileText = TileText(link);
            summaries.Add(BuildSummary(id, title, href, tileText, clock));
        }

        if (summaries.Count == 0)
        {
            throw UpworkParseErrors.NoProjectRows();
        }

        return summaries;
    }

    private static ProjectSummary BuildSummary(long id, string title, string href, string tileText, TimeProvider? clock)
    {
        var (budget, budgetText) = ReadBudget(tileText);
        var (proposalCount, proposalText) = ReadProposals(tileText);
        var (publishNum, publishText) = ReadPosted(tileText);

        return new ProjectSummary
        {
            ProjectId = SiteProjectId.From(PlainLong.From(id)),
            Title = ProjectTitle.From(PlainString.From(title)),
            Url = ResolveProjectUrl(href, id, title),
            Budget = ScrapedText.Budget(PlainString.From(budget)),
            ProjectStatus = ScrapedText.ProjectStatus(null),
            ProposalCount = ProposalCount.From(PlainInt.From(proposalCount)),
            ProposalCountText = PlainString.From(proposalText),
            PublishTimeNumber = publishNum,
            PublishTimeText = PlainString.From(publishText),
            DiscoveredAt = UtcTimestamp.Now(clock),
        };
    }

    private static string ExtractTitle(HtmlNode link)
    {
        // Prefer the anchor's own text; fall back to a data-test title attribute or the
        // nearest heading inside the tile.
        var own = HtmlStructureEngine.Normalize(PlainString.From(HtmlEntity.DeEntitize(link.InnerText))).Value;
        if (!string.IsNullOrWhiteSpace(own) && own.Length < 300)
        {
            return own;
        }

        var attr = link.GetAttributeValue("data-test", string.Empty);
        if (!string.IsNullOrWhiteSpace(attr))
        {
            return HtmlStructureEngine.Normalize(PlainString.From(HtmlEntity.DeEntitize(attr))).Value;
        }

        var heading = link.SelectSingleNode(".//h1|.//h2|.//h3|.//h4") ?? link.ParentNode?.SelectSingleNode(".//h1|.//h2|.//h3|.//h4");
        return heading is null
            ? string.Empty
            : HtmlStructureEngine.Normalize(PlainString.From(HtmlEntity.DeEntitize(heading.InnerText))).Value;
    }

    /// <summary>Climb to the tile container (article/div with data-test or a bounded ancestor) and read its text.</summary>
    private static string TileText(HtmlNode link)
    {
        var node = link;
        for (var i = 0; i < 6 && node.ParentNode is not null; i++)
        {
            node = node.ParentNode;
            var cls = node.GetAttributeValue("class", string.Empty);
            var test = node.GetAttributeValue("data-test", string.Empty);
            if (cls.Contains("job-tile", StringComparison.OrdinalIgnoreCase)
                || test.Contains("JobTile", StringComparison.OrdinalIgnoreCase)
                || test.Contains("job-tile", StringComparison.OrdinalIgnoreCase))
            {
                break;
            }
        }

        return HtmlStructureEngine.Normalize(PlainString.From(HtmlEntity.DeEntitize(node.InnerText))).Value;
    }

    private static (string Budget, string Text) ReadBudget(string tileText)
    {
        var match = BudgetRegex.Match(tileText);
        if (!match.Success)
        {
            return (string.Empty, string.Empty);
        }

        var text = match.Value.Trim();
        return (text, text);
    }

    private static (int Count, string Text) ReadProposals(string tileText)
    {
        var match = ProposalsRegex.Match(tileText);
        if (!match.Success)
        {
            return (0, string.Empty);
        }

        var text = match.Value.Trim();
        // "5 to 10 proposals" → lower bound 5; "less than 5" → 5 (upper bound, stored verbatim).
        var digits = match.Groups.Cast<Group>().Skip(1).FirstOrDefault(g => g.Success)?.Value;
        return (int.TryParse(digits, out var n) ? n : 0, text);
    }

    private static (NonNegativeInt Number, string Text) ReadPosted(string tileText)
    {
        var match = PostedRegex.Match(tileText);
        if (!match.Success || !int.TryParse(match.Groups[1].Value, out var n))
        {
            return (NonNegativeInt.Zero, string.Empty);
        }

        return (NonNegativeInt.From(PlainInt.From(n)), match.Value.Trim());
    }

    /// <summary>
    /// Stored project URLs must be canonical <c>/jobs/{slug}_~{id}</c> addresses. A href that
    /// already is one passes through; anything else is rebuilt from the parsed id and title.
    /// </summary>
    private static ProjectUrl ResolveProjectUrl(string href, long projectId, string title)
    {
        var absolute = UpworkSource.Instance.BuildAbsoluteUrl(PlainString.From(href));
        if (CanonicalProjectUrl.TryFrom(
                absolute.Primitive.AsPlain(),
                UpworkSource.Instance.CanonicalProjectUrlPattern,
                out var canonical))
        {
            return ProjectUrl.From(canonical.Primitive.AsPlain());
        }

        if (projectId > 0)
        {
            var rebuilt = UpworkSource.Instance.BuildCanonicalProjectUrl(
                SiteProjectId.From(PlainLong.From(projectId)),
                ProjectTitle.From(PlainString.From(title)));
            return ProjectUrl.From(rebuilt.Primitive.AsPlain());
        }

        return ProjectUrl.From(absolute.Primitive);
    }

    /// <summary>
    /// Upwork job ids sit after the literal <c>_~</c> separator in <c>/jobs/{slug}_~{id}</c>.
    /// The fetch shortcut <c>/jobs/~{id}</c> uses a bare <c>~</c> and is handled as a fallback.
    /// </summary>
    private static long ExtractProjectIdFromUrl(string url)
    {
        if (string.IsNullOrEmpty(url))
        {
            return 0;
        }

        var match = ProjectIdRegex.Match(url);
        if (match.Success && long.TryParse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture, out var matchedId))
        {
            return matchedId;
        }

        // Fallback: /jobs/~{id} fetch shortcut.
        var tilde = url.IndexOf("/~", StringComparison.Ordinal);
        if (tilde >= 0)
        {
            var digits = new string(url[(tilde + 2)..].TakeWhile(char.IsDigit).ToArray());
            if (long.TryParse(digits, System.Globalization.CultureInfo.InvariantCulture, out var shortcutId))
            {
                return shortcutId;
            }
        }

        return 0;
    }
}
