using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Formatting;

/// <summary>
/// Authoritative single ground for string length truncation and ellipsis formatting.
/// </summary>
public static class TextTruncator
{
    /// <summary>Default ellipsis appended when truncating text.</summary>
    public static NonEmptyString DefaultEllipsis { get; } = NonEmptyString.From(PlainString.From("..."));

    /// <summary>
    /// Truncates <paramref name="text"/> so that the resulting string, including <paramref name="ellipsis"/>,
    /// does not exceed <paramref name="maxLength"/>.
    /// </summary>
    public static PlainString Truncate(PlainString? text, PositiveInt maxLength, PlainString? ellipsis = null)
    {
        if (text is not { } rawText || rawText.IsEmpty)
        {
            return PlainString.Empty;
        }

        string value = rawText.Value;
        int limit = maxLength.Value;
        if (value.Length <= limit)
        {
            return rawText;
        }

        string ellipsisText = (ellipsis ?? DefaultEllipsis.AsPlain()).Value;
        if (limit <= ellipsisText.Length)
        {
            return PlainString.From(value[..limit]);
        }

        int cutoff = limit - ellipsisText.Length;
        return PlainString.From(string.Concat(value.AsSpan(0, cutoff), ellipsisText));
    }

    /// <summary>
    /// Truncates <paramref name="text"/> at the nearest whitespace boundary before <paramref name="maxLength"/>
    /// where possible, appending <paramref name="ellipsis"/>.
    /// </summary>
    public static PlainString TruncateWords(PlainString? text, PositiveInt maxLength, PlainString? ellipsis = null)
    {
        if (text is not { } rawText || rawText.IsEmpty)
        {
            return PlainString.Empty;
        }

        string value = rawText.Value;
        int limit = maxLength.Value;
        if (value.Length <= limit)
        {
            return rawText;
        }

        string ellipsisText = (ellipsis ?? DefaultEllipsis.AsPlain()).Value;
        if (limit <= ellipsisText.Length)
        {
            return PlainString.From(value[..limit]);
        }

        int maxContentLength = limit - ellipsisText.Length;
        int lastSpace = value.LastIndexOfAny([' ', '\t', '\r', '\n'], maxContentLength);
        if (lastSpace > 0 && lastSpace >= maxContentLength / 2)
        {
            return PlainString.From(string.Concat(value.AsSpan(0, lastSpace).TrimEnd(), ellipsisText));
        }

        return PlainString.From(string.Concat(value.AsSpan(0, maxContentLength), ellipsisText));
    }
}
