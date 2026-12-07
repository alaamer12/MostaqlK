using System.Diagnostics.CodeAnalysis;

namespace MostaqlK.Core.Conventions;

/// <summary>
/// Canonical string presence rules: blank (<see langword="null"/>, empty, or whitespace-only)
/// versus trimmed non-blank content.
/// </summary>
public static class Presence
{
    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="value"/> is <see langword="null"/>,
    /// empty, or consists solely of whitespace.
    /// </summary>
    public static bool IsBlank([NotNullWhen(false)] string? value) => string.IsNullOrWhiteSpace(value);

    /// <summary>
    /// Returns <see langword="null"/> when <paramref name="value"/> is blank, or the trimmed string otherwise.
    /// </summary>
    public static string? NullIfBlank(string? value) => IsBlank(value) ? null : value.Trim();
}
