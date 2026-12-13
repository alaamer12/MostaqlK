using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;

namespace MostaqlK.Services.Pipeline.DiffEngine;

public sealed class SqliteCommittedProvider : IKnownStateProvider
{
    private readonly IProjectRepository _projectRepository;

    public SqliteCommittedProvider(IProjectRepository projectRepository)
    {
        _projectRepository = projectRepository;
    }

    public async Task<IReadOnlySet<SourceProjectId>> GetKnownProjectIdsAsync(
        IReadOnlyCollection<SourceProjectId> candidates,
        CancellationToken cancellationToken = default)
    {
        var known = new HashSet<SourceProjectId>();
        foreach (var sourceGroup in candidates.GroupBy(project => project.Source))
        {
            var result = await _projectRepository.GetKnownProjectIdsAsync(
                sourceGroup.Key,
                sourceGroup.Select(project => project.ProjectId).ToArray(),
                cancellationToken).ConfigureAwait(false);
            if (result.IsError.Value)
            {
                throw new InvalidOperationException(result.Error.InternalMessage.Value, result.Error.Cause);
            }

            known.UnionWith(result.Value);
        }

        return known;
    }
}
