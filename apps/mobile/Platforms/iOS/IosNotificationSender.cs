using System.Globalization;
using Foundation;
using UserNotifications;
using MostaqlK.Core;
using MostaqlK.Core.Formatting;
using MostaqlK.Infrastructure.Notifications;
using MostaqlK.Models;
using MostaqlK.Services;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Primitives;
using UIKit;

namespace MostaqlK.Platforms.iOS;

/// <summary>
/// iOS half of <see cref="INotificationSender"/>: delivers local notifications through
/// <see cref="UNUserNotificationCenter"/>. Authorization is requested lazily on first send
/// (alert + sound; the app never badges the icon, so badge authorization is not requested).
/// The activation payload rides in <c>UNNotificationContent.UserInfo[OsNotificationActivation.ArgsKey]</c>;
/// the tap is routed by the <see cref="UNUserNotificationCenterDelegate"/> installed in
/// <c>AppDelegate</c> into <see cref="OsNotificationActivation.HandleAsync"/>.
/// <para>
/// Delivery gating mirrors the Android sender with one iOS-specific substitution:
/// <see cref="AppLifecycleService.IsInBackground"/> is never set on iOS (the lifecycle wiring is
/// owned elsewhere), so foreground suppression uses <see cref="UIApplication.ApplicationState"/>
/// directly — the same "the user is already looking at the app" semantics — plus
/// <see cref="AppLifecycleService.IsReadyToNotify"/> for the startup-readiness window. The
/// delegate's <c>WillPresentNotification</c> additionally suppresses the banner if a notification
/// still arrives while the app is active.
/// </para>
/// </summary>
public sealed class IosNotificationSender : INotificationSender
{
    private const double ImmediateTriggerSeconds = 0.25;

    private readonly AppLifecycleService _appLifecycleService;
    private Task<bool>? _authorizationTask;
    private int _nextId = 1000;

    public IosNotificationSender(AppLifecycleService appLifecycleService)
    {
        _appLifecycleService = appLifecycleService;
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Toast delivery failure surfaced as Result<PlainBool>.Err")]
    public async Task<Result<PlainBool>> SendAsync(IReadOnlyList<ProjectSummary> projects, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(projects);

        if (projects.Count == 0)
        {
            return Result<PlainBool>.Ok(PlainBool.True);
        }

        var checkpoint = PlainString.From("IosNotificationSender.SendAsync");
        try
        {
            var isReady = _appLifecycleService.IsReadyToNotify;
            if (!isReady.Value)
            {
                InteractionLogger.Mark(checkpoint, PlainString.From("C"), new { Reason = "skip-not-ready", IsReady = isReady, Count = projects.Count });
                return Result<PlainBool>.Ok(PlainBool.True);
            }

            if (UIApplication.SharedApplication.ApplicationState == UIApplicationState.Active)
            {
                InteractionLogger.Mark(checkpoint, PlainString.From("C"), new { Reason = "skip-app-active", Count = projects.Count });
                return Result<PlainBool>.Ok(PlainBool.True);
            }

            var authorized = await EnsureAuthorizationAsync().ConfigureAwait(false);
            if (!authorized)
            {
                InteractionLogger.Mark(checkpoint, PlainString.From("B"), new { Reason = "permission-not-granted", Count = projects.Count });
                return Result<PlainBool>.Err(NotificationErrors.ToastDeliveryFailed(
                    new InvalidOperationException("UNUserNotificationCenter authorization was not granted."), PlainString.From("iOS notification")));
            }

            var args = OsNotificationActivation.BuildActivationArgs(projects).Value;
            var (title, body) = projects.Count == 1
                ? BuildIndividual(projects[0])
                : (NotificationCopy.GroupedHeader(projects[0].Source, PositiveInt.From(PlainInt.From(projects.Count))).Value, string.Empty);

            Post(title, body, args);

            InteractionLogger.Mark(checkpoint, PlainString.From("A"), new { Count = projects.Count });
            return Result<PlainBool>.Ok(PlainBool.True);
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(checkpoint, ex, new { Count = projects.Count });
            return Result<PlainBool>.Err(NotificationErrors.ToastDeliveryFailed(ex, PlainString.From("iOS notification")));
        }
    }

    private static (string Title, string Body) BuildIndividual(ProjectSummary project)
    {
        var description = TextTruncator.Truncate(project.Description, PositiveInt.From(PlainInt.From(200))).Value;
        return (project.Title.ToString(), description);
    }

    private Task<bool> EnsureAuthorizationAsync() =>
        _authorizationTask ??= RequestAuthorizationAsync();

    private static Task<bool> RequestAuthorizationAsync()
    {
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        UNUserNotificationCenter.Current.RequestAuthorization(
            UNAuthorizationOptions.Alert | UNAuthorizationOptions.Sound,
            (approved, error) =>
            {
                if (error is not null)
                {
                    InteractionLogger.Mark(PlainString.From("IosNotificationSender.RequestAuthorization"), PlainString.From("B"), new { Reason = "authorization-error", Error = error.LocalizedDescription });
                }

                completion.TrySetResult(approved);
            });
        return completion.Task;
    }

    private void Post(string title, string body, string activationArgs)
    {
        var content = new UNMutableNotificationContent
        {
            Title = title,
            Body = body,
            Sound = UNNotificationSound.Default,
        };
        content.UserInfo = NSDictionary.FromObjectsAndKeys(
            new NSObject[] { new NSString(activationArgs) },
            new NSObject[] { new NSString(OsNotificationActivation.ArgsKey) });

        // A sub-second non-repeating interval delivers effectively immediately — the same
        // "now" semantics the Android sender's NotificationManager.Notify has.
        var trigger = UNTimeIntervalNotificationTrigger.CreateTrigger(ImmediateTriggerSeconds, false);
        var request = UNNotificationRequest.FromIdentifier(
            Interlocked.Increment(ref _nextId).ToString(CultureInfo.InvariantCulture),
            content,
            trigger);

        UNUserNotificationCenter.Current.AddNotificationRequest(request, error =>
        {
            if (error is not null)
            {
                InteractionLogger.Mark(PlainString.From("IosNotificationSender.Post"), PlainString.From("B"), new { Reason = "add-request-failed", Error = error.LocalizedDescription });
            }
        });
    }
}
