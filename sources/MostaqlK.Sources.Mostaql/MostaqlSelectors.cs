using MostaqlK.Core.Parsing;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Sources.Mostaql;

/// <summary>
/// The Mostaql module's DOM selector vocabulary: every class/id/attribute/path/regex fragment
/// the shared <c>Core/Parsing</c> engines and this module's thin parsers match against, as
/// immutable data. Every value here is byte-copied from the constants/inline literals the
/// parsers carried before generalization (A1) — a Mostaql redesign that only renames selectors
/// is a one-line edit in this file.
/// </summary>
public static class MostaqlSelectors
{
    private static PlainString P(string value) => PlainString.From(value);
    private static NonEmptyString N(string value) => NonEmptyString.From(PlainString.From(value));

    public static SelectorMap Selectors { get; } = new(
        // Was the inline XPaths/attr names in StructuralExtractor.ExtractMetaFields.
        MetaPanelId: P("project-meta-panel"),
        MetaContainerClassSubstring: P("meta-container"),
        MetaRowClassSubstring: P("meta-row"),
        MetaLabelClassSubstring: P("meta-label"),
        MetaValueClassSubstring: P("meta-value"),
        // Was the inline owner-card lookups in ExtractMetaFields / FindOwnerCard / DetailParser.
        OwnerStatsTableClassSubstring: P("table"),
        OwnerStatRowClassSubstring: P("justify-between"),
        OwnerCardClassSubstrings: [N("profile_card"), N("profile-card")],
        OwnerCardWrapperClassSubstrings: [N("card"), N("box")],
        OwnerNameClassSubstring: P("name"),
        OwnerUserIdAttribute: P("data-user-id"),
        // Was the inline details-area lookups repeated across the three parsers.
        DetailsTabId: P("projectDetailsTab"),
        ProjectDetailsClassSubstring: P("project-details"),
        DescriptionClassSubstring: P("text-wrapper-div"),
        // Was the inline skills lookups in DetailParser.ExtractSkills / LooksLikeSkillHref.
        SkillsListClassSubstring: P("skills"),
        SkillHrefSubstrings: [N("/skills/"), N("skill="), N("/tag/")],
        // Was the inline user-profile link sniff ("/u/" href, "u" path token).
        ProfileUrlPathSegment: P("/u/"),
        ProfileUrlSegmentToken: P("u"),
        // Was the inline DetailParser.CountBidItems attribute probe.
        BidItemAttribute: P("data-bid-item"),
        // Was the inline attachment sniff in StructuralExtractor.AttachmentFromLink.
        AttachmentItemClassSubstring: P("attachment"),
        AttachmentFileTypeAttribute: P("data-file-type"),
        AttachmentBadgeClassSubstring: P("ext-file"),
        // Was the inline ListingParser row/card/meta/brief XPaths.
        ListingRowClass: P("project-row"),
        ListingItemClass: P("project-item"),
        ListingMetaClass: P("project__meta"),
        ListingBriefClass: P("project__brief"),
        ProposalIconSpanClass: P("hsoub-file-signature-icon"),
        ProposalIconElementClass: P("fa-users"),
        // Was the inline ListingParser project-link fallback + ProjectIdRegex pattern.
        ProjectHrefPathSegment: P("/project/"),
        ProjectIdUrlPattern: P(@"/project/(\d+)"));
}
