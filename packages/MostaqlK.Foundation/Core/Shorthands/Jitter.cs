namespace MostaqlK.Core.Shorthands;

/// <summary>
/// Symmetric multiplicative jitter helper for polling and backoff intervals.
/// </summary>
public static class Jitter
{
    /// <summary>
    /// Applies symmetric random jitter in <c>[1 - jitterFraction, 1 + jitterFraction)</c>
    /// around <paramref name="baseValue"/>. Fails fast if <paramref name="jitterFraction"/>
    /// is negative or <see cref="double.NaN"/>.
    /// </summary>
    public static double Apply(double baseValue, double jitterFraction, Random? rng = null)
    {
        if (!(jitterFraction >= 0.0))
        {
            throw new ArgumentOutOfRangeException(
                nameof(jitterFraction),
                jitterFraction,
                "Jitter fraction must be non-negative.");
        }

        Random generator = rng ?? Random.Shared;
        return baseValue * (1.0 - jitterFraction + (generator.NextDouble() * (2.0 * jitterFraction)));
    }
}
