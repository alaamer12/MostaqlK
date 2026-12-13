using System.Text.RegularExpressions;
using HtmlAgilityPack;
using MostaqlK.Core.Formatting;
using MostaqlK.Core.Parsing;
using MostaqlK.Models;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Sources.Nafezly.Parsing;

/// <summary>
/// Parses the nafezly projects-listing page into <see cref="ProjectSummary"/> rows. This is only the
/// ORDER OF OPERATIONS over the shared <see cref="HtmlStructureEngine"/> text helpers + the
/// nafezly <see cref="NafezlySelectors"/>/<see cref="NafezlyParseProfile"/> data — every row shape
/// and meta-icon signal comes from the A2 capture manifest (§2), so a nafezly redesign that renames
/// a class is a data edit, not a logic change here.
/// </summary>
/// <remarks>
/// Row grammar (verbatim per manifest): the 20 <c>div.project-box</c> cards, each with a title
/// <c>a[href="https://nafezly.com/project/{id}-{slug}"]</c>, an <c>h3.naskh</c> snippet, and a meta
/// column whose facts are icon spans — <c>fa-usd-circle</c> (budget), <c>fa-business-time</c>
/// (duration), <c>fa-ballot</c> (proposals "{n} عروض"), <c>fa-clock</c> (publish "منذ …"),
/// <c>fa-check-circle</c> (state, shown verbatim; state colour is never read into the data).
/// </remarks>
public static class NafezlyListingParser
{
    private static ParseProfile Profile => NafezlyParseProfile.Profile;
    private static SelectorMap S => NafezlySelectors.Selectors;

    // Naive state colours are ignored — the manifest is explicit that only the scraped TEXT is the
    // truth (contract §7); this set only documents the observed vocabulary and a defensive مغلق.
    internal static IReadOnlyList<NonEmptyString> StateVocabulary => NafezlyStates.All;

    private static readonly Regex ProjectIdRegex =
        new(S.ProjectIdUrlPattern.Value, RegexOptions.Compiled, TimeSpan.FromSeconds(1));

    public static IReadOnlyList<ProjectSummary> Parse(PlainString html, TimeProvider? clock = null)
    {
        if (html.IsNullOrWhiteSpace)
        {
            throw NafezlyParseErrors.EmptyHtml(NonEmptyString.From(PlainString.From(nameof(NafezlyListingParser))));
        }

        var doc = new HtmlDocument();
        doc.LoadHtml(html.Value);
        var root = doc.DocumentNode;

        var summaries = new List<ProjectSummary>();
        var seenIds = new HashSet<long>();

        foreach (var row in HtmlStructureEngine.SelectByClassContains(root, PlainString.From("div"), PlainString.From(S.ListingRowClass.Value)))
        {
            var summary = ParseRow(row, clock);
            if (summary is not null && summary.ProjectId.Primitive.Value > 0 && seenIds.Add(summary.ProjectId.Primitive.Value))
            {
                summaries.Add(summary);
            }
        }

        if (summaries.Count == 0)
        {
            // Identifier-blind redesign fallback (same idea as the Mostaql parser): a nafezly
            // redesign may drop the project-box class while keeping canonical /project/{id} links.
            foreach (var link in root.SelectNodes($"//a[contains(@href, '{S.ProjectHrefPathSegment}')]") ?? Enumerable.Empty<HtmlNode>())
            {
                var href = link.GetAttributeValue("href", string.Empty);
                var id = ExtractProjectIdFromUrl(href);
                var title = HtmlStructureEngine.Normalize(PlainString.From(HtmlEntity.DeEntitize(link.InnerText))).Value;
                if (id <= 0 || string.IsNullOrWhiteSpace(title) || !seenIds.Add(id))
                {
                    continue;
                }

                summaries.Add(new ProjectSummary
                {
                    ProjectId = SiteProjectId.From(PlainLong.From(id)),
                    Title = ProjectTitle.From(PlainString.From(title)),
                    Url = ResolveProjectUrl(href, id, title),
                    DiscoveredAt = UtcTimestamp.Now(clock),
                });
            }
        }

        if (summaries.Count == 0)
        {
            throw NafezlyParseErrors.NoProjectRows();
        }

        return summaries;
    }

