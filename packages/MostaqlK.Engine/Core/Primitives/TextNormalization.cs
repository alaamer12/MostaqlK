using MostaqlK.Core.Conventions;

namespace MostaqlK.Core.Primitives;

/// <summary>
/// Canonical identifier and key text normalization.
/// </summary>
public static class TextNormalization
{
    /// <summary>
    /// Converts <paramref name="value"/> to its canonical trimmed lowercase key form,
    /// or <see cref="string.Empty"/> when blank.
    /// </summary>
    public static string CanonicalKey(string? value) =>
        Presence.IsBlank(value) ? string.Empty : value.Trim().ToLowerInvariant();
}
