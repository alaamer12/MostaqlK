using MostaqlK.Core.Conventions;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Platform;

/// <summary>
/// Single-origin <c>/bugfree</c> formatter for user-facing application version labels, ensuring
/// consistent <c>v</c>-prefixing, fallback handling, and <see cref="ChannelIdentity.Suffix"/> placement.
/// </summary>
public static class AppVersionDisplay
{
    /// <summary>
    /// Formats <paramref name="rawVersion"/> (or <paramref name="fallbackVersion"/> when blank) as a
    /// canonical display label prefixed with <c>'v'</c> and suffixed with <see cref="ChannelIdentity.Suffix"/>.
    /// </summary>
    /// <exception cref="ArgumentException">Thrown when <paramref name="fallbackVersion"/> is blank or contains only a <c>'v'</c> prefix.</exception>
    public static NonEmptyString Format(PlainString? rawVersion, NonEmptyString fallbackVersion)
    {
        NonEmptyString normalizedFallback = NormalizeVersionCore(fallbackVersion.AsPlain())
            ?? throw new ArgumentException("Fallback version must be non-blank.", nameof(fallbackVersion));

        NonEmptyString chosen = rawVersion is { } raw
            ? NormalizeVersionCore(raw) ?? normalizedFallback
            : normalizedFallback;

        return NonEmptyString.From(PlainString.From($"v{chosen.Value}{ChannelIdentity.Suffix}"));
    }

    private static NonEmptyString? NormalizeVersionCore(PlainString raw)
    {
        NonEmptyString? trimmed = Presence.NullIfBlank(raw);
        if (trimmed is null)
        {
            return null;
        }

        string text = trimmed.Value.Value;
        if (text.StartsWith('v') || text.StartsWith('V'))
        {
            return Presence.NullIfBlank(PlainString.From(text[1..]));
        }

        return trimmed;
    }
}
