using System.Collections.Frozen;
using MostaqlK.Core.Conventions;
using MostaqlK.Core.Languages;
using MostaqlK.Core.Types.Brands;

namespace MostaqlK.Core.Terminology;

/// <summary>
/// Multi-language singular/plural forms for a <see cref="SemanticTerm"/>, preserving
/// backward-compatible Arabic and English accessors over an Open/Closed translation map.
/// </summary>
public sealed record TermForm
{
    private readonly FrozenDictionary<LanguageTag, LocalizedTerm> _translations;

    /// <summary>
    /// Initializes a bilingual <see cref="TermForm"/> with explicit Arabic and English forms.
    /// </summary>
    /// <param name="singularAr">Arabic singular form.</param>
    /// <param name="pluralAr">Arabic plural form.</param>
    /// <param name="singularEn">English singular form.</param>
    /// <param name="pluralEn">English plural form.</param>
    public TermForm(string singularAr, string pluralAr, string singularEn, string pluralEn)
    {
        ArgumentNullException.ThrowIfNull(singularAr);
        ArgumentNullException.ThrowIfNull(pluralAr);
        ArgumentNullException.ThrowIfNull(singularEn);
        ArgumentNullException.ThrowIfNull(pluralEn);

        _translations = new Dictionary<LanguageTag, LocalizedTerm>
        {
            [LanguageTag.Arabic] = new(singularAr, pluralAr),
            [LanguageTag.English] = new(singularEn, pluralEn),
        }.ToFrozenDictionary();
    }

    /// <summary>
    /// Initializes a <see cref="TermForm"/> from an arbitrary <paramref name="translations"/> map
    /// keyed by <see cref="LanguageTag"/>.
    /// </summary>
    public TermForm(IReadOnlyDictionary<LanguageTag, LocalizedTerm> translations)
    {
        ArgumentNullException.ThrowIfNull(translations);
        if (translations.Count == 0)
        {
            throw new ArgumentException("TermForm requires at least one translation.", nameof(translations));
        }

        var copy = new Dictionary<LanguageTag, LocalizedTerm>(translations.Count);
        foreach ((LanguageTag tag, LocalizedTerm term) in translations)
        {
            if (Presence.IsBlank(tag.Value))
            {
                throw new ArgumentException("Translation language tag must be non-blank.", nameof(translations));
            }

            ArgumentNullException.ThrowIfNull(term);
            ArgumentNullException.ThrowIfNull(term.Singular);
            ArgumentNullException.ThrowIfNull(term.Plural);
            copy[tag] = term;
        }

        _translations = copy.ToFrozenDictionary();
    }

    /// <summary>Immutable map of registered translations keyed by <see cref="LanguageTag"/>.</summary>
    public IReadOnlyDictionary<LanguageTag, LocalizedTerm> Translations => _translations;

    /// <summary>Arabic singular form.</summary>
    public string SingularAr => ResolveFor(LanguageTag.Arabic).Singular;

    /// <summary>Arabic plural form.</summary>
    public string PluralAr => ResolveFor(LanguageTag.Arabic).Plural;

    /// <summary>English singular form.</summary>
    public string SingularEn => ResolveFor(LanguageTag.English).Singular;

    /// <summary>English plural form.</summary>
    public string PluralEn => ResolveFor(LanguageTag.English).Plural;

    /// <summary>
    /// Returns a new <see cref="TermForm"/> with <paramref name="term"/> added or replaced
    /// for <paramref name="language"/> without mutating the current instance.
    /// </summary>
    public TermForm WithTranslation(LanguageTag language, LocalizedTerm term)
    {
        if (Presence.IsBlank(language.Value))
        {
            throw new ArgumentException("Language tag must be non-blank.", nameof(language));
        }

        ArgumentNullException.ThrowIfNull(term);

        var merged = new Dictionary<LanguageTag, LocalizedTerm>(_translations)
        {
            [language] = term,
        };
        return new TermForm(merged);
    }

    /// <summary>
    /// Resolves the best matching <see cref="LocalizedTerm"/> for <paramref name="requested"/>
    /// by walking <see cref="LanguageDictionaryService.ResolveFallbackChain"/>, then
    /// <see cref="LanguageTag.English"/>, then the first declared translation.
    /// </summary>
    public LocalizedTerm ResolveFor(LanguageTag requested, LanguageDictionaryService? dictionary = null) =>
        ResolveWithLanguage(requested, dictionary).Form;

    internal (LocalizedTerm Form, LanguageTag ResolvedLanguage) ResolveWithLanguage(
        LanguageTag requested,
        LanguageDictionaryService? dictionary = null)
    {
        LanguageDictionaryService service = dictionary ?? LanguageDictionaryService.Default;
        foreach (LanguageTag tag in service.ResolveFallbackChain(requested))
        {
            if (_translations.TryGetValue(tag, out LocalizedTerm? hit))
            {
                return (hit, tag);
            }
        }

        if (_translations.TryGetValue(LanguageTag.English, out LocalizedTerm? english))
        {
            return (english, LanguageTag.English);
        }

        foreach ((LanguageTag tag, LocalizedTerm fallback) in _translations)
        {
            return (fallback, tag);
        }

        throw new InvalidOperationException("TermForm contains no translations.");
    }

    /// <inheritdoc />
    public bool Equals(TermForm? other)
    {
        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (other is null || _translations.Count != other._translations.Count)
        {
            return false;
        }

        foreach ((LanguageTag tag, LocalizedTerm term) in _translations)
        {
            if (!other._translations.TryGetValue(tag, out LocalizedTerm? otherTerm) || term != otherTerm)
            {
                return false;
            }
        }

        return true;
    }

    /// <inheritdoc />
    public override int GetHashCode()
    {
        int hash = _translations.Count;
        foreach ((LanguageTag tag, LocalizedTerm term) in _translations)
        {
            hash ^= HashCode.Combine(tag, term);
        }

        return hash;
    }
}
