using System.Text.RegularExpressions;
using HtmlAgilityPack;
using MostaqlK.Core.Formatting;
using MostaqlK.Core.Parsing;
using MostaqlK.Models;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Sources.Mostaql.Parsing;

/// <summary>
/// Parses the Mostaql projects listing page HTML into a collection of <see cref="ProjectSummary"/>.
/// Mirrors the "projects_list" branch of the Python prototype `analyzer.py`
/// (see .repertoire/progress/python/parser/scratch/analyzer.py).
/// After the A1 generalization this file is only the ORDER OF OPERATIONS: the generic text
/// helpers live in <c>Core/Parsing</c> and every Mostaql row class / vocabulary word arrives as
/// <see cref="MostaqlSelectors"/>/<see cref="MostaqlParseProfile"/> data.
/// </summary>
public static class ListingParser
{
    private static ParseProfile Profile => MostaqlParseProfile.Profile;
    private static SelectorMap S => MostaqlSelectors.Selectors;

    public static IReadOnlyList<ProjectSummary> Parse(PlainString html, TimeProvider? clock = null)
    {
        if (html.IsNullOrWhiteSpace)
        {
            throw ParseErrors.EmptyHtml(NonEmptyString.From(PlainString.From(nameof(ListingParser))));
        }

        var doc = new HtmlDocument();
        doc.LoadHtml(html.Value);
        var root = doc.DocumentNode;

        var rows = root.SelectNodes($"//tr[contains(concat(' ', normalize-space(@class), ' '), ' {S.ListingRowClass} ')]");

        var summaries = new List<ProjectSummary>();

        if (rows is not null && rows.Count > 0)
        {
            foreach (var row in rows)
            {
                var summary = ParseRow(row, clock);
                if (summary is not null)
                {
                    summaries.Add(summary);
                }
            }
        }
        else
        {
            // Fallback observed shape: div.project-item cards instead of table rows.
            var items = root.SelectNodes($"//div[contains(concat(' ', normalize-space(@class), ' '), ' {S.ListingItemClass} ')]");
            if (items is not null)
            {
                foreach (var item in items)
                {
                    var summary = ParseRow(item, clock);
                    if (summary is not null)
                    {
                        summaries.Add(summary);
                    }
                }
            }

        }

        if (summaries.Count == 0)
        {
            // A redesign may remove both row/card class names while retaining canonical
            // /project/{id} links. Keep discovery alive with the visible title; enrichment
            // obtains the full detail page later.
            var seenIds = new HashSet<long>();
            foreach (var link in root.SelectNodes($"//a[contains(@href, '{S.ProjectHrefPathSegment}')]") ?? Enumerable.Empty<HtmlNode>())
            {
                var id = ExtractProjectIdFromUrl(link.GetAttributeValue("href", string.Empty));
                var title = HtmlStructureEngine.Normalize(PlainString.From(HtmlEntity.DeEntitize(link.InnerText))).Value;
                if (id <= 0 || string.IsNullOrWhiteSpace(title) || !seenIds.Add(id))
                {
                    continue;
                }

                var rawUrl = link.GetAttributeValue("href", string.Empty);
                summaries.Add(new ProjectSummary
                {
                    ProjectId = SiteProjectId.From(PlainLong.From(id)),
                    Title = ProjectTitle.From(PlainString.From(title)),
                    Url = ResolveProjectUrl(rawUrl, id, title),
                    DiscoveredAt = UtcTimestamp.Now(clock),
                });
            }
        }

        if (summaries.Count == 0)
        {
            // Neither shape found at all - likely not a listing page / structure changed drastically.
            throw ParseErrors.NoProjectRows();
        }

        return summaries;
    }

