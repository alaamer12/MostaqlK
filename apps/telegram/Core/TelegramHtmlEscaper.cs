using System.Text;

namespace MostaqlK.Telegram.Core;

/// <summary>
/// Single-origin HTML escaping for Telegram's HTML parse mode: &amp; &lt; &gt; only
/// (Telegram rejects quotes escaping). Also owns the Unicode BiDi isolate pair
/// (U+2068 FIRST STRONG ISOLATE … U+2069 POP DIRECTIONAL ISOLATE) wrapping mixed-direction
/// runs so LTR budgets inside RTL titles never visually corrupt the card.
/// </summary>
public static class TelegramHtmlEscaper
{
    public const char Fsi = '⁨'; // U+2068 FIRST STRONG ISOLATE
    public const char Pdi = '⁩'; // U+2069 POP DIRECTIONAL ISOLATE

    /// <summary>Escapes &amp;, &lt;, &gt; — the only entities Telegram's parser requires.</summary>
    public static string Escape(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        // Lone surrogates are invalid Unicode — Telegram rejects the whole message.
        value = Utf16Text.Sanitize(value)!;
        var sb = new StringBuilder(value.Length + 16);
        foreach (var c in value)
        {
            switch (c)
            {
                case '&': sb.Append("&amp;"); break;
                case '<': sb.Append("&lt;"); break;
                case '>': sb.Append("&gt;"); break;
                default: sb.Append(c); break;
            }
        }

        return sb.ToString();
    }

    /// <summary>Wraps <paramref name="value"/> in BiDi isolates — applied to every
    /// mixed-direction field (title, budget, description excerpt).</summary>
    public static string Isolate(string? value) => $"{Fsi}{Escape(value)}{Pdi}";
}
