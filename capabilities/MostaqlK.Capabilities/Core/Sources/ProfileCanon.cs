using MostaqlK.Models;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Sources;

/// <summary>
/// How one canon slot gets filled (v4 R2.5). This is the distinction the profile page renders as
/// «يُدخل هنا» versus «يُقرأ» versus «يحتاج جلسة», and it is the reason the completeness figure can be
/// honest: an unfilled read slot is not something the user forgot to type.
/// </summary>
public enum ProfileCanonFill
{
    /// <summary>The user owns the value and the form has a row for it.</summary>
    UserEdits,

    /// <summary>Only the site knows it, and an anonymous read can produce it.</summary>
    PublicRead,

    /// <summary>Only the site knows it, and only a session read can produce it (v4 §4.3/§4.6).</summary>
    SessionRead,
}

/// <summary>
/// One slot of a source's reference profile — the data half of what
/// <see cref="MostaqlK.Core.Parsing.FieldProfileData"/> is to the inference engine and what
/// <see cref="MostaqlK.Core.Analysis.WinnabilityProfileTable"/> is to the score engine. R2.4 makes the canon a real source's
/// field set, so a new source adds slots to its own list and changes no engine.
/// </summary>
public sealed record ProfileCanonField
{
    /// <summary>
    /// The canon slug, in the same snake_case vocabulary the reference extractor prints (§4.8). It is
    /// both the lookup key into a scraped read and the string that lands in
    /// <see cref="UserProfile.CompletenessMissing"/> (R2.6), so one key never has two spellings.
    /// </summary>
    public required ProfileCanonKey Key { get; init; }

    /// <summary>Arabic label shown in the missing list — the site's own wording, authored by the module.</summary>
    public required NonEmptyString LabelAr { get; init; }

    /// <summary>
    /// Which reference axis the slot belongs to. Display grouping ONLY (R2.4): the six axes are never a
    /// second source of truth and the engine never reads this to decide a number.
    /// </summary>
    public required NonEmptyString AxisAr { get; init; }

    public ProfileCanonFill Fill { get; init; } = ProfileCanonFill.PublicRead;

    /// <summary>
    /// How this slot is judged filled. Null — the normal case — means the scraped field of the same
    /// <see cref="Key"/>, so a read slot costs one line of module data and nothing else. A lambda is
    /// supplied only where the app holds the fact in a typed column instead of a scraped key (the
    /// self-declared facts of R1.1's thin layer).
    /// </summary>
    public Func<ProfileFacts, PlainBool>? IsFilled { get; init; }

    /// <summary>
    /// True when the profile page shows this slot as a read fact card. Which slots deserve a card is a
    /// judgement about THIS site, so it is module data: the mockup curates six for one platform and the
    /// app renders whatever that platform's list marks. Default false, because a reference file is longer
    /// than any page should be.
    /// <para>
    /// Only a read slot may be shown: the facts the user types already have their own editable cells, and
    /// a value that appears twice on one page is two chances to disagree.
    /// </para>
    /// </summary>
    public PlainBool ShownAsFact { get; init; }

    /// <summary>The one question the engine asks a slot; no threshold, no weight, no partial credit.</summary>
    public PlainBool Evaluate(ProfileFacts facts) =>
        IsFilled?.Invoke(facts) ?? facts.HasScraped(Key);

    /// <summary>
    /// The text the fact card prints. The read stores what the site itself rendered — a percentage, an
    /// absolute date, a count — so the app shows that string rather than re-parsing it into a number it
    /// cannot re-format honestly (R6.9's «as read», and the reason no formatter here invents a unit).
    /// Null when nothing was read, which is the same answer as an unfilled slot.
    /// </summary>
    public NonEmptyString? ReadValue(ProfileFacts facts) =>
        facts.ScrapedValue(Key);
}

/// <summary>
/// A source's reference profile: the slots its own site can show for a freelancer, and nothing else
/// (v4 R2.4 / D4 — the canon is a real field set, not an invented ideal profile). Mostaql's list is the
/// owner's proven extractor schema for that site; Nafezly's is shorter because Nafezly's pages carry
/// less, and the two ratios differ for that reason alone — no code branch compares them.
/// <para>
/// A source that ships no canon ships no ring: <see cref="ISourceDescriptor.ProfileCanon"/> is null and
/// the profile page omits the whole section (R6.9 — absent, not empty).
/// </para>
/// </summary>
public sealed record ProfileCanon(IReadOnlyList<ProfileCanonField> Fields)
{
    /// <summary>Total slots, which is the denominator of اكتمال and the length of a fully missing list.</summary>
    public NonNegativeInt Total => NonNegativeInt.From(PlainInt.From(Fields.Count));
}
