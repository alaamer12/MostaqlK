using MostaqlK.Core.Languages;
using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;

namespace MostaqlK.Core.Terminology;

/// <summary>
/// Shorthand entry points over <see cref="LexiconResolver"/> for resolving adaptive native
/// (single-source) or neutral (multi-source/empty) terminology forms.
/// </summary>
public static class LexiconShortcuts
{
    /// <summary>
    /// Resolves the bilingual <see cref="TermForm"/> for <paramref name="term"/> across
    /// <paramref name="selectedSources"/>.
    /// </summary>
    public static TermForm Term(
        SemanticTerm term,
        IReadOnlyList<ISourceDescriptor> selectedSources) =>
        LexiconResolver.Resolve(term, selectedSources).Form;

    /// <summary>
    /// Convenience overload resolving the bilingual <see cref="TermForm"/> for
    /// <paramref name="term"/> on a single <paramref name="source"/>.
    /// </summary>
    public static TermForm Term(
        SemanticTerm term,
        ISourceDescriptor source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return LexiconResolver.Resolve(term, [source]).Form;
    }

    /// <summary>
    /// Resolves the language-specific <see cref="Terminology.LocalizedTerm"/> for
    /// <paramref name="term"/> across <paramref name="selectedSources"/> using
    /// <paramref name="dictionary"/> and <paramref name="preferredLanguage"/>.
    /// </summary>
    public static LocalizedTerm LocalizedTerm(
        SemanticTerm term,
        IReadOnlyList<ISourceDescriptor> selectedSources,
        LanguageDictionaryService? dictionary,
        LanguageTag preferredLanguage) =>
        LexiconResolver.Resolve(term, selectedSources, preferredLanguage, dictionary).Form;

    /// <summary>
    /// Convenience overload resolving the language-specific <see cref="Terminology.LocalizedTerm"/>
    /// for <paramref name="term"/> on a single <paramref name="source"/>.
    /// </summary>
    public static LocalizedTerm LocalizedTerm(
        SemanticTerm term,
        ISourceDescriptor source,
        LanguageDictionaryService? dictionary,
        LanguageTag preferredLanguage)
    {
        ArgumentNullException.ThrowIfNull(source);
        return LexiconResolver.Resolve(term, [source], preferredLanguage, dictionary).Form;
    }

    /// <summary>
    /// Resolves the language-specific <see cref="Terminology.LocalizedTerm"/> for
    /// <paramref name="term"/> across <paramref name="selectedSources"/> using
    /// <see cref="LanguageDictionaryService.Default"/>.
    /// </summary>
    public static LocalizedTerm LocalizedTerm(
        SemanticTerm term,
        IReadOnlyList<ISourceDescriptor> selectedSources,
        LanguageTag preferredLanguage) =>
        LexiconResolver.Resolve(term, selectedSources, preferredLanguage, dictionary: null).Form;

    /// <summary>
    /// Convenience overload resolving the language-specific <see cref="Terminology.LocalizedTerm"/>
    /// for <paramref name="term"/> on a single <paramref name="source"/> using
    /// <see cref="LanguageDictionaryService.Default"/>.
    /// </summary>
    public static LocalizedTerm LocalizedTerm(
        SemanticTerm term,
        ISourceDescriptor source,
        LanguageTag preferredLanguage)
    {
        ArgumentNullException.ThrowIfNull(source);
        return LexiconResolver.Resolve(term, [source], preferredLanguage, dictionary: null).Form;
    }
}
