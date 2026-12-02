using MostaqlK.Core.Sources;
using MostaqlK.Services.Pipeline.DiffEngine;

namespace MostaqlK.Admin.Ingestion;

public sealed class AdminWorkKnownStateProvider(AdminIngestionStore store) : IKnownStateProvider
{
    public async Task<IReadOnlySet<SourceProjectId>> GetKnownProjectIdsAsync(
        IReadOnlyCollection<SourceProjectId> candidates,
        CancellationToken cancellationToken = default)
    {
        if (candidates.Count == 0)
        {
            return new HashSet<SourceProjectId>();
        }

        return await store.GetActiveWorkIdsAsync(candidates, cancellationToken);
    }
}
