using MostaqlK.Core;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Database;

/// <summary>
/// Key/value store for the handful of user-supplied secrets the app has to remember between
/// runs (currently only the Mostaql session cookie). Values are always written encrypted -
/// see <see cref="MostaqlK.Infrastructure.Security.SecretProtector"/>.
/// </summary>
public interface ISecretRepository
{
    /// <summary>Returns the decrypted value, or <c>null</c> when absent/undecryptable.</summary>
    public Task<Result<PlainString?>> GetAsync(SecretKey key, CancellationToken cancellationToken = default);

    /// <summary>Encrypts and upserts <paramref name="value"/> under <paramref name="key"/>.</summary>
    public Task<Result<PlainBool>> SetAsync(SecretKey key, NonEmptyString value, CancellationToken cancellationToken = default);

    /// <summary>Removes the stored secret, if any.</summary>
    public Task<Result<PlainBool>> DeleteAsync(SecretKey key, CancellationToken cancellationToken = default);

    /// <summary>When the secret was last written, for the settings screen's status line.</summary>
    public Task<Result<UtcTimestamp?>> GetUpdatedAtAsync(SecretKey key, CancellationToken cancellationToken = default);
}
