using System.Net;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Business;

/// <summary>
/// Semantic classification of an HTTP transport/domain failure for ingestion retry and removal policies.
/// </summary>
public readonly record struct HttpFailureOutcome(PlainBool RateLimited, PlainBool Missing);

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
