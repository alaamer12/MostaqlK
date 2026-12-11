using MostaqlK.Core;
using MostaqlK.Models;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Database;

/// <summary>
/// Persists and queries project attachments/assets in the local SQLite store.
/// </summary>
public interface IAssetRepository
{
    public Task<Result<PlainBool>> InsertAsync(Asset asset, CancellationToken cancellationToken = default);

    public Task<Result<PlainBool>> InsertAsync(Asset asset, DbWriteContext? context, CancellationToken cancellationToken = default);

    public Task<Result<IReadOnlyList<Asset>>> GetByProjectIdAsync(InternalProjectId projectId, CancellationToken cancellationToken = default);
}
