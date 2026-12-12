using System.Text.RegularExpressions;
using HtmlAgilityPack;
using MostaqlK.Models;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Sources.Nafezly.Parsing;

/// <summary>
/// Reads the offer rows off a nafezly project page (v4 R3.4 — the per-project bidder data §4.2
/// found sitting in the HTML and thrown away). This is module-side, so it names nafezly's own card
/// classes directly, exactly as <see cref="NafezlySelectors"/> does; shared code gains no branch.
/// <para>
/// Identity is the numeric user id inside the avatar URL (R3.2), never the display name: names
/// collide and get edited, the id does not. A row whose id cannot be read is dropped rather than
/// stored under a name, because a bidder the score cannot re-find later is worse than one missing
/// from this crawl — R4.13 states unresolved rivals instead of guessing them.
/// </para>
/// <para>
/// Amount and delivery days are NOT on an anonymous offer row, so they stay null here. The parser
/// does not infer a price from the offer text; the session-gated read is the only place those
/// numbers exist (§4.3), and until it runs the competition factor renormalises over what is real
/// (R4.4).
/// </para>
/// </summary>
public static partial class NafezlyBidderParser
{
    /// <summary>The numeric user id is the first path segment of the avatar filename.</summary>
    [GeneratedRegex(@"/avatars/[^/""]*/(?<uid>\d+)_", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex AvatarUserId();

    public static IReadOnlyList<ProjectBidder> Parse(HtmlNode root, SiteProjectId siteProjectId)
    {
        var bidders = new List<ProjectBidder>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var row in root.Descendants("div")
                     .Where(d => d.GetAttributeValue("class", string.Empty).Contains("offer-order", StringComparison.Ordinal)))
        {
            // A rival with no avatar id is still a rival. Dropping it would silently shrink the depth
            // the competition factor measures, so the row is keyed by the site's own offer id and
            // marked unresolved — R4.13's rule that an unresolved rival contributes nothing but the
            // gap is STATED, applied one row earlier than the batch resolver.
            var avatarKey = ExtractPerformerKey(row);
            var offerId = ExtractOfferId(row);
            var key = avatarKey ?? (offerId is null ? null : ProjectBidder.UnresolvedKeyPrefix.Value + offerId);
            if (key is null || !seen.Add(key))
            {
                continue;
            }

            bidders.Add(new ProjectBidder
            {
                Source = NafezlySource.Instance.Id,
                SiteProjectId = siteProjectId,
                PerformerKey = PerformerKey.From(PlainString.From(key)),
                DisplayName = ToNonEmpty(ExtractDisplayName(row)),
                OfferId = ToNonEmpty(offerId),
                // The site truncates this itself («...») and the row carries no amount, so both stay
                // verbatim-or-null: R3.1 stores the preview as-is, and nothing here invents a price.
                BidText = ToNonEmpty(ExtractOfferText(row)),
            });
        }

        return bidders;
    }

    private static string? ExtractPerformerKey(HtmlNode row)
    {
        foreach (var img in row.Descendants("img"))
        {
            var match = AvatarUserId().Match(img.GetAttributeValue("src", string.Empty));
            if (match.Success)
            {
                return match.Groups["uid"].Value;
            }
        }

        return null;
    }

    /// <summary>
    /// The row carries TWO profile links: the avatar wrapper, which has no text, and the name link,
    /// whose direct text is the display name and which also wraps the star block. So the first anchor
    /// with its own text wins, and only that anchor's direct text nodes are read — otherwise the
    /// rating markup rides along inside the name.
    /// </summary>
    private static string? ExtractDisplayName(HtmlNode row)
    {
        foreach (var link in row.Descendants("a")
                     .Where(a => a.GetAttributeValue("class", string.Empty).Contains("profile-app-gate", StringComparison.Ordinal)))
        {
            var text = string.Join(' ', link.ChildNodes
                .Where(n => n.NodeType == HtmlNodeType.Text)
                .Select(n => HtmlEntity.DeEntitize(n.InnerText).Trim())
                .Where(s => s.Length > 0));

            if (text.Length > 0)
            {
                return text;
            }
        }

        return null;
    }

    private static string? ExtractOfferId(HtmlNode row) => row
        .Descendants()
        .Select(n => n.GetAttributeValue("data-type_id", string.Empty))
        .FirstOrDefault(id => id.Length > 0);

    /// <summary>The offer's opening paragraph, verbatim including the site's own «...» cut.</summary>
    private static string? ExtractOfferText(HtmlNode row)
    {
        var text = row.Descendants("h3").FirstOrDefault()?.InnerText;
        text = text?.Trim();
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    private static NonEmptyString? ToNonEmpty(string? value) =>
        value is not null && NonEmptyString.TryFrom(PlainString.From(value), out var nonEmpty)
            ? nonEmpty
            : null;
}
