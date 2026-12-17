using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Platform;

/// <summary>
/// Typed shorthand helpers over <see cref="ChannelIdentity"/> for selecting values, running channel-gated
/// callbacks, and formatting channel-suffixed identifiers without hardcoding channel suffix literals.
/// </summary>
public static class ChannelSelect
{
    /// <summary>Gets whether the active process channel is canary.</summary>
    public static PlainBool IsCanary => PlainBool.From(ChannelIdentity.IsCanary);

    /// <summary>Gets whether the active process channel is stable.</summary>
    public static PlainBool IsStable => PlainBool.From(!ChannelIdentity.IsCanary);

    /// <summary>Returns <paramref name="canary"/> when running on the canary channel, otherwise <paramref name="stable"/>.</summary>
    public static T For<T>(T stable, T canary) => ChannelIdentity.IsCanary ? canary : stable;

    /// <summary>Invokes <paramref name="action"/> only when running on the canary channel.</summary>
    public static void WhenCanary(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (ChannelIdentity.IsCanary)
        {
            action();
        }
    }

    /// <summary>Invokes <paramref name="action"/> only when running on the stable channel.</summary>
    public static void WhenStable(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (!ChannelIdentity.IsCanary)
        {
            action();
        }
    }

    /// <summary>
    /// Appends <see cref="ChannelIdentity.Suffix"/> (or its invariant-lowercase form when
    /// <paramref name="lowercase"/> is <see cref="PlainBool.True"/>) to <paramref name="baseId"/>.
    /// </summary>
    /// <exception cref="ArgumentException">Thrown when <paramref name="baseId"/> is uninitialized or blank.</exception>
    public static NonEmptyString WithSuffix(NonEmptyString baseId, PlainBool? lowercase = null)
    {
        if (string.IsNullOrWhiteSpace(baseId.Value))
        {
            throw new ArgumentException("Base identifier must be non-blank.", nameof(baseId));
        }

        string suffix = lowercase?.Value == true
            ? ChannelIdentity.Suffix.ToLowerInvariant()
            : ChannelIdentity.Suffix;

        return NonEmptyString.From(PlainString.From(baseId.Value + suffix));
    }
}
