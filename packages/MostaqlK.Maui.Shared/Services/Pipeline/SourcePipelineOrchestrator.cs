using MostaqlK.Core.Authority;
using MostaqlK.Core.Configuration;
using MostaqlK.Core.Platform;
using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Services.Pipeline;

/// <summary>
/// Builds one <see cref="SourcePipeline"/> per registered source and owns their lifecycle
/// as a group. The UI-facing singletons consumers inject (<c>IPollService</c>,
/// <c>WorkerPool</c>, <c>DiscoveryQueue</c>, the limiter) are the <see cref="Active"/>
/// pipeline's instances, so settings writes and the running engine always address the
/// same objects.
/// </summary>
public sealed class SourcePipelineOrchestrator : IDisposable
{
    private readonly Dictionary<SourceId, SourcePipeline> _bySource = new();
    private readonly ISettingsRepository _settings;
    private readonly PlatformEnablement _enablement;
    private readonly EffectiveConfigResolver? _boundsResolver;
    private readonly List<IDisposable> _subscriptions = [];

    public SourcePipelineOrchestrator(
        SourcePipelineFactory factory,
        SourceRegistry registry,
        GlobalAppStatusService globalStatus,
        ISettingsRepository settings,
        PlatformEnablement enablement,
        IEnumerable<ISourceDiscovery> discoveries,
        IEnumerable<ISourceEnrichment> enrichments,
        IAuthorityBus? authorityBus = null,
        EffectiveConfigResolver? boundsResolver = null)
    {
        _settings = settings;
        _enablement = enablement;
        _boundsResolver = boundsResolver;

        var discoveryBySource = new Dictionary<SourceId, ISourceDiscovery>();
        foreach (var discovery in discoveries)
        {
            discoveryBySource[discovery.Source] = discovery;
        }

        var enrichmentBySource = new Dictionary<SourceId, ISourceEnrichment>();
        foreach (var enrichment in enrichments)
        {
            enrichmentBySource[enrichment.Source] = enrichment;
        }

        foreach (var descriptor in registry.All)
        {
            // A descriptor without its module's discovery+enrichment services cannot run a
            // pipeline; skip it rather than half-wire one (ghost feed/tile class of bug).
            if (discoveryBySource.TryGetValue(descriptor.Id, out var discovery)
                && enrichmentBySource.TryGetValue(descriptor.Id, out var enrichment))
            {
                _bySource[descriptor.Id] = factory.Create(descriptor, discovery, enrichment);
            }
        }

        if (!_bySource.TryGetValue(SourceId.LegacyDefaultSource, out var active))
        {
            throw new InvalidOperationException($"No pipeline could be built for the default source '{SourceId.LegacyDefaultSource}'.");
        }

        Active = active;
        globalStatus.Attach(_bySource.Values.Select(p => p.Status), SourceId.LegacyDefaultSource);

        if (authorityBus is not null)
        {
            _subscriptions.Add(authorityBus.Subscribe<SourceEnablementChanged>(OnSourceEnablementChanged));
            _subscriptions.Add(authorityBus.Subscribe<FlowPolicyChanged>(OnFlowPolicyChanged));
            _subscriptions.Add(authorityBus.Subscribe<MobileSyncModeChanged>(OnMobileSyncModeChanged));
        }
    }

    private void OnFlowPolicyChanged(AuthorityEnvelope<FlowPolicyChanged> envelope)
    {
        var signal = envelope.Signal;
        IEnumerable<SourcePipeline> targets = signal.Source is { } single
            ? (_bySource.TryGetValue(single, out var found) ? [found] : [])
            : _bySource.Values;

        foreach (var pipeline in targets)
        {
            if (signal.RequestedRpm is { } requestedRpm)
            {
                var safe = signal.SafeRequests
                    ?? PlainBool.From(_settings.GetGlobal(SettingsKeys.SafeRequests, true));
                var effectiveRpm = ResolveEffectiveRpm(pipeline, requestedRpm.Primitive.Value);
                pipeline.Limiter.Reconfigure(RateLimitRpm.From(PlainInt.From(Math.Max(1, effectiveRpm))), safe);
            }
            else if (signal.SafeRequests is { } safeOnly)
            {
                var storedRpm = _settings.Get(
                    pipeline.Source,
                    SettingsKeys.MaxRequestsPerMinute,
                    pipeline.Descriptor.DefaultRequestsPerMinute.Primitive.Value);
                var effectiveRpm = ResolveEffectiveRpm(pipeline, storedRpm);
                pipeline.Limiter.Reconfigure(RateLimitRpm.From(PlainInt.From(Math.Max(1, effectiveRpm))), safeOnly);
            }

            if (signal.RequestedConcurrency is { } requestedConcurrency)
            {
                var effectiveFetches = ResolveEffectiveConcurrency(pipeline, requestedConcurrency.Primitive.Value);
                pipeline.Pool.Reconfigure(PositiveInt.From(PlainInt.From(Math.Max(1, effectiveFetches))));
            }
        }
    }

