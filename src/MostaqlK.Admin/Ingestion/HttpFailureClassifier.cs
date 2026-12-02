using System.Net;
using MostaqlK.Core;

namespace MostaqlK.Admin.Ingestion;

internal static class HttpFailureClassifier
{
    public static (bool RateLimited, bool Missing) Classify(DomainError error)
    {
        var status = error.HttpStatusCode is { } statusCode
            ? (HttpStatusCode)statusCode
            : FindStatus(error.Cause);
        var rateLimited = status is HttpStatusCode.TooManyRequests or HttpStatusCode.Forbidden;
        var missing = status is HttpStatusCode.NotFound or HttpStatusCode.Gone
            || error.Code == "HTTP-004";
        return (rateLimited, missing);
    }

    private static HttpStatusCode? FindStatus(Exception? exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is HttpRequestException request && request.StatusCode is { } status)
            {
                return status;
            }
        }

        return null;
    }
}
