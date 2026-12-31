using MostaqlK.Core;
using MostaqlK.Core.Authority;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Core.FlowControl;
using MostaqlK.Core.Sources;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Services.Background;

/// <summary>
/// Built-in <see cref="IMobileSyncTransportPlugin"/> for <see cref="MobileSyncMode.LocalStandalone"/>:
/// runs on-device scraping within OS background quotas via <see cref="IMobileBackgroundPollController"/>.
/// </summary>
public sealed class LocalScrapingSyncPlugin : IMobileSyncTransportPlugin
{
    private readonly IMobileBackgroundPollController _pollController;
    private readonly IServiceProvider _services;

    /// <summary>Creates the local scraping transport plugin.</summary>
    public LocalScrapingSyncPlugin(
        IMobileBackgroundPollController pollController,
        IServiceProvider services)
    {
        _pollController = pollController;
        _services = services;
    }

    /// <inheritdoc />
    public MobileSyncMode Mode => MobileSyncMode.LocalStandalone;

    /// <inheritdoc />
    public Task<Result<PlainBool>> StartAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(_pollController.EnsureSynced());

    /// <inheritdoc />
    public Task<Result<PlainBool>> StopAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(_pollController.Stop());

    /// <inheritdoc />
    public async Task<Result<PlainBool>> TriggerSyncAsync(CancellationToken cancellationToken = default)
    {
        await BoundedBackgroundCycle.RunAsync(_services, TimeSpan.FromSeconds(45), cancellationToken).ConfigureAwait(false);
        return Result<PlainBool>.Ok(PlainBool.True);
    }
}

/// <summary>
/// Built-in <see cref="IMobileSyncTransportPlugin"/> for <see cref="MobileSyncMode.CloudPush"/>:
/// 24/7 push delivery from Admin + Platform API delta sync using the sealed
/// <c>"CloudDeltaApi"</c> HTTP pipeline (<c>0 RPM</c> local scraping).
/// </summary>
public sealed class CloudPushSyncPlugin : IMobileSyncTransportPlugin
{
    /// <summary>Named <see cref="HttpClient"/> registered strictly with <c>AddMostaqlKInternalApiPipeline</c>.</summary>
    public const string DeltaHttpClientName = "CloudDeltaApi";

    private readonly IPushRegistrationService _pushRegistration;
    private readonly IMobileBackgroundPollController _pollController;
    private readonly MobileOfflineOutboxStore _outboxStore;

    /// <summary>Creates the cloud push transport plugin.</summary>
    public CloudPushSyncPlugin(
        IPushRegistrationService pushRegistration,
        IMobileBackgroundPollController pollController,
        MobileOfflineOutboxStore outboxStore)
    {
        _pushRegistration = pushRegistration;
        _pollController = pollController;
        _outboxStore = outboxStore;
    }

    /// <inheritdoc />
    public MobileSyncMode Mode => MobileSyncMode.CloudPush;

    /// <inheritdoc />
    public async Task<Result<PlainBool>> StartAsync(CancellationToken cancellationToken = default)
    {
        // CloudPush enforces 0 RPM local scraping: stop local OS polling immediately.
        _ = _pollController.Stop();
        await _outboxStore.EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);

        var registration = await _pushRegistration.RegisterAsync(cancellationToken).ConfigureAwait(false);
        if (!registration.IsOk.Value)
        {
            return Result<PlainBool>.Err(registration.Error);
        }

        return Result<PlainBool>.Ok(PlainBool.True);
    }

    /// <inheritdoc />
    public Task<Result<PlainBool>> StopAsync(CancellationToken cancellationToken = default) =>
        _pushRegistration.RevokeOnLogoutAsync(cancellationToken);

    /// <inheritdoc />
    public async Task<Result<PlainBool>> TriggerSyncAsync(CancellationToken cancellationToken = default)
    {
        await _outboxStore.EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
        return Result<PlainBool>.Ok(PlainBool.True);
    }
}

/// <summary>
/// Runtime coordinator managing orthogonal Mobile data-delivery modes
/// (<see cref="MobileSyncMode.LocalStandalone"/> vs. <see cref="MobileSyncMode.CloudPush"/>).
/// Publishes and reacts to <see cref="MobileSyncModeChanged"/> on <see cref="IAuthorityBus"/>.
/// Never silently falls back to battery-draining local scraping when cloud is unreachable.
/// </summary>
public sealed class MobileSyncModeCoordinator : IMobileSyncModeCoordinator, IDisposable
{
    private static readonly NonEmptyString CloudOfflineKey = NonEmptyString.From(PlainString.From("mobile.sync.cloud_offline"));

    private readonly ISettingsRepository _settings;
    private readonly IFlowControlFeatureFacade _flowFacade;
    private readonly IAuthorityBus _authorityBus;
    private readonly Dictionary<MobileSyncMode, IMobileSyncTransportPlugin> _plugins;
    private readonly TimeProvider _clock;
    private readonly IDisposable _modeSubscription;
    private readonly Lock _stateGate = new();

    private MobileSyncMode _activeMode;
    private PlainBool _isCloudUnreachable = PlainBool.False;
    private NonEmptyString? _statusMessageKey;

