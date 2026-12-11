using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Models;

/// <summary>
/// One offer row seen on a project's detail page (v4 R3.4 — the per-project bidder table nothing
/// existed for, and §4.2 — data the shipped parser already counted and then threw away).
/// <para>
/// Identity is the numeric user id embedded in the avatar URL prefix (<see cref="PerformerKey"/>,
/// R3.2); the display name is a label only, because names collide and change while that id does not.
/// </para>
/// <para>
/// <see cref="BidAmount"/>, <see cref="DeliveredDays"/> and <see cref="State"/> are null on an
/// anonymous Nafezly offer row — the page does not show them — and a null here means exactly that.
/// The competition factor reads the rows it has and renormalises over the rest (R4.4); it never
/// receives a guessed amount.
/// </para>
/// </summary>
public sealed class ProjectBidder
{
    public required SourceId Source { get; init; }

    /// <summary>The site's own project number, never the banded internal id (§1 I2).</summary>
    public required SiteProjectId SiteProjectId { get; init; }

    /// <summary>
    /// Marks a key that is NOT a person id: the page carried no avatar id, so the row is keyed by the
    /// site's offer id instead. One shared constant, because the prefix is the state — see
    /// <see cref="IsResolvedIdentity"/>.
    /// </summary>
    public static readonly NonEmptyString UnresolvedKeyPrefix = NonEmptyString.From(PlainString.From("offer:"));

    /// <summary>Numeric user id from the avatar URL prefix (R3.2), or <c>offer:</c> + the site's offer id.</summary>
    public required PerformerKey PerformerKey { get; init; }

    /// <summary>
    /// False when the row's key is an offer id rather than a person id. Derived from the key instead of
    /// stored in a column: a flag beside the key could disagree with it after one of the two was
    /// written, and "is this rival resolvable" has exactly one honest source — what the key actually is.
    /// An unresolved rival still counts toward depth; it just cannot feed a factor that needs to look
    /// the person up (R4.13: contribute nothing, state the gap).
    /// </summary>
    public PlainBool IsResolvedIdentity =>
        PlainBool.From(!PerformerKey.Primitive.Value.StartsWith(UnresolvedKeyPrefix.Value, StringComparison.Ordinal));

    public NonEmptyString? DisplayName { get; init; }

    /// <summary>The site's own offer id (<c>data-type_id</c>). Captured because the page states it and it
    /// is the only handle on "the same offer across two crawls", but NOT stored: <c>project_bidders</c>
    /// has no such column and inventing a migration for a non-identifying field is not this row's job
    /// (R3.2 keys identity on the numeric user id). A parser test asserts it is read correctly.</summary>
    public NonEmptyString? OfferId { get; init; }

    public NonNegativeDecimal? BidAmount { get; init; }

    public DurationDays? DeliveredDays { get; init; }

    /// <summary>The offer's own state text, verbatim from the page. Null when the page states none.</summary>
    public NonEmptyString? State { get; init; }

    /// <summary>Opening text of the offer, stored as-is (R3.1 — no truncation policy beyond the site's own).</summary>
    public NonEmptyString? BidText { get; init; }
}
