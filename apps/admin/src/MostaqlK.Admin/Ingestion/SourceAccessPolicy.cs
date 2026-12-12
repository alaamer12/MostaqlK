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
    public async Task<Result<AuthMode>> PrepareAsync(
        SourceId source,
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
            return Result<AuthMode>.Err(IngestionErrors.ReadinessFailed(ex));
        }

        registry.Get(source);
        var storeForSource = cookies.For(source);
        var hasCookie = storeForSource.HasCookie;
        // A stored session upgrades the fetch; its absence never blocks one.
        // Mostaql detail pages are public: budget, status, delivery days, owner
        // stats and skills all render without cookies (verified live). The
        // session cookie is required only for gated content — project
        // attachments resolve to a "/register?..." stub for anonymous visitors
        // (see MostaqlFetcher). Gating all enrichment on that optional
        // credential would strand every public field behind it, which is why
        // NeedsSessionForFullEnrichment means "full" (attachments included),
        // not "any".
        AuthMode authMode = hasCookie.Value ? AuthMode.Authenticated : AuthMode.Anonymous;
        await store.UpdateSourceAuthModeAsync(source, authMode, cancellationToken);
        logger.LogInformation(
            "Admin ingestion source {Source} entered {AuthMode} mode; cookie values are never logged.",
            source.ToString(),
            authMode.ToWire().Value);
        return Result<AuthMode>.Ok(authMode);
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
