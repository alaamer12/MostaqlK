namespace MostaqlK.Core.Terminology;

/// <summary>
/// Singular and plural display forms for a domain concept in a single language.
/// </summary>
/// <param name="Singular">Singular display form.</param>
/// <param name="Plural">Plural display form.</param>
public sealed record LocalizedTerm(string Singular, string Plural);