    private static ProjectSummary? ParseRow(HtmlNode row, TimeProvider? clock)
    {
        var titleLink = row.SelectSingleNode(".//a[contains(@href, '/project/')]");
        if (titleLink is null)
        {
            return null;
        }

        var href = titleLink.GetAttributeValue("href", string.Empty);
        var projectId = ExtractProjectIdFromUrl(href);
        var title = HtmlStructureEngine.Normalize(PlainString.From(HtmlEntity.DeEntitize(titleLink.InnerText))).Value;
        if (projectId <= 0 || string.IsNullOrWhiteSpace(title))
        {
            return null;
        }

        // Snippet / brief (h3.naskh, truncated to the visible card height).
        var brief = HtmlStructureEngine.Normalize(PlainString.From(HtmlEntity.DeEntitize(row.SelectSingleNode($".//*[contains(concat(' ', normalize-space(@class), ' '), ' {S.ListingBriefClass} ')]")?.InnerText ?? string.Empty))).Value;

        // Meta-column facts, each located by its FontAwesome icon and read from the wrapping text span.
        var budget = MetaIconText(row, "fa-usd-circle");
        var proposals = MetaIconText(row, "fa-ballot");
        var publish = MetaIconText(row, "fa-clock");
        var status = MetaIconText(row, "fa-check-circle");

        // Owner card: the poster name anchor + the country line under it (the map-marker icon).
        // The listing did not carry the country before, so the feed card's sub-line fell back to a
        // dash/descriptor fallback; the DOM carries "مصر" verbatim in span.d-inline-block next to
        // the name (capture-manifest §2 owner block).
        // The owner block has TWO anchors with data-profile-role=owner (the avatar image wrapper
        // first, the name second). Take the one that carries text, then read the country from the
        // same block; the row-wide fallback handles a future markup that drops the wrapper div.
        var ownerNameAnchor = row.SelectSingleNode(".//a[@data-profile-role='owner' and not(img)]");
        var ownerName = HtmlStructureEngine.Normalize(PlainString.From(HtmlEntity.DeEntitize(ownerNameAnchor?.InnerText ?? string.Empty))).Value;
        var clientMeta = ExtractOwnerCountry(ownerNameAnchor);

        var (proposalCount, proposalText) = ArabicProposalParser.Parse(PlainString.From(proposals));
        var publishNum = IsRelativeTime(publish) ? ArabicRelativeTime.ParseRelativeNumber(PlainString.From(publish)) : NonNegativeInt.Zero;

        return new ProjectSummary
        {
            ProjectId = SiteProjectId.From(PlainLong.From(projectId)),
            Title = ProjectTitle.From(PlainString.From(title)),
            Url = ResolveProjectUrl(href, projectId, title),
            Description = PlainString.From(brief),
            ClientName = PlainString.From(ownerName),
            ClientMeta = ScrapedText.ClientMeta(PlainString.From(clientMeta)),
            Budget = ScrapedText.Budget(PlainString.From(budget)),
            ProjectStatus = ScrapedText.ProjectStatus(PlainString.From(status)),
            ProposalCount = proposalCount,
            ProposalCountText = proposalText.IsEmpty ? PlainString.From(proposals) : proposalText,
            PublishTimeNumber = publishNum,
            PublishTimeText = PlainString.From(publish),
            // DeliveryDays stays null on the listing (the detail page supplies the authoritative
            // JSON-LD workHours); the duration text is not a structured day count here.
            DeliveryDays = null,
            DiscoveredAt = UtcTimestamp.Now(clock),
        };
    }

    private static NonEmptyString? ToNonEmpty(string? value) =>
        value is not null && NonEmptyString.TryFrom(PlainString.From(value), out var nonEmpty)
            ? nonEmpty
            : null;

    /// <summary>
    /// Stored project URLs must be canonical <c>/project/{id}-{slug}</c> addresses. A href
    /// that already is one passes through; anything else (slugless, relative, off-pattern)
    /// is rebuilt from the parsed id and title so a non-canonical address can never be
    /// stored. The id-only last resort only fires when the href carried no usable id.
    /// </summary>
    private static ProjectUrl ResolveProjectUrl(string href, long projectId, string title)
    {
        var absolute = NafezlySource.Instance.BuildAbsoluteUrl(PlainString.From(href));
        if (CanonicalProjectUrl.TryFrom(absolute.Primitive, out var canonical))
        {
            return ProjectUrl.From(canonical.Primitive);
        }

        if (projectId > 0)
        {
            var rebuilt = NafezlySource.Instance.BuildCanonicalProjectUrl(
                SiteProjectId.From(PlainLong.From(projectId)),
                ProjectTitle.From(PlainString.From(title)));
            return ProjectUrl.From(rebuilt.Primitive);
        }

        return ProjectUrl.From(absolute.Primitive);
    }

