using MostaqlK.Core;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Services.Pipeline;

/// <summary>
/// Error factory for pipeline-level HTTP orchestration failures (rate limiting, retries).
/// Distinct from <see cref="MostaqlK.Infrastructure.Http.HttpErrors"/>, which covers the
/// raw transport-level failures.
/// </summary>
public static class HttpErrors
{
    public static DomainError RateLimitExhausted() => new(
        Code: NonEmptyString.From(PlainString.From("HTTP-101")),
        InternalMessage: NonEmptyString.From(PlainString.From("Rate limiter budget exhausted and wait was cancelled.")),
        ExternalMessage: NonEmptyString.From(PlainString.From("تم تجاوز الحد المسموح من الطلبات.")));
}
