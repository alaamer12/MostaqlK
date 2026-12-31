using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using MostaqlK.Core;
using MostaqlK.Core.FlowControl;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.Types.Shapes;

namespace MostaqlK.Admin.Notifications;

/// <summary>Target mobile push delivery platform.</summary>
public enum PushPlatform
{
    AndroidFcm = 0,
    IosApns = 1,
}

/// <summary>Delivery priority mapped onto FCM priority and APNs <c>apns-priority</c>/<c>apns-push-type</c>.</summary>
public enum PushDeliveryPriority
{
    /// <summary>Silent wake for background delta sync (<c>apns-push-type: background</c>, <c>apns-priority: 5</c>).</summary>
    Background = 0,

    /// <summary>Visible user alert (<c>apns-push-type: alert</c>, <c>apns-priority: 10</c>, FCM <c>high</c>).</summary>
    Alert = 1,
}

/// <summary>Vendor-agnostic outbound push wake request. Raw token stays strictly inside <see cref="DevicePushToken"/>.</summary>
public sealed record PushDispatchRequest(
    PushPlatform Platform,
    DevicePushToken Token,
    PushWakeEnvelope Wake,
    PushDeliveryPriority Priority,
    TimeSpan TimeToLive,
    NonEmptyString? CollapseKey = null,
    NonNegativeInt? BadgeCount = null);

/// <summary>Normalized outcome of an outbound push send.</summary>
public enum PushDispatchStatus
{
    Delivered = 0,
    UnregisteredToken = 1,
    TransientFailure = 2,
    PermanentFailure = 3,
}

/// <summary>Redacted push dispatch result returned by <see cref="IPushChannelAdapter"/>.</summary>
public sealed record PushDispatchResult(
    PushDispatchStatus Status,
    PlainInt? HttpStatusCode = null,
    PlainString? DiagnosticCode = null);

/// <summary>
/// Sealed outbound Cloud Push transport seam (<c>FLW-W05</c>, ADR-0024 §4.3).
/// Concrete implementations never expose raw <see cref="DevicePushToken"/> values in logs or errors.
/// </summary>
public interface IPushChannelAdapter
{
    /// <summary>The push platform served by this adapter.</summary>
    public PushPlatform Platform { get; }

    /// <summary>Dispatches a single wake envelope over HTTPS using the resilient push HTTP pipeline.</summary>
    public Task<Result<PushDispatchResult>> SendAsync(PushDispatchRequest request, CancellationToken cancellationToken);
}

/// <summary>
/// Vendor-free HTTPS seam for FCM HTTP v1 (<c>data</c>-only payload, 4 KB max, finite <c>ttl</c>,
/// <c>collapse_key</c>). Never uses the deprecated legacy server-key API and never logs raw tokens.
/// </summary>
public sealed class FcmHttpV1PushAdapter(
    HttpClient httpClient,
    TimeProvider? clock = null) : IPushChannelAdapter
{
    /// <summary>FCM HTTP v1 maximum serialized payload size in bytes.</summary>
    public const int MaxPayloadBytes = 4096;

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    /// <inheritdoc />
    public PushPlatform Platform => PushPlatform.AndroidFcm;

    /// <inheritdoc />
    public async Task<Result<PushDispatchResult>> SendAsync(
        PushDispatchRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        _ = _clock;

        var ttlSeconds = Math.Clamp((int)Math.Round(request.TimeToLive.TotalSeconds), 0, 2_419_200);
        var collapseKey = request.CollapseKey?.Value ?? request.Wake.Source.ToString();
        var priority = request.Priority == PushDeliveryPriority.Alert ? "high" : "normal";

        // Strictly data-only payload so Android onMessageReceived handles localization,
        // BigTextStyle, group summaries, and PushEventId deduplication cleanly (ADR-0024 §4.3).
        var body = new
        {
            message = new
            {
                token = request.Token.ExposeSecretForBoundary().Value,
                data = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["event_id"] = request.Wake.EventId.ToString(),
                    ["source_id"] = request.Wake.Source.ToString(),
                    ["reason"] = request.Wake.Reason.ToString(),
                    ["badge"] = (request.BadgeCount?.Value ?? 0).ToString(System.Globalization.CultureInfo.InvariantCulture),
                },
                android = new
                {
                    priority,
                    collapse_key = collapseKey,
                    ttl = $"{ttlSeconds}s",
                },
            },
        };

        var jsonBytes = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(body);
        if (jsonBytes.Length > MaxPayloadBytes)
        {
            return Result<PushDispatchResult>.Ok(new PushDispatchResult(
                PushDispatchStatus.PermanentFailure,
                DiagnosticCode: PlainString.From("fcm_payload_exceeds_4kb")));
        }

        using var message = new HttpRequestMessage(HttpMethod.Post, "messages:send")
        {
            Content = new ByteArrayContent(jsonBytes),
        };
        message.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");

        try
        {
            using var response = await httpClient.SendAsync(message, cancellationToken).ConfigureAwait(false);
            var code = (int)response.StatusCode;
            if (response.IsSuccessStatusCode)
            {
                return Result<PushDispatchResult>.Ok(new PushDispatchResult(PushDispatchStatus.Delivered, PlainInt.From(code)));
            }

            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
            {
                return Result<PushDispatchResult>.Ok(new PushDispatchResult(
                    PushDispatchStatus.UnregisteredToken, PlainInt.From(code), PlainString.From("UNREGISTERED")));
            }

            if (code >= 500 || response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                return Result<PushDispatchResult>.Ok(new PushDispatchResult(
                    PushDispatchStatus.TransientFailure, PlainInt.From(code), PlainString.From("fcm_transient")));
            }

            return Result<PushDispatchResult>.Ok(new PushDispatchResult(
                PushDispatchStatus.PermanentFailure, PlainInt.From(code), PlainString.From("fcm_rejected")));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Result<PushDispatchResult>.Err(FlowControlErrors.CloudPushUnavailable(ex));
        }
    }
}

