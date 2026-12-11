using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Conventions;

/// <summary>
/// Canonical string presence rules: blank (<see langword="null"/>, empty, or whitespace-only)
/// versus trimmed non-blank content.
/// </summary>
public static class Presence
{
    /// <summary>
    /// Returns <see cref="PlainBool.True"/> when <paramref name="value"/> is empty or consists solely of whitespace.
    /// </summary>
    public static PlainBool IsBlank(PlainString value) => PlainBool.From(value.IsNullOrWhiteSpace);

    /// <summary>
    /// Returns <see langword="null"/> when <paramref name="value"/> is blank, or the trimmed <see cref="NonEmptyString"/> otherwise.
    /// </summary>
    public static NonEmptyString? NullIfBlank(PlainString value) =>
        NonEmptyString.TryFrom(value.Trim(), out NonEmptyString parsed) ? parsed : null;
}
