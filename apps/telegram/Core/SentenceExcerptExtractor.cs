using System.Text;

namespace MostaqlK.Telegram.Core;

/// <summary>
/// Single-origin description excerpt extractor: returns the first
/// <paramref name="maxSentences"/> sentences preserving decimals ("3.5" never splits),
/// honoring Arabic '؟', '.', '!', and newlines as boundaries. Never returns partial
/// words; falls back to a hard character cap with ellipsis when no boundary exists.
/// </summary>
public static class SentenceExcerptExtractor
{
    /// <summary>Telegram card default: first 2 sentences, 400-char ceiling.</summary>
    public static string Extract(string? description, int maxSentences = 2, int maxChars = 400)
    {
        if (string.IsNullOrWhiteSpace(description))
        {
            return string.Empty;
        }

        var text = description.Trim();
        var sb = new StringBuilder();
        var sentences = 0;
        var i = 0;
        while (i < text.Length && sentences < maxSentences && sb.Length < maxChars)
        {
            var c = text[i];
            // Decimal guard: '.' between digits is not a boundary.
            if (c is '.' && i + 1 < text.Length && char.IsDigit(text[i + 1])
                && sb.Length > 0 && char.IsDigit(text[i - 1]))
            {
                sb.Append(c);
                i++;
                continue;
            }

            sb.Append(c);
            i++;
            if (c is '؟' or '!' or '\n' || (c == '.' && (i >= text.Length || char.IsWhiteSpace(text[i]) || text[i] is '؟' or '!')))
            {
                sentences++;
                // Consume the boundary run so the next sentence starts clean.
                while (i < text.Length && (char.IsWhiteSpace(text[i]) || text[i] is '؟' or '!'))
                {
                    i++;
                }
            }
        }

        var result = sb.ToString().TrimEnd();
        if (result.Length == 0)
        {
            result = text.Length <= maxChars ? text : text[..maxChars].TrimEnd() + "…";
        }
        else if (i < text.Length && sentences >= maxSentences)
        {
            result += "…";
        }

        return result;
    }
}
