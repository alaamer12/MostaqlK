using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Terminology;

/// <summary>
/// Singular and plural display forms for a domain concept in a single language.
/// </summary>
/// <param name="Singular">Singular display form.</param>
/// <param name="Plural">Plural display form.</param>
public sealed record LocalizedTerm(NonEmptyString Singular, NonEmptyString Plural)
{
    /// <summary>Convenience constructor wrapping non-empty boundary strings.</summary>
    public LocalizedTerm(PlainString singular, PlainString plural)
        : this(NonEmptyString.From(singular), NonEmptyString.From(plural))
    {
    }
}
