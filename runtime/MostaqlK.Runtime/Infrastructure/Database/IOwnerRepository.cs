using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Models;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Database;

/// <summary>
/// Persists and queries project owners/clients in the local SQLite store.
/// Owner ids are site-local (some are username hashes), so every lookup carries its source.
/// </summary>
public interface IOwnerRepository
{
    public Task<Result<PlainBool>> UpsertAsync(Owner owner, CancellationToken cancellationToken = default);

    public Task<Result<PlainBool>> UpsertAsync(
        Owner owner,
        DbWriteContext? context,
        UtcTimestamp? observedAtUtc = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes only the owner rows of one source whose <em>site</em> id falls within
    /// <paramref name="minOwnerId"/>..<paramref name="maxOwnerId"/> (inclusive). Used by
    /// <c>DesignDataSeeder.PurgeSeededRowsAsync</c> to strip leftover seed owners.
    /// </summary>
    public Task<Result<NonNegativeInt>> DeleteByIdRangeAsync(SourceId source, OwnerId minOwnerId, OwnerId maxOwnerId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Fetches all owners for debugging/export.
    /// </summary>
    public Task<Result<IReadOnlyList<Owner>>> GetAllAsync(CancellationToken cancellationToken = default);

    /// <summary>One owner by composite identity (<paramref name="source"/> + <paramref name="ownerId"/>).</summary>
    public Task<Result<Owner?>> GetByIdAsync(SourceId source, OwnerId ownerId, CancellationToken cancellationToken = default);
}
