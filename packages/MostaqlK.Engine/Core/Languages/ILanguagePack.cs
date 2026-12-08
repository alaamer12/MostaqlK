using MostaqlK.Core.Types.Brands;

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

    /// <summary>Language-specific orthographic character replacements applied during normalization.</summary>
    public IReadOnlyDictionary<char, string> CharacterReplacements { get; }

    /// <summary>Language-specific characters removed during normalization (for example Arabic tatweel).</summary>
    public IReadOnlySet<char> StripCharacters { get; }

    /// <summary>Categorized domain vocabularies matched by <see cref="LanguageDictionaryService"/>.</summary>
    public IReadOnlyDictionary<VocabularyCategory, IReadOnlyList<string>> Vocabularies { get; }

    /// <summary>Currency symbols, abbreviations, and localized names mapped to <see cref="CurrencyIso"/>.</summary>
    public IReadOnlyDictionary<string, CurrencyIso> CurrencyTokens { get; }

    /// <summary>Localized display labels keyed by <see cref="LabelKey"/>.</summary>
    public IReadOnlyDictionary<LabelKey, string> Labels { get; }

    /// <summary>Lexical phrases or standalone words representing exact proposal counts.</summary>
    public IReadOnlyDictionary<string, LexicalNumericRule> ProposalWordCounts { get; }

    /// <summary>Lexical phrases or standalone words representing exact duration day counts.</summary>
    public IReadOnlyDictionary<string, LexicalNumericRule> DurationWordDays { get; }

    /// <summary>Unit tokens mapped to day-conversion scales when parsing numeric durations.</summary>
    public IReadOnlyDictionary<string, DurationUnitScale> DurationUnitScales { get; }
}
