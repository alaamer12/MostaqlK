using MostaqlK.Core.Parsing;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Sources.Nafezly;

/// <summary>
/// The Nafezly module's DOM selector vocabulary: every class/id/attribute/path/regex fragment the
/// shared <c>Core/Parsing</c> engines and this module's thin parsers match against, as immutable
/// data derived from the A2 capture manifest
/// (<c>tools/ParserTests/Fixtures/nafezly/capture-manifest.md</c>). A nafezly redesign that only
/// renames selectors is a one-line edit here.
/// </summary>
/// <remarks>
/// Sentinels: several <see cref="SelectorMap"/> members exist to serve Mostaql's owner-card /
/// details-tab shapes, which nafezly does not use (its owner block is app-gated —
/// capture-manifest §1.9-§1.10). Those members are given a value that cannot match anywhere
/// on a nafezly page, so the shared engine's owner-card lookup resolves to nothing and the
/// nafezly parser extracts the equivalent facts directly instead. No engine behavior is
/// touched. Nafezly attachments use their own markup (`thumbnail-nafezly` CDN anchors),
/// extracted module-locally by <c>NafezlyDetailParser.ExtractAttachments</c> — the shared
/// attachment scanner's signals (data-file-type, bdi badges) don't match nafezly markup.
/// </remarks>
public static class NafezlySelectors
{
    private static PlainString P(string value) => PlainString.From(value);
    private static NonEmptyString N(string value) => NonEmptyString.From(PlainString.From(value));

    public static SelectorMap Selectors { get; } = new(
        // The detail meta panel ("بطاقة المشروع") has no stable id — a guaranteed-absent sentinel
        // makes ExtractMetaFields skip the id lookup and use the scoped container-class fallback.
        MetaPanelId: P("nafezly-meta-panel-sentinel"),
        // Scoped within the بطاقة المشروع card (see NafezlyDetailParser): the rows container is a
        // div.col-12.row and every label/value row is a div.col-12.row.
        MetaContainerClassSubstring: P("row"),
        MetaRowClassSubstring: P("row"),
        // Label cell carries "text-right"; the value cell is the only one also carrying "font-1".
        MetaLabelClassSubstring: P("text-right"),
        MetaValueClassSubstring: P("font-1"),
        // Nafezly owner stats are app-gated (no server-rendered stats table), so the owner-card
        // scan is neutralised with unmatched sentinels and the thin parser reads the name directly.
        OwnerStatsTableClassSubstring: P("nafezly-owner-stats-unused"),
        OwnerStatRowClassSubstring: P("nafezly-owner-row-unused"),
        OwnerCardClassSubstrings: [],
        OwnerCardWrapperClassSubstrings: [],
        OwnerNameClassSubstring: P("nafezly-owner-name-unused"),
        OwnerUserIdAttribute: P("data-owner-id"),
        // Details-tab / description class: nafezly's brief lives in the JSON-LD description + the
        // body prose, so the shared tab-scoped lookup is neutralised and the thin parser extracts
        // the description itself.
        DetailsTabId: P("nafezly-details-tab-unused"),
        ProjectDetailsClassSubstring: P("nafezly-project-details-unused"),
        DescriptionClassSubstring: P("nafezly-desc-unused"),
        // Skills: identifier-blind recognition is by the skill-taxonomy href (class-driven <ul>
        // fallback is unused because nafezly renders skill pills as loose anchors, not a list).
        SkillsListClassSubstring: P("nafezly-skills-list-unused"),
        SkillHrefSubstrings: [N("/projects/skill/")],
        // Nafezly has no /u/{username} profile URLs (every person anchor is javascript:void(0) +
        // js-profile-app-gate) — a sentinel that never appears keeps the shared profile-link sniff
        // from grabbing an unrelated href.
        ProfileUrlPathSegment: P("nafezly-profile-path-unused"),
        ProfileUrlSegmentToken: P("nafezly"),
        // Proposal rows carry a data-score attribute (capture-manifest §1.6); the deterministic
        // offer count is what the thin parser uses. Unused by the shared engines.
        BidItemAttribute: P("data-score"),
        // Nafezly attachments are `thumbnail-nafezly` CDN anchors, not the shared scanner's
        // data-file-type/bdi-badge shape — the shared scanner stays neutralised and
        // NafezlyDetailParser.ExtractAttachments handles them module-locally.
        AttachmentItemClassSubstring: P("nafezly-attachment-unused"),
        AttachmentFileTypeAttribute: P("data-file-type-unused"),
        AttachmentBadgeClassSubstring: P("nafezly-ext-badge-unused"),
        // Listing rows are the 20 div.project-box cards per page (exact class in capture-manifest §2).
        ListingRowClass: P("project-box"),
        ListingItemClass: P("nafezly-listing-item-unused"),
        ListingMetaClass: P("nafezly-listing-meta-unused"),
        ListingBriefClass: P("naskh"),
        // Proposals meta item is signalled by the fa-ballot icon (the span-class signals are the
        // Mostaql redesign shapes and never appear on nafezly).
        ProposalIconSpanClass: P("nafezly-proposal-span-unused"),
        ProposalIconElementClass: P("fa-ballot"),
        // Project link href shape + id regex (slug→id: the first digits after /project/).
        ProjectHrefPathSegment: P("/project/"),
        ProjectIdUrlPattern: P(@"/project/(\d+)"));
}
