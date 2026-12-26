using MostaqlK.Core.Parsing;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Sources.Upwork;

/// <summary>
/// The Upwork module's DOM selector vocabulary. No capture manifest exists yet, so every value
/// is best-effort from Upwork's public DOM conventions (<c>data-test</c> attributes are the
/// site's own testing hooks and the most stable anchors available). A live capture will let
/// these be corrected in one place — that is the point of keeping them as data.
/// </summary>
public static class UpworkSelectors
{
    private static PlainString P(string value) => PlainString.From(value);
    private static NonEmptyString N(string value) => NonEmptyString.From(PlainString.From(value));

    public static SelectorMap Selectors { get; } = new(
        // Upwork's job-posting meta panel has no stable id — sentinel forces the class fallback.
        MetaPanelId: P("upwork-meta-panel-sentinel"),
        MetaContainerClassSubstring: P("job-details"),
        MetaRowClassSubstring: P("job-details"),
        MetaLabelClassSubstring: P("job-details--label"),
        MetaValueClassSubstring: P("job-details--value"),
        // Upwork has no owner-stats table shape the shared engine knows — sentinels neutralise it.
        OwnerStatsTableClassSubstring: P("upwork-owner-stats-unused"),
        OwnerStatRowClassSubstring: P("upwork-owner-row-unused"),
        OwnerCardClassSubstrings: [],
        OwnerCardWrapperClassSubstrings: [],
        OwnerNameClassSubstring: P("upwork-owner-name-unused"),
        OwnerUserIdAttribute: P("data-uid"),
        DetailsTabId: P("upwork-details-tab-unused"),
        ProjectDetailsClassSubstring: P("upwork-project-details-unused"),
        DescriptionClassSubstring: P("job-description"),
        SkillsListClassSubstring: P("upwork-skills-list-unused"),
        // Skill tags link to /skills/ only — /freelance-jobs/ links are job postings, not skills.
        SkillHrefSubstrings: [N("/skills/")],
        // Upwork freelancer profile URLs are /freelancers/{name}.
        ProfileUrlPathSegment: P("/freelancers/"),
        ProfileUrlSegmentToken: P("freelancers"),
        BidItemAttribute: P("data-proposal-id"),
        // Upwork job posts do not carry file attachments — sentinels keep the shared scanner off.
        AttachmentItemClassSubstring: P("upwork-attachment-unused"),
        AttachmentFileTypeAttribute: P("data-file-type-unused"),
        AttachmentBadgeClassSubstring: P("upwork-ext-badge-unused"),
        // Listing rows: Upwork search renders job tiles with data-test="JobTile".
        ListingRowClass: P("job-tile"),
        ListingItemClass: P("upwork-listing-item-unused"),
        ListingMetaClass: P("upwork-listing-meta-unused"),
        ListingBriefClass: P("upwork-brief-unused"),
        ProposalIconSpanClass: P("upwork-proposal-span-unused"),
        ProposalIconElementClass: P("upwork-proposal-icon-unused"),
        // Canonical job links are /jobs/{slug}_~{id}; the fetch shortcut is /jobs/~{id}.
        ProjectHrefPathSegment: P("/jobs/"),
        ProjectIdUrlPattern: P(@"_~(\d+)"));
}
