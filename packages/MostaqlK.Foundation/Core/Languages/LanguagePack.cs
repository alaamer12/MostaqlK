using System.Collections.Frozen;
using MostaqlK.Core.Conventions;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Languages;

/// <summary>
/// Case-insensitive ordinal comparer for <see cref="NonEmptyString"/> dictionary keys.
/// </summary>
internal sealed class NonEmptyStringOrdinalIgnoreCaseComparer : IEqualityComparer<NonEmptyString>
{
    public static NonEmptyStringOrdinalIgnoreCaseComparer Instance { get; } = new();

    // boundary: IEqualityComparer<NonEmptyString> interface-mandated signatures.
    public bool Equals(NonEmptyString x, NonEmptyString y) =>
        string.Equals(x.Value, y.Value, StringComparison.OrdinalIgnoreCase);

    // boundary: IEqualityComparer<NonEmptyString> interface-mandated signature.
    public int GetHashCode(NonEmptyString obj) =>
        StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Value ?? string.Empty);
}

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
        IReadOnlyDictionary<char, PlainString>? characterReplacements = null,
        IReadOnlySet<char>? stripCharacters = null,
        IReadOnlyDictionary<VocabularyCategory, IReadOnlyList<NonEmptyString>>? vocabularies = null,
        IReadOnlyDictionary<NonEmptyString, CurrencyIso>? currencyTokens = null,
        IReadOnlyDictionary<LabelKey, NonEmptyString>? labels = null,
        IReadOnlyDictionary<NonEmptyString, LexicalNumericRule>? proposalWordCounts = null,
        IReadOnlyDictionary<NonEmptyString, LexicalNumericRule>? durationWordDays = null,
        IReadOnlyDictionary<NonEmptyString, DurationUnitScale>? durationUnitScales = null)
    {
        if (Presence.IsBlank(tag.AsPlain()).Value)
        {
            throw new ArgumentException("Language pack tag must be non-blank.", nameof(tag));
        }

        if (parentOverride is { } parent && Presence.IsBlank(parent.AsPlain()).Value)
        {
            throw new ArgumentException("Parent override tag must be non-blank when specified.", nameof(parentOverride));
        }

        Tag = tag;
        ParentOverride = parentOverride;
        CharacterReplacements = characterReplacements is null
            ? FrozenDictionary<char, PlainString>.Empty
            : characterReplacements.ToFrozenDictionary();
        StripCharacters = stripCharacters is null
            ? FrozenSet<char>.Empty
            : stripCharacters.ToFrozenSet();
        Vocabularies = vocabularies is null
            ? FrozenDictionary<VocabularyCategory, IReadOnlyList<NonEmptyString>>.Empty
            : vocabularies.ToFrozenDictionary(
                static kv => kv.Key,
                static kv => (IReadOnlyList<NonEmptyString>)kv.Value.ToArray());
        CurrencyTokens = currencyTokens is null
            ? FrozenDictionary<NonEmptyString, CurrencyIso>.Empty
            : currencyTokens.ToFrozenDictionary(NonEmptyStringOrdinalIgnoreCaseComparer.Instance);
        Labels = labels is null
            ? FrozenDictionary<LabelKey, NonEmptyString>.Empty
            : labels.ToFrozenDictionary();
        ProposalWordCounts = proposalWordCounts is null
            ? FrozenDictionary<NonEmptyString, LexicalNumericRule>.Empty
            : proposalWordCounts.ToFrozenDictionary(NonEmptyStringOrdinalIgnoreCaseComparer.Instance);
        DurationWordDays = durationWordDays is null
            ? FrozenDictionary<NonEmptyString, LexicalNumericRule>.Empty
            : durationWordDays.ToFrozenDictionary(NonEmptyStringOrdinalIgnoreCaseComparer.Instance);
        DurationUnitScales = durationUnitScales is null
            ? FrozenDictionary<NonEmptyString, DurationUnitScale>.Empty
            : durationUnitScales.ToFrozenDictionary(NonEmptyStringOrdinalIgnoreCaseComparer.Instance);
    }

    /// <inheritdoc />
    public LanguageTag Tag { get; }

    /// <inheritdoc />
    public LanguageTag? ParentOverride { get; }

    // boundary: char is the Unicode code point — see ILanguagePack.CharacterReplacements/StripCharacters.
    /// <inheritdoc />
    public IReadOnlyDictionary<char, PlainString> CharacterReplacements { get; }

    // boundary: char is the Unicode code point — see ILanguagePack.CharacterReplacements/StripCharacters.
    /// <inheritdoc />
    public IReadOnlySet<char> StripCharacters { get; }

    /// <inheritdoc />
    public IReadOnlyDictionary<VocabularyCategory, IReadOnlyList<NonEmptyString>> Vocabularies { get; }

    /// <inheritdoc />
    public IReadOnlyDictionary<NonEmptyString, CurrencyIso> CurrencyTokens { get; }

    /// <inheritdoc />
    public IReadOnlyDictionary<LabelKey, NonEmptyString> Labels { get; }

    /// <inheritdoc />
    public IReadOnlyDictionary<NonEmptyString, LexicalNumericRule> ProposalWordCounts { get; }

    /// <inheritdoc />
    public IReadOnlyDictionary<NonEmptyString, LexicalNumericRule> DurationWordDays { get; }

    /// <inheritdoc />
    public IReadOnlyDictionary<NonEmptyString, DurationUnitScale> DurationUnitScales { get; }
}
