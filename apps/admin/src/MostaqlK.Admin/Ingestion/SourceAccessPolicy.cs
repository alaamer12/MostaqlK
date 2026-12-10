using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Services;
using MostaqlK.Services.Pipeline;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Ingestion;

public sealed class SourceAccessPolicy(
    SourceRegistry registry,
    ICookieStoreProvider cookies,
    SourceReadiness readiness,
    AdminIngestionStore store,
    ILogger<SourceAccessPolicy> logger)
{
    private static readonly LowercaseString AuthenticatedMode = LowercaseString.FromNormalized(PlainString.From("authenticated"));
    private static readonly LowercaseString AnonymousMode = LowercaseString.FromNormalized(PlainString.From("anonymous"));

    public async Task<Result<LowercaseString>> PrepareAsync(
        SourceId source,
        PlainBool requireFullEnrichment,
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
            return Result<LowercaseString>.Err(IngestionErrors.ReadinessFailed(ex));
        }

        var descriptor = registry.Get(source);
        var storeForSource = cookies.For(source);
        var hasCookie = storeForSource.HasCookie;
        if (requireFullEnrichment.Value && descriptor.Capabilities.NeedsSessionForFullEnrichment && !hasCookie)
        {
            var error = IngestionErrors.SessionRequired(source);
            await store.UpdateSourceErrorAsync(source, error.Code, cancellationToken);
            return Result<LowercaseString>.Err(error);
        }

        LowercaseString authMode = hasCookie ? AuthenticatedMode : AnonymousMode;
        await store.UpdateSourceAuthModeAsync(source, authMode.Value, cancellationToken);
        logger.LogInformation(
            "Admin ingestion source {Source} entered {AuthMode} mode; cookie values are never logged.",
            source.ToString(),
            authMode.Value);
        return Result<LowercaseString>.Ok(authMode);
    }
}

public sealed class IngestionWorkSignal
{
    private static readonly PositiveInt DefaultPulseCount = PositiveInt.From(PlainInt.From(1));

    private readonly SemaphoreSlim _signal = new(0, 128);
    private volatile bool _isAcceptingWork = true;

    public PlainBool IsAcceptingWork => PlainBool.From(_isAcceptingWork);

    public void Pulse() => Pulse(DefaultPulseCount);

    public void Pulse(PositiveInt count)
    {
        if (!_isAcceptingWork)
        {
            return;
        }

        var pulses = Math.Clamp(count.Value, 1, 128);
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
