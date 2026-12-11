using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Formatting;

/// <summary>
/// Authoritative single ground for Arabic client name formatting, "ال" definite article stripping,
/// and avatar initials extraction.
/// </summary>
public static class ArabicNameFormatter
{
    private const string DefiniteArticle = "ال";
    private static readonly NonEmptyString DefaultFallback = NonEmptyString.From(PlainString.From("؟"));

    /// <summary>
    /// Strips the Arabic definite article ("ال") from the beginning of a word if the word contains
    /// letters beyond the article itself (e.g., "العتيبي" -> "عتيبي", "المطيري" -> "مطيري", "ال" -> "ال").
    /// </summary>
    public static PlainString StripArticle(PlainString word)
    {
        if (word.IsNullOrWhiteSpace)
        {
            return PlainString.Empty;
        }

        string trimmed = word.Value.Trim();
        return PlainString.From(
            trimmed.Length > DefiniteArticle.Length && trimmed.StartsWith(DefiniteArticle, StringComparison.Ordinal)
                ? trimmed[DefiniteArticle.Length..]
                : trimmed);
    }

    /// <summary>
    /// Returns the initial letter of a single name word, skipping the Arabic definite article "ال"
    /// when another letter follows it (e.g. "العتيبي" -> "ع", "أحمد" -> "أ").
    /// </summary>
    public static PlainString GetFirstLetter(PlainString word)
    {
        if (word.IsNullOrWhiteSpace)
        {
            return PlainString.Empty;
        }

        PlainString stripped = StripArticle(word);
        return PlainString.From(stripped.Length > 0 ? stripped.Value[..1] : word.Value.Trim()[..1]);
    }

    /// <summary>
    /// Extracts avatar initials for a client name:
    /// - Multi-word name: first letter of first word + first letter of last word (skipping "ال"), e.g. "أحمد العتيبي" -> "أع", "سارة المطيري" -> "سم".
    /// - Single-word name: first 2 letters if length >= 2 (e.g. "عميل" -> "عم"), otherwise the word itself.
    /// - Null/empty/whitespace: returns <paramref name="fallback"/> ("؟").
    /// </summary>
    public static NonEmptyString GetInitials(PlainString? name, NonEmptyString? fallback = null)
    {
        NonEmptyString effectiveFallback = fallback ?? DefaultFallback;
        if (name is not { } rawName || rawName.IsNullOrWhiteSpace)
        {
            return effectiveFallback;
        }

        string[] parts = rawName.Value.Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return effectiveFallback;
        }

        if (parts.Length > 1)
        {
            PlainString first = GetFirstLetter(PlainString.From(parts[0]));
            PlainString last = GetFirstLetter(PlainString.From(parts[^1]));
            string combined = string.Concat(first.Value, last.Value);
            return NonEmptyString.TryFrom(PlainString.From(combined), out NonEmptyString multi)
                ? multi
                : effectiveFallback;
        }

        string single = parts[0].Trim();
        string result = single.Length >= 2 ? single[..2] : single;
        return NonEmptyString.TryFrom(PlainString.From(result), out NonEmptyString singleResult)
            ? singleResult
            : effectiveFallback;
    }
}
