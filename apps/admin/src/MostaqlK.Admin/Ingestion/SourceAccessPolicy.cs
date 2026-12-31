using System.Collections.Concurrent;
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
    private readonly ConcurrentDictionary<SourceId, AuthMode> _lastPersistedMode = new();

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
        if (!_lastPersistedMode.TryGetValue(source, out var previous) || previous != authMode)
        {
            await store.UpdateSourceAuthModeAsync(source, authMode, cancellationToken);
            _lastPersistedMode[source] = authMode;
            logger.LogInformation(
                "Admin ingestion source {Source} entered {AuthMode} mode; cookie values are never logged.",
                source.ToString(),
                authMode.ToWire().Value);
        }

        return Result<AuthMode>.Ok(authMode);
    }
}

public sealed class IngestionWorkSignal(TimeProvider? clock = null)
{
    private static readonly PositiveInt DefaultPulseCount = PositiveInt.From(PlainInt.From(1));

    private readonly SemaphoreSlim _signal = new(0, 128);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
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

    /// <summary>
    /// Waits for a pulse or until <paramref name="timeout"/> elapses (preventing indefinite
    /// worker sleep under hard pressure, backoff expiry, or future <c>due_at_utc</c> rows).
    /// </summary>
    public async Task<PlainBool> WaitAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        if (timeout <= TimeSpan.Zero)
        {
            return PlainBool.From(_signal.Wait(0));
        }

        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var waitTask = _signal.WaitAsync(linkedCts.Token);
        var delayTask = Task.Delay(timeout, _clock, linkedCts.Token);
        try
        {
            var winner = await Task.WhenAny(waitTask, delayTask).ConfigureAwait(false);
            return PlainBool.From(winner == waitTask);
        }
        finally
        {
            await linkedCts.CancelAsync().ConfigureAwait(false);
            try
            {
                await Task.WhenAll(waitTask, delayTask).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected when the losing waiter or caller cancels.
            }
        }
    }

    public void StopAccepting() => _isAcceptingWork = false;
    public void StartAccepting() => _isAcceptingWork = true;
}
