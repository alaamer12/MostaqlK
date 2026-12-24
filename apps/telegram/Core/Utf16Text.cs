using System.Text;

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
    public static string? Sanitize(string? value)
    {
        if (value is null)
        {
            return null;
        }

        var needsFix = false;
        for (var i = 0; i < value.Length; i++)
        {
            if (char.IsSurrogate(value[i])
                && !(char.IsHighSurrogate(value[i])
                    && i + 1 < value.Length
                    && char.IsLowSurrogate(value[i + 1])))
            {
                needsFix = true;
                break;
            }
        }

        if (!needsFix)
        {
            return value;
        }

        var sb = new StringBuilder(value.Length);
        var j = 0;
        while (j < value.Length)
        {
            var c = value[j];
            if (char.IsHighSurrogate(c)
                && j + 1 < value.Length
                && char.IsLowSurrogate(value[j + 1]))
            {
                sb.Append(c).Append(value[j + 1]);
                j += 2;
            }
            else
            {
                sb.Append(char.IsSurrogate(c) ? '\uFFFD' : c);
                j++;
            }
        }

        return sb.ToString();
    }
}