    /// <summary>Creates a new <see cref="MobileSyncModeCoordinator"/>.</summary>
    public MobileSyncModeCoordinator(
        ISettingsRepository settings,
        IFlowControlFeatureFacade flowFacade,
        IAuthorityBus authorityBus,
        IEnumerable<IMobileSyncTransportPlugin> plugins,
        TimeProvider? clock = null)
    {
        _settings = settings;
        _flowFacade = flowFacade;
        _authorityBus = authorityBus;
        _clock = clock ?? TimeProvider.System;
        _plugins = plugins.ToDictionary(static p => p.Mode);

        var raw = settings.GetGlobal(SettingsKeys.MobileSyncMode, string.Empty);
        var persisted = MobileSyncModeExtensions.ParseOrDefault(PlainString.From(raw));
        _activeMode = persisted == MobileSyncMode.CloudPush && !flowFacade.CanUseCloudPushMode.Value
            ? MobileSyncMode.LocalStandalone
            : persisted;

        _modeSubscription = _authorityBus.Subscribe<MobileSyncModeChanged>(OnSyncModeChanged);
    }

    /// <inheritdoc />
    public MobileSyncMode ActiveMode
    {
        get { lock (_stateGate) { return _activeMode; } }
    }

    /// <inheritdoc />
    public PlainBool IsCloudPushAvailable => _flowFacade.CanUseCloudPushMode;

    /// <inheritdoc />
    public PlainBool IsCloudUnreachable
    {
        get { lock (_stateGate) { return _isCloudUnreachable; } }
    }

    /// <inheritdoc />
    public NonEmptyString? StatusMessageKey
    {
        get { lock (_stateGate) { return _statusMessageKey; } }
    }

    /// <inheritdoc />
    [ErrorOutcome(ErrorOutcome.Handled, Label = "Sync mode switch failure surfaced as Result<PlainBool>.Err")]
    public async Task<Result<PlainBool>> SwitchModeAsync(MobileSyncMode nextMode, CancellationToken cancellationToken = default)
    {
        if (nextMode == MobileSyncMode.CloudPush && !_flowFacade.CanUseCloudPushMode.Value)
        {
            return Result<PlainBool>.Err(FlowControlErrors.CloudPushUnavailable());
        }

        MobileSyncMode previous;
        lock (_stateGate)
        {
            previous = _activeMode;
            if (previous == nextMode)
            {
                return Result<PlainBool>.Ok(PlainBool.True);
            }

            _activeMode = nextMode;
            _isCloudUnreachable = PlainBool.False;
            _statusMessageKey = null;
        }

        _settings.SetGlobal(SettingsKeys.MobileSyncMode, nextMode.ToWire().Value);

        if (_plugins.TryGetValue(previous, out var oldPlugin))
        {
            var stopResult = await oldPlugin.StopAsync(cancellationToken).ConfigureAwait(false);
            if (!stopResult.IsOk.Value)
            {
                InteractionLogger.Mark(PlainString.From("MobileSyncModeCoordinator.StopPrevious"), PlainString.From("B"), new { mode = previous.ToString(), error = stopResult.Error.Code.Value });
            }
        }

        if (_plugins.TryGetValue(nextMode, out var newPlugin))
        {
            var startResult = await newPlugin.StartAsync(cancellationToken).ConfigureAwait(false);
            if (!startResult.IsOk.Value && nextMode == MobileSyncMode.CloudPush)
            {
                ReportCloudReachability(PlainBool.False);
            }
        }

        _authorityBus.Publish(new MobileSyncModeChanged(
            previous,
            nextMode,
            UtcInstant.From(_clock.GetUtcNow())));

        return Result<PlainBool>.Ok(PlainBool.True);
    }

    /// <inheritdoc />
    public async Task<Result<PlainBool>> TriggerManualLocalScanAsync(CancellationToken cancellationToken = default)
    {
        // Explicit user-initiated temporary local scan: never flips ActiveMode silently.
        if (!_plugins.TryGetValue(MobileSyncMode.LocalStandalone, out var localPlugin))
        {
            return Result<PlainBool>.Ok(PlainBool.False);
        }

        return await localPlugin.TriggerSyncAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void ReportCloudReachability(PlainBool isReachable)
    {
        lock (_stateGate)
        {
            if (_activeMode != MobileSyncMode.CloudPush)
            {
                _isCloudUnreachable = PlainBool.False;
                _statusMessageKey = null;
                return;
            }

            _isCloudUnreachable = PlainBool.From(!isReachable.Value);
            _statusMessageKey = isReachable.Value ? null : CloudOfflineKey;
        }

        if (!isReachable.Value)
        {
            InteractionLogger.Mark(PlainString.From("MobileSyncModeCoordinator.CloudUnreachable"), PlainString.From("B"), new
            {
                code = FlowControlErrors.CloudPushUnavailable().Code.Value,
            });
        }
    }

    /// <inheritdoc />
    public void Dispose() => _modeSubscription.Dispose();

    private void OnSyncModeChanged(AuthorityEnvelope<MobileSyncModeChanged> envelope)
    {
        lock (_stateGate)
        {
            _activeMode = envelope.Signal.Next;
            if (_activeMode != MobileSyncMode.CloudPush)
            {
                _isCloudUnreachable = PlainBool.False;
                _statusMessageKey = null;
            }
        }
    }
}