    private void OnMobileSyncModeChanged(AuthorityEnvelope<MobileSyncModeChanged> envelope)
    {
        if (envelope.Signal.Next == MobileSyncMode.CloudPush)
        {
            // CloudPush delegates scraping to Admin: silence local scraping pipelines (0 RPM).
            foreach (var pipeline in _bySource.Values)
            {
                pipeline.Poll.SetPaused(PlainBool.True);
            }
        }
        else
        {
            var isPollingActive = _settings.GetGlobal(SettingsKeys.IsPollingActive, false);
            foreach (var pipeline in _bySource.Values)
            {
                pipeline.Poll.SetPaused(PlainBool.From(!isPollingActive));
            }
        }
    }

    private int ResolveEffectiveRpm(SourcePipeline pipeline, int requestedRpm)
    {
        var clampedInput = Math.Max(1, requestedRpm);
        if (_boundsResolver is null)
        {
            return pipeline.Descriptor.ClampRequestsPerMinute(RateLimitRpm.From(PlainInt.From(clampedInput))).Primitive.Value;
        }

        return _boundsResolver.Resolve(new ConfigResolutionRequest(
            SettingsKeys.MaxRequestsPerMinute,
            PlainInt.From(clampedInput),
            ResolveSurface(),
            ChannelIdentity.IsCanary ? ReleaseChannel.Canary : ReleaseChannel.Stable,
            MostaqlK.Core.Environment.EnvironmentContext.Mode,
            pipeline.Source,
            Entitlement: null,
            ConfigBoundDirection.LowerIsSafer)).Effective.Value;
    }

    private int ResolveEffectiveConcurrency(SourcePipeline pipeline, int requestedFetches)
    {
        var clampedInput = Math.Max(1, requestedFetches);
        if (_boundsResolver is null)
        {
            return clampedInput;
        }

        return _boundsResolver.Resolve(new ConfigResolutionRequest(
            SettingsKeys.MaxConcurrentDetailFetches,
            PlainInt.From(clampedInput),
            ResolveSurface(),
            ChannelIdentity.IsCanary ? ReleaseChannel.Canary : ReleaseChannel.Stable,
            MostaqlK.Core.Environment.EnvironmentContext.Mode,
            pipeline.Source,
            Entitlement: null,
            ConfigBoundDirection.LowerIsSafer)).Effective.Value;
    }

    private static MostaqlK.Types.Brands.FeatureSurface ResolveSurface() => CurrentPlatform.Current switch
    {
        AppPlatform.Android => MostaqlK.Types.Brands.FeatureSurface.MauiAndroid,
        AppPlatform.iOS => MostaqlK.Types.Brands.FeatureSurface.MauiIos,
        _ => MostaqlK.Types.Brands.FeatureSurface.MauiDesktop,
    };

    private void OnSourceEnablementChanged(AuthorityEnvelope<SourceEnablementChanged> envelope)
    {
        if (!_bySource.ContainsKey(envelope.Signal.Source))
        {
            return;
        }

        SetPlatformEnabled(envelope.Signal.Source, envelope.Signal.IsEnabled);
        MostaqlK.Services.Diagnostics.InteractionLogger.Mark(
            PlainString.From("SourcePipelineOrchestrator.AuthorityEnablement"),
            PlainString.From("A"),
            new
            {
                sequence = envelope.Sequence.Value,
                source = envelope.Signal.Source.ToString(),
                enabled = envelope.Signal.IsEnabled.Value,
            });
    }

    /// <summary>Disposes active authority bus subscriptions held by the orchestrator.</summary>
    public void Dispose()
    {
        foreach (var subscription in _subscriptions)
        {
            subscription.Dispose();
        }

        _subscriptions.Clear();
    }

    /// <summary>The pipeline whose telemetry the UI projection follows (single source today).</summary>
    public SourcePipeline Active { get; }

