using System.Net;
using System.Net.Sockets;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Business;

/// <summary>
/// Semantic classification of an HTTP transport/domain failure for ingestion retry and removal policies.
/// </summary>
public readonly record struct HttpFailureOutcome(PlainBool RateLimited, PlainBool Missing);

/// <summary>
/// Full transport-ladder classification of a <see cref="DomainError"/>: the closed
/// <see cref="TransportSignalKind"/> the pure <c>TransportLadderDecider</c> consumes, plus whether
/// a 403 is suspected to be a TLS/WAF block (body/header marker checks like
/// <c>cf-mitigated: challenge</c> are interpret-boundary work — this flag only records that the
/// status was 403 so the decider can apply the escalation rules).
/// </summary>
public readonly record struct TransportFailureAssessment(TransportSignalKind Signal, PlainBool Is403Block);

/// <summary>
/// Single-origin classifier mapping <see cref="DomainError"/> instances (direct status code,
/// inner <see cref="HttpRequestException"/> status, or <see cref="HttpErrors.NotFoundCode"/>)
/// to <see cref="HttpFailureOutcome"/>.
/// </summary>
public static class HttpFailurePolicy
{
    /// <summary>
    /// Classifies <paramref name="error"/> as rate-limited (HTTP 429/403) and/or missing
    /// (HTTP 404/410 or <see cref="HttpErrors.NotFoundCode"/>).
    /// </summary>
    public static HttpFailureOutcome Classify(DomainError error)
    {
        ArgumentNullException.ThrowIfNull(error);

        HttpStatusCode? status = error.HttpStatusCode is { } statusCode
            ? (HttpStatusCode)statusCode.Primitive.Value
            : FindStatus(error.Cause);

        PlainBool rateLimited = PlainBool.From(status is HttpStatusCode.TooManyRequests or HttpStatusCode.Forbidden);
        PlainBool missing = PlainBool.From(status is HttpStatusCode.NotFound or HttpStatusCode.Gone
            || string.Equals(error.Code.Value, HttpErrors.NotFoundCode.Value, StringComparison.Ordinal));

        return new HttpFailureOutcome(rateLimited, missing);
    }

    /// <summary>
    /// Classifies <paramref name="error"/> into the full <see cref="TransportSignalKind"/> set used
    /// by the transport ladder: WAF challenge (<c>HTTP-007</c>) → <see cref="TransportSignalKind.WafTokenRequired"/>,
    /// security violations (<c>TR-007</c>/<c>TR-008</c>) → <see cref="TransportSignalKind.SecurityViolation"/>,
    /// mandatory Cffi unavailable (<c>TR-004</c>) → terminal <see cref="TransportSignalKind.ClientError4xx"/>,
    /// 404/410 → <see cref="TransportSignalKind.Missing"/>, 429 → <see cref="TransportSignalKind.RateLimited429"/>,
    /// 408/421/425 → <see cref="TransportSignalKind.TransientNetwork"/>, 501 → non-retriable
    /// <see cref="TransportSignalKind.ClientError4xx"/>, other 5xx → <see cref="TransportSignalKind.ServerError5xx"/>,
    /// remaining 4xx → <see cref="TransportSignalKind.ClientError4xx"/> (with <c>Is403Block</c> set for 403), and
    /// network/timeout causes → <see cref="TransportSignalKind.TransientNetwork"/>.
    /// </summary>
    public static TransportFailureAssessment ClassifyTransport(DomainError error)
    {
        ArgumentNullException.ThrowIfNull(error);

        string code = error.Code.Value;
        if (string.Equals(code, "TR-007", StringComparison.Ordinal)
            || string.Equals(code, "TR-008", StringComparison.Ordinal))
        {
            return new TransportFailureAssessment(TransportSignalKind.SecurityViolation, PlainBool.False);
        }

        if (string.Equals(code, "TR-004", StringComparison.Ordinal))
        {
            return new TransportFailureAssessment(TransportSignalKind.ClientError4xx, PlainBool.False);
        }

        if (string.Equals(code, "TR-005", StringComparison.Ordinal))
        {
            return new TransportFailureAssessment(TransportSignalKind.TlsOrWafBlocked, PlainBool.False);
        }

        if (string.Equals(code, HttpErrors.WafChallengeCode.Value, StringComparison.Ordinal))
        {
            return new TransportFailureAssessment(TransportSignalKind.WafTokenRequired, PlainBool.False);
        }

        if (string.Equals(code, HttpErrors.NotFoundCode.Value, StringComparison.Ordinal))
        {
            return new TransportFailureAssessment(TransportSignalKind.Missing, PlainBool.False);
        }

        HttpStatusCode? status = error.HttpStatusCode is { } statusCode
            ? (HttpStatusCode)statusCode.Primitive.Value
            : FindStatus(error.Cause);

        if (status is null)
        {
            TransportSignalKind networkSignal = HasNetworkCause(error.Cause)
                ? TransportSignalKind.TransientNetwork
                : TransportSignalKind.ClientError4xx;
            return new TransportFailureAssessment(networkSignal, PlainBool.False);
        }

        int statusValue = (int)status.Value;
        TransportSignalKind signal = statusValue switch
        {
            404 or 410 => TransportSignalKind.Missing,
            408 or 421 or 425 => TransportSignalKind.TransientNetwork,
            429 => TransportSignalKind.RateLimited429,
            501 => TransportSignalKind.ClientError4xx,
            >= 500 and <= 599 => TransportSignalKind.ServerError5xx,
            >= 400 and <= 499 => TransportSignalKind.ClientError4xx,
            _ => TransportSignalKind.TransientNetwork,
        };

        return new TransportFailureAssessment(
            signal,
            PlainBool.From(statusValue == 403));
    }

    private static bool HasNetworkCause(Exception? exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is HttpRequestException or TaskCanceledException or TimeoutException or SocketException or IOException)
            {
                return true;
            }
        }

        return false;
    }

    private static HttpStatusCode? FindStatus(Exception? exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is HttpRequestException request && request.StatusCode is { } status)
            {
                return status;
            }
        }

        return null;
    }
}
