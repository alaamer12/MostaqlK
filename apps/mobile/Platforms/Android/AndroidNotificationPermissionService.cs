using Android.Content;
using Android.Content.PM;
using MostaqlK.Services.Background;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Platforms.Android;

/// <summary>
/// Android <see cref="INotificationPermissionService"/>: POST_NOTIFICATIONS is a runtime
/// permission on API 33+; older versions grant implicitly. Requests go through MAUI's
/// <c>Permissions</c> API which surfaces the system dialog exactly once per install.
/// </summary>
public sealed class AndroidNotificationPermissionService : INotificationPermissionService
{
    public PlainBool IsGranted
    {
        get
        {
            if (!OperatingSystem.IsAndroidVersionAtLeast(33))
            {
                return PlainBool.True;
            }

            if (Platform.AppContext is not { } context)
            {
                return PlainBool.False;
            }

            return PlainBool.From(
                context.CheckSelfPermission(global::Android.Manifest.Permission.PostNotifications) == Permission.Granted);
        }
    }

    public async Task<PlainBool> RequestAsync(CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            return PlainBool.True;
        }

        var status = await Microsoft.Maui.ApplicationModel.MainThread.InvokeOnMainThreadAsync(() =>
            Microsoft.Maui.ApplicationModel.Permissions
                .RequestAsync<Microsoft.Maui.ApplicationModel.Permissions.PostNotifications>())
            .ConfigureAwait(false);
        return PlainBool.From(status == Microsoft.Maui.ApplicationModel.PermissionStatus.Granted);
    }
}
