using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Configuration;

/// <summary>
/// One layer's numeric interval for a setting: optional inclusive
/// <see cref="Min"/>/<see cref="Max"/> plus an optional catalog
/// <see cref="Default"/>. A bound with both ends present must satisfy
/// <c>Min &lt;= Max</c> — violation is a wiring defect and throws at
/// construction, never silently clamped.
/// </summary>
public sealed record NumericBound
{
    /// <summary>Creates a validated <see cref="NumericBound"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><c>Min &gt; Max</c>.</exception>
    public NumericBound(int? min, int? max, int? defaultValue = null)
    {
        if (min.HasValue && max.HasValue && min.Value > max.Value)
        {
            throw new ArgumentOutOfRangeException(nameof(min), min, "NumericBound Min must be <= Max.");
        }

        Min = min;
        Max = max;
        Default = defaultValue;
    }

    /// <summary>Inclusive lower bound, when the layer declares one.</summary>
    public int? Min { get; }

    /// <summary>Inclusive upper bound, when the layer declares one.</summary>
    public int? Max { get; }

    /// <summary>Catalog-declared default for the setting, when known.</summary>
    public int? Default { get; }

    /// <summary>Unbounded bound — imposes no constraint.</summary>
    public static NumericBound Unbounded { get; } = new(null, null);

    /// <summary>Fixed bound — clamps the effective value to exactly <paramref name="value"/>.</summary>
    public static NumericBound Fixed(int value) => new(value, value);
}
