using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Authority;

/// <summary>
/// Sequence-stamped, timestamped envelope wrapping an <see cref="IAuthoritySignal"/> instance
/// dispatched through <see cref="IAuthorityBus"/>.
/// </summary>
/// <param name="Sequence">Monotonic per-bus sequence number assigned at publication time.</param>
/// <param name="IssuedAtUtc">UTC instant at which the authoritative writer emitted the signal.</param>
/// <param name="Signal">Typed authority payload.</param>
/// <typeparam name="TSignal">Concrete signal payload implementing <see cref="IAuthoritySignal"/>.</typeparam>
public readonly record struct AuthorityEnvelope<TSignal>(
    NonNegativeLong Sequence,
    UtcTimestamp IssuedAtUtc,
    TSignal Signal)
    where TSignal : IAuthoritySignal;
