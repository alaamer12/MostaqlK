using MostaqlK.Core;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.TestSupport.Fakes;

/// <summary>
/// In-memory <see cref="ISecretRepository"/> for tests. Values round-trip through
/// <see cref="Values"/> keyed by the secret key's plain text; deletion can be failed
/// via <see cref="DeleteError"/> (returns the error) or <see cref="DeleteResult"/>
/// (returns <c>Ok(false)</c> without removing).
/// </summary>
public sealed class InMemorySecretRepository : ISecretRepository
{
    /// <summary>Stored secrets keyed by <see cref="SecretKey"/> text.</summary>
    public Dictionary<PlainString, PlainString> Values { get; } = new();

    /// <summary>When set, <see cref="ISecretRepository.DeleteAsync"/> returns this error.</summary>
    public DomainError? DeleteError { get; set; }

    /// <summary>When <see cref="PlainBool.False"/>, <see cref="ISecretRepository.DeleteAsync"/>
    /// reports an unconfirmed delete without removing the value.</summary>
    public PlainBool DeleteResult { get; set; } = PlainBool.True;

    public Task<Result<PlainString?>> GetAsync(SecretKey key, CancellationToken cancellationToken = default) =>
        Task.FromResult(Result<PlainString?>.Ok(
            Values.TryGetValue(PlainString.From(key.ToString()), out var value) ? value : null));

    public Task<Result<PlainBool>> SetAsync(SecretKey key, NonEmptyString value, CancellationToken cancellationToken = default)
    {
        Values[PlainString.From(key.ToString())] = value.AsPlain();
        return Task.FromResult(Result<PlainBool>.Ok(PlainBool.True));
    }

    public Task<Result<PlainBool>> DeleteAsync(SecretKey key, CancellationToken cancellationToken = default)
    {
        if (DeleteError is not null)
        {
            return Task.FromResult(Result<PlainBool>.Err(DeleteError));
        }

        if (!DeleteResult.Value)
        {
            return Task.FromResult(Result<PlainBool>.Ok(PlainBool.False));
        }

        Values.Remove(PlainString.From(key.ToString()));
        return Task.FromResult(Result<PlainBool>.Ok(PlainBool.True));
    }

    public Task<Result<UtcTimestamp?>> GetUpdatedAtAsync(SecretKey key, CancellationToken cancellationToken = default) =>
        Task.FromResult(Result<UtcTimestamp?>.Ok(
            Values.ContainsKey(PlainString.From(key.ToString())) ? UtcTimestamp.Now() : null));
}
