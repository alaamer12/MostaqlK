using MostaqlK.Services.Background;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Platforms.iOS;

/// <summary>
/// iOS <see cref="INotificationPermissionService"/>: delegates to
/// <see cref="IosNotificationSender.EnsureAuthorizationAsync"/>, which prompts the system
/// authorization dialog when status is undetermined and reports denials honestly.
/// </summary>
public sealed class IosNotificationPermissionService : INotificationPermissionService
{
    private readonly IosNotificationSender _sender;
    private PlainBool _lastKnown = PlainBool.False;

    public IosNotificationPermissionService(IosNotificationSender sender)
    {
        _sender = sender;
    }

    public PlainBool IsGranted => _lastKnown;

    public async Task<PlainBool> RequestAsync(CancellationToken cancellationToken = default)
    {
        var granted = await _sender.EnsureAuthorizationAsync(cancellationToken).ConfigureAwait(false);
        _lastKnown = PlainBool.From(granted);
        return _lastKnown;
    }
}
