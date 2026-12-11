using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Languages;

/// <summary>
/// Open/Closed language pack contract supplying orthographic folding rules,
/// domain vocabularies, currency tokens, and localized UI/schema labels for a <see cref="LanguageTag"/>.
/// </summary>
public interface ILanguagePack
{
    /// <summary>BCP-47 tag identifying this pack in the language fallback tree.</summary>
    public LanguageTag Tag { get; }

    /// <summary>Optional explicit parent override when fallback differs from <see cref="LanguageTag.Parent"/>.</summary>
    public LanguageTag? ParentOverride { get; }

    // boundary: char is the Unicode code point — the linguistic domain primitive; no Char brand exists.
    /// <summary>Language-specific orthographic character replacements applied during normalization.</summary>
    public IReadOnlyDictionary<char, PlainString> CharacterReplacements { get; }

    // boundary: char is the Unicode code point — the linguistic domain primitive; no Char brand exists.
    /// <summary>Language-specific characters removed during normalization (for example Arabic tatweel).</summary>
    public IReadOnlySet<char> StripCharacters { get; }

    /// <summary>Categorized domain vocabularies matched by <see cref="LanguageDictionaryService"/>.</summary>
    public IReadOnlyDictionary<VocabularyCategory, IReadOnlyList<NonEmptyString>> Vocabularies { get; }

    /// <summary>Currency symbols, abbreviations, and localized names mapped to <see cref="CurrencyIso"/>.</summary>
    public IReadOnlyDictionary<NonEmptyString, CurrencyIso> CurrencyTokens { get; }

    /// <summary>Localized display labels keyed by <see cref="LabelKey"/>.</summary>
    public IReadOnlyDictionary<LabelKey, NonEmptyString> Labels { get; }

    /// <summary>Lexical phrases or standalone words representing exact proposal counts.</summary>
    public IReadOnlyDictionary<NonEmptyString, LexicalNumericRule> ProposalWordCounts { get; }

    /// <summary>Lexical phrases or standalone words representing exact duration day counts.</summary>
    public IReadOnlyDictionary<NonEmptyString, LexicalNumericRule> DurationWordDays { get; }

    /// <summary>Unit tokens mapped to day-conversion scales when parsing numeric durations.</summary>
    public IReadOnlyDictionary<NonEmptyString, DurationUnitScale> DurationUnitScales { get; }
}
