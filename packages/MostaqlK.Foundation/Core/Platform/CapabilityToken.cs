using System.Diagnostics.CodeAnalysis;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Platform;

/// <summary>
/// Explicit availability wrapper for a platform-asymmetric capability of type <typeparamref name="TFeature"/>,
/// carrying either the resolved feature instance or a non-blank reason explaining why it is unsupported.
/// </summary>
/// <typeparam name="TFeature">The capability abstraction type.</typeparam>
public sealed class CapabilityToken<TFeature>
    where TFeature : class
{
    private readonly TFeature? _feature;

    private CapabilityToken(TFeature feature)
    {
        _feature = feature;
        UnsupportedReason = null;
    }

    private CapabilityToken(NonEmptyString reason)
    {
        _feature = null;
        UnsupportedReason = reason;
    }

    /// <summary>Gets whether the capability is available on the current platform.</summary>
    public PlainBool IsSupported => PlainBool.From(_feature is not null);

    /// <summary>Gets the non-blank reason why the capability is unavailable, or <see langword="null"/> when supported.</summary>
    public NonEmptyString? UnsupportedReason { get; }

    /// <summary>Creates a supported <see cref="CapabilityToken{TFeature}"/> wrapping <paramref name="feature"/>.</summary>
    public static CapabilityToken<TFeature> Available(TFeature feature)
    {
        ArgumentNullException.ThrowIfNull(feature);
        return new CapabilityToken<TFeature>(feature);
    }

    /// <summary>Creates an unsupported <see cref="CapabilityToken{TFeature}"/> carrying <paramref name="reason"/>.</summary>
    /// <exception cref="ArgumentException">Thrown when <paramref name="reason"/> is uninitialized or blank.</exception>
    public static CapabilityToken<TFeature> Unavailable(NonEmptyString reason)
    {
        if (string.IsNullOrWhiteSpace(reason.Value))
        {
            throw new ArgumentException("Unsupported reason must be non-blank.", nameof(reason));
        }

        return new CapabilityToken<TFeature>(reason);
    }

    /// <summary>Attempts to retrieve the underlying feature instance when supported.</summary>
    public bool TryGet([NotNullWhen(true)] out TFeature? feature)
    {
        feature = _feature;
        return feature is not null;
    }

    /// <summary>Invokes <paramref name="action"/> with the capability instance when supported.</summary>
    public void WhenSupported(Action<TFeature> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (_feature is not null)
        {
            action(_feature);
        }
    }

    /// <summary>Invokes <paramref name="action"/> asynchronously with the capability instance when supported.</summary>
    public Task WhenSupportedAsync(Func<TFeature, Task> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        return _feature is not null ? action(_feature) : Task.CompletedTask;
    }

    /// <summary>
    /// Invokes <paramref name="action"/> when supported, or <paramref name="fallback"/> when unsupported.
    /// </summary>
    public TResult ExecuteOrFallback<TResult>(Func<TFeature, TResult> action, Func<TResult> fallback)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(fallback);
        return _feature is not null ? action(_feature) : fallback();
    }

    /// <summary>
    /// Invokes <paramref name="action"/> asynchronously when supported, or <paramref name="fallback"/> when unsupported.
    /// </summary>
    public Task<TResult> ExecuteOrFallbackAsync<TResult>(Func<TFeature, Task<TResult>> action, Func<Task<TResult>> fallback)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(fallback);
        return _feature is not null ? action(_feature) : fallback();
    }

    /// <summary>
    /// Projects the capability instance using <paramref name="map"/> when supported, or returns <paramref name="defaultValue"/>.
    /// </summary>
    public TResult MapOrDefault<TResult>(Func<TFeature, TResult> map, TResult defaultValue)
    {
        ArgumentNullException.ThrowIfNull(map);
        return _feature is not null ? map(_feature) : defaultValue;
    }
}