/// <summary>
/// Vendor-free HTTPS seam for APNs HTTP/2 (<c>apns-push-type</c> <c>alert</c>/<c>background</c>,
/// <c>apns-priority</c> <c>10</c>/<c>5</c>, <c>apns-collapse-id</c>, <c>apns-expiration</c>).
/// Never logs raw <see cref="DevicePushToken"/> values.
/// </summary>
public sealed class ApnsHttp2PushAdapter(
    HttpClient httpClient,
    TimeProvider? clock = null) : IPushChannelAdapter
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    /// <inheritdoc />
    public PushPlatform Platform => PushPlatform.IosApns;

    /// <inheritdoc />
    public async Task<Result<PushDispatchResult>> SendAsync(
        PushDispatchRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var isAlert = request.Priority == PushDeliveryPriority.Alert;
        var pushType = isAlert ? "alert" : "background";
        var priorityHeader = isAlert ? "10" : "5";
        var collapseId = request.CollapseKey?.Value ?? request.Wake.Source.ToString();
        var expirationEpoch = _clock.GetUtcNow().Add(request.TimeToLive).ToUnixTimeSeconds();
        var escapedToken = Uri.EscapeDataString(request.Token.ExposeSecretForBoundary().Value);

        var payload = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["aps"] = isAlert
                ? new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["badge"] = request.BadgeCount?.Value,
                    ["mutable-content"] = 1,
                }
                : new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["content-available"] = 1,
                },
            ["event_id"] = request.Wake.EventId.ToString(),
            ["source_id"] = request.Wake.Source.ToString(),
            ["reason"] = request.Wake.Reason.ToString(),
        };

        using var message = new HttpRequestMessage(HttpMethod.Post, $"/3/device/{escapedToken}")
        {
            Version = HttpVersion.Version20,
            VersionPolicy = HttpVersionPolicy.RequestVersionOrHigher,
            Content = JsonContent.Create(payload),
        };
        message.Headers.TryAddWithoutValidation("apns-push-type", pushType);
        message.Headers.TryAddWithoutValidation("apns-priority", priorityHeader);
        message.Headers.TryAddWithoutValidation("apns-collapse-id", collapseId);
        message.Headers.TryAddWithoutValidation("apns-expiration", expirationEpoch.ToString(System.Globalization.CultureInfo.InvariantCulture));

        try
        {
            using var response = await httpClient.SendAsync(message, cancellationToken).ConfigureAwait(false);
            var code = (int)response.StatusCode;
            if (response.IsSuccessStatusCode)
            {
                return Result<PushDispatchResult>.Ok(new PushDispatchResult(PushDispatchStatus.Delivered, PlainInt.From(code)));
            }

            if (response.StatusCode == HttpStatusCode.Gone)
            {
                return Result<PushDispatchResult>.Ok(new PushDispatchResult(
                    PushDispatchStatus.UnregisteredToken, PlainInt.From(code), PlainString.From("apns_410_gone")));
            }

            if (code >= 500 || response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                return Result<PushDispatchResult>.Ok(new PushDispatchResult(
                    PushDispatchStatus.TransientFailure, PlainInt.From(code), PlainString.From("apns_transient")));
            }

            return Result<PushDispatchResult>.Ok(new PushDispatchResult(
                PushDispatchStatus.PermanentFailure, PlainInt.From(code), PlainString.From("apns_rejected")));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Result<PushDispatchResult>.Err(FlowControlErrors.CloudPushUnavailable(ex));
        }
    }
}
