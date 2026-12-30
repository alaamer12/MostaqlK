using System.Text;
using MostaqlK.Types.Primitives;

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
    public static PlainString Escape(PlainString? value)
    {
        if (value is not { } raw || string.IsNullOrEmpty(raw.Value))
        {
            return PlainString.Empty;
        }

        // Lone surrogates are invalid Unicode — Telegram rejects the whole message.
        var sanitized = Utf16Text.Sanitize(raw)!.Value.Value;
        var sb = new StringBuilder(sanitized.Length + 16);
        foreach (var c in sanitized)
        {
            switch (c)
            {
                case '&': sb.Append("&amp;"); break;
                case '<': sb.Append("&lt;"); break;
                case '>': sb.Append("&gt;"); break;
                default: sb.Append(c); break;
            }
        }

        return PlainString.From(sb.ToString());
    }

    /// <summary>Wraps <paramref name="value"/> in BiDi isolates — applied to every
    /// mixed-direction field (title, budget, description excerpt).</summary>
    public static PlainString Isolate(PlainString? value) =>
        PlainString.From($"{Fsi}{Escape(value).Value}{Pdi}");
}
