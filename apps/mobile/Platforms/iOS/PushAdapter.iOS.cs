using MostaqlK.Core;
using MostaqlK.Core.FlowControl;
using MostaqlK.Services.Background;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using UserNotifications;

namespace MostaqlK.Platforms.iOS;

/// <summary>
/// Sealed iOS APNs push-adapter seam (<c>FLW-W05</c>) implementing <see cref="IPushRegistrationService"/>.
/// Vendor push SDK imports (when provisioned) are strictly confined to this file.
/// Tokens are wrapped in redacted <see cref="DevicePushToken"/> and revocation clears delivered
/// notifications, resets the app badge to <c>0</c>, and enqueues durable revocation in
/// <see cref="MobileOfflineOutboxStore"/>.
/// </summary>
public sealed class PushAdapter : IPushRegistrationService
{
    private static readonly NonEmptyString RevokeOperationKind = NonEmptyString.From(PlainString.From("revoke_push_token"));

    private readonly MobileOfflineOutboxStore _outboxStore;
    private readonly TimeProvider _clock;
    private readonly Lock _gate = new();

    private PushRegistrationState _state = PushRegistrationState.Unregistered;
    private DevicePushToken? _currentToken;

    /// <summary>Creates a new iOS <see cref="PushAdapter"/>.</summary>
    public PushAdapter(MobileOfflineOutboxStore outboxStore, TimeProvider? clock = null)
    {
        _outboxStore = outboxStore;
        _clock = clock ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public PushRegistrationState State
    {
        get { lock (_gate) { return _state; } }
    }

    /// <inheritdoc />
    public DevicePushToken? CurrentToken
    {
        get { lock (_gate) { return _currentToken; } }
    }

    /// <inheritdoc />
    public Task<Result<DevicePushToken>> RegisterAsync(CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (_currentToken is { } existing && _state is PushRegistrationState.ActiveBound or PushRegistrationState.RegisteredLocal)
            {
                return Task.FromResult(Result<DevicePushToken>.Ok(existing));
            }
        }

        // APNs .p8 JWT provisioning is gated by rel.mobile.cloud_push_mode.enabled (default false).
        // Until credentials are provisioned, report honest FLW-010 instead of inventing fake tokens.
        return Task.FromResult(Result<DevicePushToken>.Err(FlowControlErrors.CloudPushUnavailable()));
    }

    /// <inheritdoc />
    public Task<Result<PlainBool>> HandleTokenRotatedAsync(DevicePushToken newToken, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            _currentToken = newToken;
            _state = PushRegistrationState.RegisteredLocal;
        }

        InteractionLogger.Mark(PlainString.From("PushAdapter.iOS.TokenRotated"), PlainString.From("A"), new
        {
            token = newToken.ToString(),
        });

        return Task.FromResult(Result<PlainBool>.Ok(PlainBool.True));
    }

    /// <inheritdoc />
    public async Task<Result<PlainBool>> RevokeOnLogoutAsync(CancellationToken cancellationToken = default)
    {
        DevicePushToken? previousToken;
        lock (_gate)
        {
            previousToken = _currentToken;
            _state = PushRegistrationState.Revoking;
        }

        if (previousToken is not null)
        {
            var idempotencyKey = NonEmptyString.From(PlainString.From(
                $"revoke-ios-{_clock.GetUtcNow().ToUnixTimeMilliseconds()}"));
            _ = await _outboxStore.EnqueueAsync(
                idempotencyKey,
                RevokeOperationKind,
                PlainString.From("{\"platform\":\"ios\"}"),
                cancellationToken).ConfigureAwait(false);
        }

        try
        {
            UNUserNotificationCenter.Current.RemoveAllDeliveredNotifications();
            await IosNotificationSender.ResetBadgeCountAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            InteractionLogger.Fault(PlainString.From("PushAdapter.iOS.PurgeDelivered"), ex);
        }

        lock (_gate)
        {
            _currentToken = null;
            _state = PushRegistrationState.Unregistered;
        }

        return Result<PlainBool>.Ok(PlainBool.True);
    }
}