    private static ProjectSummary? ParseRow(HtmlNode row, TimeProvider? clock)
    {
        // Title link is realistically an <h2><a>...</a></h2> per analyzer.py's sample_list_title.
        var titleLink = row.SelectSingleNode(".//h2/a") ?? row.SelectSingleNode(".//a");
        if (titleLink is null)
        {
            return null;
        }

        var title = HtmlStructureEngine.Normalize(PlainString.From(HtmlEntity.DeEntitize(titleLink.InnerText))).Value;
        var url = titleLink.GetAttributeValue("href", string.Empty);

        // ASSUMPTION: no explicit data-project-id attribute has been observed in the sample
        // pages, so the numeric project id is parsed from the trailing digits of the project
        // URL (Mostaql project URLs end in "-<id>" or "/<id>"), falling back to 0 when absent.
        var projectId = ExtractProjectIdFromUrl(url);

        var meta = row.SelectSingleNode($".//ul[contains(concat(' ', normalize-space(@class), ' '), ' {S.ListingMetaClass} ')]");

        string clientName = string.Empty;
        int proposalCount = 0;
        string proposalCountText = string.Empty;
        int publishTimeNumber = 0;
        string publishTimeText = string.Empty;
        string description = string.Empty;

        var briefNode = row.SelectSingleNode($".//p[contains(@class, '{S.ListingBriefClass}')]/a")
                         ?? row.SelectSingleNode($".//p[contains(@class, '{S.ListingBriefClass}')]");
        if (briefNode is not null)
        {
            description = HtmlStructureEngine.Normalize(PlainString.From(HtmlEntity.DeEntitize(briefNode.InnerText))).Value;
        }

        if (meta is not null)
        {
            var metaItems = meta.SelectNodes("./li");
            if (metaItems is not null)
            {
                // ASSUMPTION: metaItems commonly appear in the order [client name, posted
                // relative time, proposal count] as separate <li> entries. 
                // We use heuristics to identify them since the order can vary.
                foreach (var li in metaItems)
                {
                    var text = HtmlStructureEngine.Normalize(PlainString.From(HtmlEntity.DeEntitize(li.InnerText))).Value;
                    if (string.IsNullOrEmpty(text))
                    {
                        continue;
                    }

                    // Check for the proposal icon as a stronger signal than just text content.
                    var hasProposalIcon = li.SelectSingleNode($".//span[contains(@class, '{S.ProposalIconSpanClass}')]") != null
                                          || li.SelectSingleNode($".//i[contains(@class, '{S.ProposalIconElementClass}')]") != null;

                    if (hasProposalIcon || LooksLikeProposalCount(text))
                    {
                        var (num, origText) = ArabicProposalParser.Parse(PlainString.From(text));
                        proposalCount = num.Primitive.Value;
                        proposalCountText = origText.Value;
                    }
                    else if (Profile.RelativeTimeWords.Any(word => text.Contains(word.Value)))
                    {
                        publishTimeNumber = ArabicRelativeTime.ParseRelativeNumber(PlainString.From(text)).Value;
                        publishTimeText = text;
                    }
                    else if (string.IsNullOrEmpty(clientName))
                    {
                        clientName = text;
                    }
                }
            }
        }

        return new ProjectSummary
        {
            ProjectId = SiteProjectId.From(PlainLong.From(projectId)),
            Title = ProjectTitle.From(PlainString.From(title)),
            Url = ResolveProjectUrl(url, projectId, title),
            ClientName = PlainString.From(clientName),
            PublishTimeNumber = NonNegativeInt.From(PlainInt.From(Math.Max(0, publishTimeNumber))),
            PublishTimeText = PlainString.From(publishTimeText),
            ProposalCount = ProposalCount.From(PlainInt.From(Math.Max(0, proposalCount))),
            ProposalCountText = PlainString.From(proposalCountText),
            Description = PlainString.From(description),
            DiscoveredAt = UtcTimestamp.Now(clock),
        };
    }

    /// <summary>
    /// Stored project URLs must be canonical <c>/project/{id}-{slug}</c> addresses. A href
    /// that already is one passes through; anything else (slugless, relative, off-pattern)
    /// is rebuilt from the parsed id and title so a non-canonical address can never be
    /// stored. The id-only last resort only fires when the href carried no usable id.
    /// </summary>
    private static ProjectUrl ResolveProjectUrl(string href, long projectId, string title)
    {
        var absolute = MostaqlSource.Instance.BuildAbsoluteUrl(PlainString.From(href));
        if (CanonicalProjectUrl.TryFrom(absolute.Primitive, out var canonical))
        {
            return ProjectUrl.From(canonical.Primitive);
        }

        if (projectId > 0)
        {
            var rebuilt = MostaqlSource.Instance.BuildCanonicalProjectUrl(
                SiteProjectId.From(PlainLong.From(projectId)),
                ProjectTitle.From(PlainString.From(title)));
            return ProjectUrl.From(rebuilt.Primitive);
        }

        return ProjectUrl.From(absolute.Primitive);
    }

    private static bool LooksLikeProposalCount(string text) =>
        Profile.ProposalWords.Any(word => text.Contains(word.Value));

    private static readonly Regex ProjectIdRegex =
        new(MostaqlSelectors.Selectors.ProjectIdUrlPattern.Value, RegexOptions.Compiled, TimeSpan.FromSeconds(1));

    /// <summary>
    /// Mostaql project URLs are "/project/{id}-{arabic-slug}". The id is therefore the FIRST
    /// numeric segment after "/project/", not the last numeric run in the URL - a slug that
    /// happens to contain a number ("...-canva-2024", "...-logo-3d") used to hijack the id and
    /// silently key the whole record to the wrong project. Falls back to the first standalone
    /// numeric segment when the "/project/" prefix is absent (e.g. a relative/redesigned URL).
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

        var trimmed = url.TrimEnd('/');
        var firstSegment = trimmed.Split(['/', '-'], StringSplitOptions.None).FirstOrDefault(s => s.Length > 0 && s.All(char.IsDigit));
        return firstSegment is not null && long.TryParse(firstSegment, System.Globalization.CultureInfo.InvariantCulture, out var id) ? id : 0;
    }
}
