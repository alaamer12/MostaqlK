using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Services;
using MostaqlK.Services.Pipeline;

namespace MostaqlK.Admin.Ingestion;

public sealed class SourceAccessPolicy(
    SourceRegistry registry,
    ICookieStoreProvider cookies,
    SourceReadiness readiness,
    AdminIngestionStore store,
    ILogger<SourceAccessPolicy> logger)
{
    public async Task<Result<string>> PrepareAsync(
        SourceId source,
        bool requireFullEnrichment,
        CancellationToken cancellationToken)
    {
        try
        {
            await readiness.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Result<string>.Err(IngestionErrors.ReadinessFailed(ex));
        }

        var descriptor = registry.Get(source);
        var storeForSource = cookies.For(source);
        var hasCookie = storeForSource.HasCookie;
        if (requireFullEnrichment && descriptor.Capabilities.NeedsSessionForFullEnrichment && !hasCookie)
        {
            var error = IngestionErrors.SessionRequired(source);
            await store.UpdateSourceErrorAsync(source, error.Code, cancellationToken);
            return Result<string>.Err(error);
        }

        var authMode = hasCookie ? "authenticated" : "anonymous";
        await store.UpdateSourceAuthModeAsync(source, authMode, cancellationToken);
        logger.LogInformation(
            "Admin ingestion source {Source} entered {AuthMode} mode; cookie values are never logged.",
            source.Value,
            authMode);
        return Result<string>.Ok(authMode);
    }
}

public sealed class IngestionWorkSignal
{
    private readonly SemaphoreSlim _signal = new(0, 128);
    private volatile bool _isAcceptingWork = true;

    public bool IsAcceptingWork => _isAcceptingWork;

    public void Pulse(int count = 1)
    {
        if (!_isAcceptingWork)
        {
            return;
        }

        var pulses = Math.Clamp(count, 1, 128);
        for (var index = 0; index < pulses; index++)
        {
            try
            {
                _signal.Release();
            }
            catch (SemaphoreFullException)
            {
                break;
            }
        }
    }

    public Task WaitAsync(CancellationToken cancellationToken) => _signal.WaitAsync(cancellationToken);

    public void StopAccepting() => _isAcceptingWork = false;
    public void StartAccepting() => _isAcceptingWork = true;
}
