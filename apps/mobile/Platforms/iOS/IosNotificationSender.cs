using System.Globalization;
using System.Text;
using Foundation;
using MostaqlK.Core;
using MostaqlK.Core.Notifications;
using MostaqlK.Infrastructure.Notifications;
using MostaqlK.Models;
using MostaqlK.Services;
using MostaqlK.Services.Background;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using UserNotifications;

namespace MostaqlK.Platforms.iOS;

/// <summary>
/// iOS half of <see cref="INotificationSender"/>: delivers local notifications through
/// <see cref="UNUserNotificationCenter"/> with deterministic persistent identifiers, rolling
/// 500-ID push-event deduplication hook, and iOS 16+ badge reset support.
/// </summary>
public sealed class IosNotificationSender : INotificationSender
{
    private const double ImmediateTriggerSeconds = 0.25;

    private readonly AppLifecycleService _appLifecycleService;
    private readonly MobileOfflineOutboxStore? _outboxStore;
    private readonly Lock _authGate = new();
    private Task<bool>? _authorizationTask;

    /// <summary>Creates a new <see cref="IosNotificationSender"/>.</summary>
    public IosNotificationSender(
        AppLifecycleService appLifecycleService,
        MobileOfflineOutboxStore? outboxStore = null)
    {
        _appLifecycleService = appLifecycleService;
        _outboxStore = outboxStore;
    }

    /// <summary>
    /// Resets the iOS application icon badge count to <c>0</c> using <c>SetBadgeCountAsync</c> on iOS 16+.
    /// </summary>
    public static async Task ResetBadgeCountAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            if (OperatingSystem.IsIOSVersionAtLeast(16))
            {
                await UNUserNotificationCenter.Current.SetBadgeCountAsync(0)
                    .WaitAsync(cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            InteractionLogger.Fault(PlainString.From("IosNotificationSender.ResetBadgeCount"), ex);
        }
    }

    /// <summary>
    /// Checks and records <paramref name="eventId"/> in the rolling 500-row deduplication ledger.
    /// Returns <see langword="false"/> when the event was already delivered so callers suppress duplicate alerts.
    /// </summary>
    public async Task<bool> TryAcceptPushEventAsync(PushEventId eventId, CancellationToken cancellationToken = default)
    {
        if (_outboxStore is null)
        {
            return true;
        }

        var accepted = await _outboxStore.TryRecordPushEventAsync(eventId, cancellationToken).ConfigureAwait(false);
        return accepted.Value;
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
    public Task<Result<PlainBool>> SendAsync(IReadOnlyList<ProjectSummary> projects, CancellationToken cancellationToken = default)
        => SendCoreAsync(projects, pushEventId: null, cancellationToken);

    /// <summary>
    /// Sends a project alert on iOS, optionally deduplicated against <paramref name="pushEventId"/>.
    /// </summary>
    [ErrorOutcome(ErrorOutcome.Handled, Label = "Toast delivery failure surfaced as Result<PlainBool>.Err")]
    public async Task<Result<PlainBool>> SendCoreAsync(
        IReadOnlyList<ProjectSummary> projects,
        PushEventId? pushEventId,
        CancellationToken cancellationToken = default)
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
            if (pushEventId is { } eventId && !await TryAcceptPushEventAsync(eventId, cancellationToken).ConfigureAwait(false))
            {
                InteractionLogger.Mark(checkpoint, PlainString.From("C"), new
                {
                    Reason = "duplicate-push-event-suppressed",
                    EventId = eventId.ToString(),
                });
                return Result<PlainBool>.Ok(PlainBool.True);
            }

            var isReady = _appLifecycleService.IsReadyToNotify;
            var isInBackground = _appLifecycleService.IsInBackground;
            if (!isReady.Value || !isInBackground.Value)
            {
                InteractionLogger.Mark(checkpoint, PlainString.From("C"), new
                {
                    Reason = "skip-not-in-background-or-not-ready",
                    IsReady = isReady,
                    IsInBackground = isInBackground,
                    Count = projects.Count,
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

            var source = projects[0].Source;
            var args = OsNotificationActivation.BuildActivationArgs(projects).Value;
            var sourceThreadId = source.ToString();
            var (title, body) = projects.Count == 1
                ? FormatIndividual(projects[0])
                : (NotificationCopy.GroupedHeader(source, PositiveInt.From(PlainInt.From(projects.Count))).Value, string.Empty);

            var entityKey = projects.Count == 1
                ? projects[0].Id.ToString()
                : $"batch:{projects.Count}:{args}";
            var identifier = ComputeDeterministicIdentifier($"{sourceThreadId}:{entityKey}");

            Post(identifier, title, body, args, sourceThreadId);

            InteractionLogger.Mark(checkpoint, PlainString.From("A"), new { Count = projects.Count, Identifier = identifier });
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

    private static void Post(string identifier, string title, string body, string activationArgs, string sourceThreadId)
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
        var request = UNNotificationRequest.FromIdentifier(identifier, content, trigger);

        UNUserNotificationCenter.Current.AddNotificationRequest(request, error =>
        {
            if (error is not null)
            {
                InteractionLogger.Mark(PlainString.From("IosNotificationSender.Post"), PlainString.From("B"), new { Reason = "add-request-failed", Error = error.LocalizedDescription });
            }
        });
    }

    /// <summary>
    /// Computes a stable deterministic notification request identifier from <paramref name="stableKey"/>
    /// using FNV-1a so restarts never collide with active delivered notifications.
    /// </summary>
    internal static string ComputeDeterministicIdentifier(string stableKey)
    {
        const uint offsetBasis = 2166136261u;
        const uint prime = 16777619u;

        uint hash = offsetBasis;
        foreach (var b in Encoding.UTF8.GetBytes(stableKey))
        {
            hash ^= b;
            hash *= prime;
        }

        return $"mostaqlk-{hash.ToString("x8", CultureInfo.InvariantCulture)}";
    }
}
