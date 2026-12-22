using System.Globalization;
using Foundation;
using UserNotifications;
using MostaqlK.Core;
using MostaqlK.Core.Notifications;
using MostaqlK.Infrastructure.Notifications;
using MostaqlK.Models;
using MostaqlK.Services;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Platforms.iOS;

/// <summary>
/// iOS half of <see cref="INotificationSender"/>: delivers local notifications through
/// <see cref="UNUserNotificationCenter"/>. Authorization is checked via
/// <see cref="UNUserNotificationCenter.GetNotificationSettingsAsync"/> and requested from the
/// foreground via <see cref="EnsureAuthorizationAsync"/> (alert + sound; the app never badges the
/// icon, so badge authorization is not requested). The activation payload rides in
/// <c>UNNotificationContent.UserInfo[OsNotificationActivation.ArgsKey]</c>; the tap is routed by
/// the <see cref="UNUserNotificationCenterDelegate"/> installed in <c>AppDelegate</c> into
/// <see cref="OsNotificationActivation.HandleAsync"/>.
/// <para>
/// Delivery gating mirrors the Android sender exactly: nothing is posted while
/// <see cref="AppLifecycleService.IsInBackground"/> is false or before
/// <see cref="AppLifecycleService.IsReadyToNotify"/> is true — the in-app badge and flyout
/// history already cover the foreground window without touching UIKit from a background thread.
/// The delegate's <c>WillPresentNotification</c> additionally suppresses the banner if a
/// notification still arrives while active.
/// </para>
/// </summary>
public sealed class IosNotificationSender : INotificationSender
{
    private const double ImmediateTriggerSeconds = 0.25;

    private readonly AppLifecycleService _appLifecycleService;
    private readonly Lock _authGate = new();
    private Task<bool>? _authorizationTask;
    private int _nextId = 1000;

    public IosNotificationSender(AppLifecycleService appLifecycleService)
    {
        _appLifecycleService = appLifecycleService;
    }

    /// <summary>
    /// Checks notification authorization status and, if undetermined while in the foreground,
    /// prompts the user for alert and sound permission. Denied results are not cached permanently
    /// so changes made in iOS Settings take effect on the next check.
    /// </summary>
    public async Task<bool> EnsureAuthorizationAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var settings = await UNUserNotificationCenter.Current.GetNotificationSettingsAsync()
            .WaitAsync(cancellationToken)
            .ConfigureAwait(false);

        if (settings.AuthorizationStatus is UNAuthorizationStatus.Authorized
            or UNAuthorizationStatus.Provisional
            or UNAuthorizationStatus.Ephemeral)
        {
            return true;
        }

        if (settings.AuthorizationStatus == UNAuthorizationStatus.Denied)
        {
            return false;
        }

        if (_appLifecycleService.IsInBackground.Value)
        {
            return false;
        }

        Task<bool> requestTask;
        lock (_authGate)
        {
            if (_authorizationTask is { IsCompletedSuccessfully: true, Result: false }
                or { IsFaulted: true }
                or { IsCanceled: true })
            {
                _authorizationTask = null;
            }

            _authorizationTask ??= RequestAuthorizationAsync();
            requestTask = _authorizationTask;
        }

        return await requestTask.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Toast delivery failure surfaced as Result<PlainBool>.Err")]
    public async Task<Result<PlainBool>> SendAsync(IReadOnlyList<ProjectSummary> projects, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(projects);
        cancellationToken.ThrowIfCancellationRequested();

        if (projects.Count == 0)
        {
            return Result<PlainBool>.Ok(PlainBool.True);
        }

        var checkpoint = PlainString.From("IosNotificationSender.SendAsync");
        try
        {
            var isReady = _appLifecycleService.IsReadyToNotify;
            var isInBackground = _appLifecycleService.IsInBackground;
            if (!isReady.Value || !isInBackground.Value)
            {
                InteractionLogger.Mark(checkpoint, PlainString.From("C"), new
                {
                    Reason = "skip-not-in-background-or-not-ready",
                    IsReady = isReady,
                    IsInBackground = isInBackground,
                    Count = projects.Count
                });
                return Result<PlainBool>.Ok(PlainBool.True);
            }

            var authorized = await EnsureAuthorizationAsync(cancellationToken).ConfigureAwait(false);
            if (!authorized)
            {
                InteractionLogger.Mark(checkpoint, PlainString.From("B"), new { Reason = "permission-not-granted", Count = projects.Count });
                return Result<PlainBool>.Err(NotificationErrors.ToastDeliveryFailed(
                    new InvalidOperationException("UNUserNotificationCenter authorization was not granted."), PlainString.From("iOS notification")));
            }

            var args = OsNotificationActivation.BuildActivationArgs(projects).Value;
            var sourceThreadId = projects[0].Source.ToString();
            var (title, body) = projects.Count == 1
                ? FormatIndividual(projects[0])
                : (NotificationCopy.GroupedHeader(projects[0].Source, PositiveInt.From(PlainInt.From(projects.Count))).Value, string.Empty);

            Post(title, body, args, sourceThreadId);

            InteractionLogger.Mark(checkpoint, PlainString.From("A"), new { Count = projects.Count });
            return Result<PlainBool>.Ok(PlainBool.True);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(checkpoint, ex, new { Count = projects.Count });
            return Result<PlainBool>.Err(NotificationErrors.ToastDeliveryFailed(ex, PlainString.From("iOS notification")));
        }
    }

    private static (string Title, string Body) FormatIndividual(ProjectSummary project)
    {
        var payload = NotificationPayloadFormatter.FormatIndividual(
            PlainString.From(project.Title.ToString()),
            project.Description);
        return (payload.Title.Value, payload.Body.Value);
    }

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

    private void Post(string title, string body, string activationArgs, string sourceThreadId)
    {
        var content = new UNMutableNotificationContent
        {
            Title = title,
            Body = body,
            Sound = UNNotificationSound.Default,
            ThreadIdentifier = sourceThreadId,
        };
        if (OperatingSystem.IsIOSVersionAtLeast(15))
        {
            content.InterruptionLevel = UNNotificationInterruptionLevel.Active2;
        }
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