    /// <summary>
    /// Reads one meta-column fact: the nafezly markup nests an empty icon <c>&lt;span class="fal fa-ballot"&gt;</c>
    /// inside a text <c>&lt;span class="d-inline-block kufi"&gt;… value</c>, so the value is the icon
    /// span's parent text.
    /// </summary>
    private static string MetaIconText(HtmlNode row, string iconClass)
    {
        var icon = row.SelectSingleNode($".//span[contains(@class, '{iconClass}')]");
        var container = icon?.ParentNode;
        if (container is null)
        {
            return string.Empty;
        }

        return HtmlStructureEngine.Normalize(PlainString.From(HtmlEntity.DeEntitize(container.InnerText))).Value;
    }

    /// <summary>
    /// Reads the owner country from the listing owner block: the map-marker icon's wrapping
    /// <c>span.d-inline-block</c> holds the country text ("مصر"). Source-blind within the row:
    /// no source id is referenced, just the captured DOM shape.
    /// </summary>
    private static string ExtractOwnerCountry(HtmlNode? ownerNameAnchor)
    {
        // The country lives in the owner name's parent block (div.d-inline-block), not in the row's
        // project-meta column; scoping there prevents another map-marker fact from being read.
        var scope = ownerNameAnchor?.ParentNode;
        var icon = scope?.SelectSingleNode(".//span[contains(@class, 'fa-map-marker-alt')]");
        var container = icon?.ParentNode;
        return container is null
            ? string.Empty
            : HtmlStructureEngine.Normalize(PlainString.From(HtmlEntity.DeEntitize(container.InnerText))).Value;
    }

    private static bool IsRelativeTime(string text) =>
        !string.IsNullOrEmpty(text) && Profile.RelativeTimeWords.Any(word => text.Contains(word.Value, StringComparison.Ordinal));

    /// <summary>
    /// Nafezly project URLs are "https://nafezly.com/project/{id}-{arabic-slug}". The id is the first
    /// numeric run right after "/project/", never the trailing slug digits — a slug ending in a
    /// number ("…-بالai-…-2024") would otherwise hijack the id (the exact class of bug the shared
    /// Mostaql parser documents). Falls back to the first standalone numeric segment if the prefix
    /// is ever absent.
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

        var firstSegment = url.TrimEnd('/').Split(new[] { '/', '-' }, StringSplitOptions.None).FirstOrDefault(s => s.Length > 0 && s.All(char.IsDigit));
        return firstSegment is not null && long.TryParse(firstSegment, System.Globalization.CultureInfo.InvariantCulture, out var id) ? id : 0;
    }

    /// <summary>
    /// Prev/next pagination (capture-manifest §2): <c>ul.pagination li.page-item a.page-link[rel=prev|next]</c>.
    /// Nafezly's next href echoes the FULL query (specialize/skills/pricing, commas %2C-encoded, page
    /// last), so the poller and B3 UI read the site's own link rather than rebuilding the query. The
    /// disabled prev is a <c>&lt;span&gt;</c> (no <c>a</c>), so it reads back as null. Newest-first
    /// ordering means the feed itself does not depend on this — it is exposed for the paging seam.
    /// </summary>
    public static (HttpUrl? Prev, HttpUrl? Next) ParsePagination(PlainString html)
    {
        if (html.IsNullOrWhiteSpace)
        {
            return (null, null);
        }

        var doc = new HtmlDocument();
        doc.LoadHtml(html.Value);
        var root = doc.DocumentNode;

        HttpUrl? Read(string rel)
        {
            var link = root.SelectSingleNode($"//ul[contains(@class, 'pagination')]//a[@rel='{rel}']");
            var href = link?.GetAttributeValue("href", string.Empty);
            // Attribute values arrive HTML-entity-encoded (&amp;amp; between facets) — the crawl
            // feeds these back as request URLs, so decode before returning (stress-audit P1).
            if (string.IsNullOrEmpty(href))
            {
                return null;
            }

            var decoded = HtmlEntity.DeEntitize(href);
            return HttpUrl.TryFrom(PlainString.From(decoded), out var url) ? url : null;
        }

        return (Read("prev"), Read("next"));
    }
}
