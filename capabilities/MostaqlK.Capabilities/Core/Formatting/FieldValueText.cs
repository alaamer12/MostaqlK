using System.Globalization;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Formatting;

/// <summary>
/// The small formatting vocabulary a source uses to turn one parsed field into the string the details
/// page shows. It is deliberately a set of FUNCTIONS and not a table of known keys: a module composes
/// these inside its own <see cref="MostaqlK.Core.Sources.FieldSpec"/> entry, so adding a field kind
/// never means editing shared UI (v4 D57). The old shape kept the same logic in a
/// <c>switch</c> inside the renderer with a <c>_ =&gt; null</c> default, which silently dropped every
/// key someone forgot to register there.
/// </summary>
public static class FieldValueText
{
    /// <summary>Whitespace and empty are the same answer as null: no value, so the row is omitted.</summary>
    public static NonEmptyString? NonEmpty(PlainString? value) =>
        value is { } plain && NonEmptyString.TryFrom(plain, out NonEmptyString nonEmpty)
            ? nonEmpty
            : null;

    /// <summary>A day count in the site's own Arabic phrasing, or nothing when the source has no duration.</summary>
    public static NonEmptyString? Days(DurationDays? days) =>
        days is { } value ? ArabicRelativeTime.Days(value) : null;

    /// <summary>A count shown as a number; zero means "none recorded", which is not a fact worth a row.</summary>
    public static NonEmptyString? Count(NonNegativeInt? count) =>
        count is { } value && value.Value > 0
            ? NonEmptyString.From(PlainString.From(value.Value.ToString(CultureInfo.InvariantCulture)))
            : null;

    /// <summary>A percentage the site stated, in invariant digits so it never reorders inside Arabic text.</summary>
    public static NonEmptyString? Percent(PercentageDecimal? rate) =>
        rate is { } value
            ? NonEmptyString.From(PlainString.From(value.Value.ToString("0.##", CultureInfo.InvariantCulture) + "%"))
            : null;

    /// <summary>How many proposals a project has drawn, phrased the way the site phrases it.</summary>
    public static NonEmptyString? Proposals(ProposalCount? count) =>
        count is { } value && value.Primitive.Value > 0 ? ArabicProposalParser.Format(value) : null;
}
