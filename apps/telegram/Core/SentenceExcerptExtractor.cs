using System.Text;
using MostaqlK.Core.Formatting;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Telegram.Core;

/// <summary>
/// Single-origin description excerpt extractor: returns the first
/// <paramref name="maxSentences"/> sentences preserving decimals ("3.5" never splits),
/// honoring Arabic '؟', ASCII '?', '.', '!', and newlines as boundaries. Delegates
/// word/length capping to shared <see cref="TextTruncator.TruncateWords"/> with
/// surrogate-pair safety and trailing ellipsis.
/// </summary>
public static class SentenceExcerptExtractor
{
    private static readonly PositiveInt DefaultMaxSentences = PositiveInt.From(PlainInt.From(2));
    private static readonly PositiveInt DefaultMaxChars = PositiveInt.From(PlainInt.From(400));
    private static readonly PlainString Ellipsis = PlainString.From("…");

    /// <summary>Telegram card default: first 2 sentences, 400-char ceiling.</summary>
    public static PlainString Extract(
        PlainString? description,
        PositiveInt? maxSentences = null,
        PositiveInt? maxChars = null)
    {
        if (description is not { } raw || string.IsNullOrWhiteSpace(raw.Value))
        {
            return PlainString.Empty;
        }

        var sentenceLimit = (maxSentences ?? DefaultMaxSentences).Value;
        var charLimit = maxChars ?? DefaultMaxChars;
        var limit = charLimit.Value;

        // Lone surrogates are invalid Unicode — Telegram rejects them outright.
        var text = Utf16Text.Sanitize(PlainString.From(raw.Value.Trim()))!.Value.Value;
        var sb = new StringBuilder();
        var sentences = 0;
        var i = 0;
        var hitCharCap = false;

        while (i < text.Length && sentences < sentenceLimit)
        {
            if (sb.Length >= limit)
            {
                hitCharCap = true;
                break;
            }

            var c = text[i];
            // Decimal guard: '.' between digits is not a boundary.
            if (c is '.' && i + 1 < text.Length && char.IsDigit(text[i + 1])
                && sb.Length > 0 && char.IsDigit(text[i - 1]))
            {
                sb.Append(c);
                i++;
                continue;
            }

            // Keep UTF-16 surrogate pairs together when appending.
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                if (sb.Length + 2 > limit)
                {
                    hitCharCap = true;
                    break;
                }

                sb.Append(c).Append(text[i + 1]);
                i += 2;
                continue;
            }

            sb.Append(c);
            i++;

            if (IsSentenceTerminator(c)
                || (c == '.' && (i >= text.Length || char.IsWhiteSpace(text[i]) || IsSentenceTerminator(text[i]))))
            {
                sentences++;
                while (i < text.Length && (char.IsWhiteSpace(text[i]) || IsSentenceTerminator(text[i])))
                {
                    i++;
                }
            }
        }

        var candidate = sb.ToString().TrimEnd();
        if (candidate.Length == 0)
        {
            return TruncateWordAndSurrogateSafe(text, charLimit);
        }

        if (hitCharCap || (i < text.Length && sentences < sentenceLimit))
        {
            // Word-boundary + surrogate-safe cap via shared TextTruncator.
            return TruncateWordAndSurrogateSafe(text, charLimit);
        }

        if (i < text.Length && sentences >= sentenceLimit)
        {
            if (candidate.Length + Ellipsis.Value.Length > limit)
            {
                return TruncateWordAndSurrogateSafe(candidate, charLimit);
            }

            return PlainString.From(candidate + Ellipsis.Value);
        }

        return PlainString.From(candidate);
    }

    private static bool IsSentenceTerminator(char c) => c is '؟' or '?' or '!' or '\n';

    private static PlainString TruncateWordAndSurrogateSafe(string text, PositiveInt maxChars)
    {
        var limit = maxChars.Value;
        if (text.Length <= limit)
        {
            return PlainString.From(text);
        }

        // First apply shared word-boundary truncation with single-char ellipsis.
        var truncated = TextTruncator.TruncateWords(PlainString.From(text), maxChars, Ellipsis).Value;

        // Guard against splitting a UTF-16 surrogate pair right before the ellipsis.
        if (truncated.EndsWith(Ellipsis.Value, StringComparison.Ordinal))
        {
            var body = truncated[..^Ellipsis.Value.Length];
            if (body.Length > 0 && char.IsHighSurrogate(body[^1]))
            {
                body = body[..^1].TrimEnd();
            }

            return PlainString.From(body + Ellipsis.Value);
        }

        if (truncated.Length > 0 && char.IsHighSurrogate(truncated[^1]))
        {
            truncated = truncated[..^1];
        }

        return PlainString.From(truncated);
    }
}
