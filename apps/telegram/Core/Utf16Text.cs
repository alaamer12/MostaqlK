using System.Text;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Telegram.Core;

/// <summary>
/// Single-origin UTF-16 hygiene: unpaired surrogates are invalid Unicode — SQLite's
/// UTF-8 binding silently rewrites them to U+FFFD and Telegram rejects the whole
/// message. Sanitizing once at each trust boundary (API ingress, SQLite write,
/// HTML escape) keeps stored data honest and outbound payloads deliverable.
/// </summary>
public static class Utf16Text
{
    /// <summary>Returns <paramref name="value"/> with unpaired surrogates replaced by U+FFFD; null stays null.</summary>
    public static PlainString? Sanitize(PlainString? value)
    {
        if (value is not { } raw)
        {
            return null;
        }

        var text = raw.Value;
        var needsFix = false;
        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsSurrogate(text[i])
                && !(char.IsHighSurrogate(text[i])
                    && i + 1 < text.Length
                    && char.IsLowSurrogate(text[i + 1])))
            {
                needsFix = true;
                break;
            }
        }

        if (!needsFix)
        {
            return raw;
        }

        var sb = new StringBuilder(text.Length);
        var j = 0;
        while (j < text.Length)
        {
            var c = text[j];
            if (char.IsHighSurrogate(c)
                && j + 1 < text.Length
                && char.IsLowSurrogate(text[j + 1]))
            {
                sb.Append(c).Append(text[j + 1]);
                j += 2;
            }
            else
            {
                sb.Append(char.IsSurrogate(c) ? '\uFFFD' : c);
                j++;
            }
        }

        return PlainString.From(sb.ToString());
    }
}
