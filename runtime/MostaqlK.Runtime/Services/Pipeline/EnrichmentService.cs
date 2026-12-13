using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Models;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Services.Pipeline;

/// <inheritdoc cref="IEnrichmentService"/>
public sealed class EnrichmentService : IEnrichmentService
{
    private readonly ISourceEnrichment _enrichment;
    private readonly TokenBucketRateLimiter _rateLimiter;
    private readonly AssetDownloadService _assetDownloadService;

    public PlainBool DownloadAssets { get; set; } = PlainBool.False;

    public EnrichmentService(ISourceEnrichment enrichment, TokenBucketRateLimiter rateLimiter, AssetDownloadService assetDownloadService)
    {
        _enrichment = enrichment;
        _rateLimiter = rateLimiter;
        _assetDownloadService = assetDownloadService;
    }

    public async Task<Result<ProjectDetails>> EnrichAsync(SourceProjectId projectId, CancellationToken cancellationToken = default)
    {
        await _rateLimiter.WaitForTokenAsync(cancellationToken).ConfigureAwait(false);
        var result = await _enrichment.EnrichAsync(projectId, cancellationToken).ConfigureAwait(false);

        if (result.IsOk.Value && DownloadAssets.Value)
        {
            var details = result.Value;
            foreach (var asset in details.Attachments)
            {
                // The project's own source selects which session/policy the download uses, so a
                // nafezly asset would use the nafezly jar — never this source's cookie.
                var resolution = await _assetDownloadService.ResolveAsync(projectId.Source, asset, _rateLimiter, cancellationToken).ConfigureAwait(false);
                // A downloaded file must be linked back onto the asset BEFORE the details upsert,
                // or the row persists local_path/size_bytes as NULL and the bytes on disk are
                // orphaned — no later stage can reconnect them.
                if (resolution.Status == AttachmentStatus.Downloaded && resolution.LocalPath is { } localPath)
                {
                    asset.LocalPath = localPath;
                    asset.SizeBytes = ByteSize.From(PlainLong.From(new FileInfo(localPath.Primitive.Value).Length));
                }
            }
        }

        return result;
    }
}
