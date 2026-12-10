using System.Collections.Frozen;
using MostaqlK.Core.Conventions;
using MostaqlK.Types.Brands;

namespace MostaqlK.Core.Languages;

/// <summary>
/// Immutable <see cref="ILanguagePack"/> implementation snapshotting all dictionaries and sets
/// at construction time so packs remain safe for concurrent lock-free reads.
/// </summary>
public sealed class LanguagePack : ILanguagePack
{
    /// <summary>
    /// Initializes an immutable <see cref="LanguagePack"/> for <paramref name="tag"/>.
    /// </summary>
    public LanguagePack(
        LanguageTag tag,
        LanguageTag? parentOverride = null,
        IReadOnlyDictionary<char, string>? characterReplacements = null,
        IReadOnlySet<char>? stripCharacters = null,
        IReadOnlyDictionary<VocabularyCategory, IReadOnlyList<string>>? vocabularies = null,
        IReadOnlyDictionary<string, CurrencyIso>? currencyTokens = null,
        IReadOnlyDictionary<LabelKey, string>? labels = null,
        IReadOnlyDictionary<string, LexicalNumericRule>? proposalWordCounts = null,
        IReadOnlyDictionary<string, LexicalNumericRule>? durationWordDays = null,
        IReadOnlyDictionary<string, DurationUnitScale>? durationUnitScales = null)
    {
        if (Presence.IsBlank(tag.ToString()))
        {
            throw new ArgumentException("Language pack tag must be non-blank.", nameof(tag));
        }

        if (parentOverride is { } parent && Presence.IsBlank(parent.ToString()))
        {
            throw new ArgumentException("Parent override tag must be non-blank when specified.", nameof(parentOverride));
        }

        Tag = tag;
        ParentOverride = parentOverride;
        CharacterReplacements = characterReplacements is null
            ? FrozenDictionary<char, string>.Empty
            : characterReplacements.ToFrozenDictionary();
        StripCharacters = stripCharacters is null
            ? FrozenSet<char>.Empty
            : stripCharacters.ToFrozenSet();
        Vocabularies = vocabularies is null
            ? FrozenDictionary<VocabularyCategory, IReadOnlyList<string>>.Empty
            : vocabularies.ToFrozenDictionary(
                static kv => kv.Key,
                static kv => (IReadOnlyList<string>)kv.Value.ToArray());
        CurrencyTokens = currencyTokens is null
            ? FrozenDictionary<string, CurrencyIso>.Empty
            : currencyTokens.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
        Labels = labels is null
            ? FrozenDictionary<LabelKey, string>.Empty
            : labels.ToFrozenDictionary();
        ProposalWordCounts = proposalWordCounts is null
            ? FrozenDictionary<string, LexicalNumericRule>.Empty
            : proposalWordCounts.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
        DurationWordDays = durationWordDays is null
            ? FrozenDictionary<string, LexicalNumericRule>.Empty
            : durationWordDays.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
        DurationUnitScales = durationUnitScales is null
            ? FrozenDictionary<string, DurationUnitScale>.Empty
            : durationUnitScales.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    /// <inheritdoc />
    public LanguageTag Tag { get; }

    /// <inheritdoc />
    public LanguageTag? ParentOverride { get; }

    /// <inheritdoc />
    public IReadOnlyDictionary<char, string> CharacterReplacements { get; }

    /// <inheritdoc />
    public IReadOnlySet<char> StripCharacters { get; }

    /// <inheritdoc />
    public IReadOnlyDictionary<VocabularyCategory, IReadOnlyList<string>> Vocabularies { get; }

    /// <inheritdoc />
    public IReadOnlyDictionary<string, CurrencyIso> CurrencyTokens { get; }

    /// <inheritdoc />
    public IReadOnlyDictionary<LabelKey, string> Labels { get; }

    /// <inheritdoc />
    public IReadOnlyDictionary<string, LexicalNumericRule> ProposalWordCounts { get; }

    /// <inheritdoc />
    public IReadOnlyDictionary<string, LexicalNumericRule> DurationWordDays { get; }

    /// <inheritdoc />
    public IReadOnlyDictionary<string, DurationUnitScale> DurationUnitScales { get; }
}
