using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Languages;

/// <summary>
/// Declarative lexical quantity rule mapping a normalized phrase or standalone word
/// within an <see cref="ILanguagePack"/> to an exact integer value.
/// </summary>
/// <param name="Value">Exact integer count or day count represented by the lexical phrase.</param>
/// <param name="WholeTextOnly">
/// When <see langword="true"/>, the rule matches only when the trimmed normalized input
/// equals the key exactly; otherwise substring matching applies.
/// </param>
public readonly record struct LexicalNumericRule(
    NonNegativeInt Value,
    PlainBool WholeTextOnly = default);