    public IReadOnlyList<SourcePipeline> All => _bySource.Values.ToList();

    public SourcePipeline For(SourceId source) => _bySource.TryGetValue(source, out var pipeline)
        ? pipeline
        : throw new KeyNotFoundException($"No pipeline registered for source '{source}'.");

    /// <summary>
    /// Starts every pipeline's poll + worker loops on the thread pool. Only the caller's
    /// cancellation token governs them (same token as before this refactor); the persisted
    /// interval/pause state seeds the loops exactly like <c>App.StartPipeline</c> used to.
    ///
    /// FIX (whole-window freeze while a fresh database was being filled): both loops must start
    /// via `Task.Run` with no captured UI SynchronizationContext - calling StartAsync directly
    /// made every parse and SQLite write resume on the dispatcher. UI-bound state still reaches
    /// the UI safely because the pipeline statuses marshal their own PropertyChanged.
    /// </summary>
    public void StartAll(CancellationToken pipelineToken)
    {
        var isPollingActive = _settings.GetGlobal(SettingsKeys.IsPollingActive, false);
        var forceDebugPolling = Environment.GetCommandLineArgs().Contains("--debug-via-json");

        foreach (var pipeline in All)
        {
            // The poll interval is a SYSTEM value since the System/Platform split: one number for
            // every platform, read through the flat container. The clamp is the descriptor's
            // (ISourceDescriptor.MinSafePollIntervalSeconds up to SourceCadence's ceiling), because a
            // user who wants mostaql.com checked every 15s must not be able to make nafezly.com answer
            // four requests a minute.
            pipeline.Poll.PollIntervalSeconds = pipeline.Descriptor.ClampPollInterval(
                PollIntervalSeconds.From(PlainInt.From(_settings.GetGlobal(SettingsKeys.PollIntervalSeconds, pipeline.Poll.PollIntervalSeconds.Primitive.Value))));

            // Persist the Start/Pause state: the app now "reserves the state it closed with".
            // Defaults to false (paused) on the very first run to satisfy the "first run not
            // activated" requirement.
            pipeline.Poll.SetPaused(PlainBool.From(!isPollingActive));

            // Seed the per-platform search query the same way the cadence and the switch are seeded:
            // what onboarding (or Settings) wrote into this platform's container must govern its very
            // first poll, without anyone opening Settings to push it live.
            pipeline.Poll.QueryParams = QueryString.From(PlainString.From(_settings.Get(pipeline.Source, SettingsKeys.QueryParams, string.Empty)));

            // Seed the platform switch the same way the cadence is seeded: a platform that was off
            // when the app closed must still be off after it reopens, without the settings page ever
            // having to be opened to say so. Logged because "why is this platform quiet?" is otherwise
            // indistinguishable from "this platform is slow" in the field.
            var platformEnabled = _enablement.IsEnabled(pipeline.Source);
            SetPlatformEnabled(pipeline.Source, platformEnabled);
            MostaqlK.Services.Diagnostics.InteractionLogger.Mark(PlainString.From("Pipeline.PlatformGate"), PlainString.From("A"), new
            {
                source = pipeline.Source.ToString(),
                enabled = platformEnabled.Value,
            });

            // If debug-via-json is requested, force-enable polling to ensure we have data to export.
            if (forceDebugPolling)
            {
                pipeline.Poll.SetPaused(PlainBool.False);
            }

            _ = Task.Run(() => pipeline.Poll.StartAsync(pipelineToken), pipelineToken);
            _ = Task.Run(() => pipeline.Pool.StartAsync(pipelineToken), pipelineToken);
        }
    }

    /// <summary>
    /// Applies one platform's switched-on/off state to its running pipeline, live and without a
    /// restart: the poll loop stops contacting the site (a forced "check now" included), the worker
    /// pool stops dequeuing enrichment (holding queued items rather than dropping them), and the
    /// status projection reports the reason. Navigation, stored data and the unread badge are
    /// deliberately untouched — see <see cref="PlatformEnablement"/>.
    /// </summary>
    public void SetPlatformEnabled(SourceId source, PlainBool enabled)
    {
        var pipeline = For(source);
        pipeline.Poll.PlatformEnabled = enabled;
        pipeline.Pool.SetPaused(PlainBool.From(!enabled.Value));
        pipeline.Status.IsPlatformDisabled = PlainBool.From(!enabled.Value);
    }
}
