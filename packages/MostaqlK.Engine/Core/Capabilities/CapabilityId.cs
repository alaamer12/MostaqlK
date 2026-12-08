using MostaqlK.Core.Conventions;
using MostaqlK.Core.Primitives;

namespace MostaqlK.Core.Capabilities;

/// <summary>
/// Canonical dot-delimited identifier for a platform capability at feature, micro, or column
/// granularity (e.g. <c>bidder_profiles</c>, <c>bidder_profiles.price_and_duration</c>).
/// </summary>
public readonly record struct CapabilityId
{
    /// <summary>The normalized canonical capability key. Never null when constructed via <see cref="From"/> or <see cref="TryFrom"/>.</summary>
    public string Value { get; }

    private CapabilityId(string value) => Value = value;

    /// <summary>
    /// Creates a <see cref="CapabilityId"/> from <paramref name="value"/> normalized via
    /// <see cref="TextNormalization.CanonicalKey"/>. Throws <see cref="ArgumentException"/> when blank.
    /// </summary>
    public static CapabilityId From(string value)
    {
        if (Presence.IsBlank(value))
        {
            throw new ArgumentException("Capability id must be non-empty.", nameof(value));
        }

        return new CapabilityId(TextNormalization.CanonicalKey(value));
    }

    /// <summary>
    /// Attempts to parse and normalize <paramref name="value"/> into a <see cref="CapabilityId"/>.
    /// Returns <see langword="false"/> when <paramref name="value"/> is blank.
    /// </summary>
    public static bool TryFrom(string? value, out CapabilityId id)
    {
        if (Presence.IsBlank(value))
        {
            id = default;
            return false;
        }

        id = new CapabilityId(TextNormalization.CanonicalKey(value));
        return true;
    }

    /// <summary>
    /// The immediate parent capability (everything before the last <c>'.'</c>), or <see langword="null"/>
    /// for root capabilities.
    /// </summary>
    public CapabilityId? Parent
    {
        get
        {
            if (Presence.IsBlank(Value))
            {
                return null;
            }

            int lastDot = Value.LastIndexOf('.');
            return lastDot > 0 ? new CapabilityId(Value[..lastDot]) : null;
        }
    }

    /// <summary>
    /// Returns <see langword="true"/> when this capability is a descendant of <paramref name="ancestor"/>
    /// (i.e. <c>Value</c> starts with <c>ancestor.Value + "."</c>).
    /// </summary>
    public bool IsChildOf(CapabilityId ancestor)
    {
        if (Presence.IsBlank(Value) || Presence.IsBlank(ancestor.Value))
        {
            return false;
        }

        return Value.StartsWith(ancestor.Value + ".", StringComparison.Ordinal);
    }

    /// <summary>Returns the canonical capability key or <see cref="string.Empty"/> for <c>default</c>.</summary>
    public override string ToString() => Value ?? string.Empty;
}
