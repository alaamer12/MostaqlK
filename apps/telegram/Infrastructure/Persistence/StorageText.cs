using MostaqlK.Telegram.Core;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Telegram.Infrastructure.Persistence;

/// <summary>
/// Single-origin text hygiene for SQLite-bound values — delegates to
/// <see cref="Utf16Text.Sanitize"/> so storage and display share one rule.
/// </summary>
internal static class StorageText
{
    /// <summary>Returns <paramref name="value"/> with unpaired surrogates replaced by U+FFFD; null stays null.</summary>
    public static string? Sanitize(string? value) =>
        value is null ? null : Utf16Text.Sanitize(PlainString.From(value))?.Value;
}
