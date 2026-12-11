using MostaqlK.Core;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Http;

/// <summary>
/// Error factory for raw HTTP transport failures against a monitored website.
/// The user-facing site name is a parameter — shared plumbing must not name a site.
/// Codes use the "HTTP" domain (see <see cref="ErrorCodeRegistry"/>).
/// </summary>
public static class HttpErrors
{
    private static NonEmptyString Text(string value) => NonEmptyString.From(PlainString.From(value));

    public static DomainError RequestFailed(HttpUrl url, Exception cause, NonEmptyString siteName) => new(
        Code: Text("HTTP-001"),
        InternalMessage: Text($"HTTP request to '{url}' failed: {cause.Message}"),
        ExternalMessage: Text($"تعذر الاتصال بموقع {siteName}."),
        FixMessage: Text("تحقق من اتصال الإنترنت وحاول مرة أخرى."),
        Cause: cause);

    public static DomainError UnexpectedStatusCode(HttpUrl url, HttpStatusCodeValue statusCode, NonEmptyString siteName) => new(
        Code: Text("HTTP-002"),
        InternalMessage: Text($"Request to '{url}' returned unexpected status code {statusCode}."),
        ExternalMessage: Text($"استجابة غير متوقعة من موقع {siteName}."),
        HttpStatusCode: statusCode);

    public static DomainError Timeout(HttpUrl url, Exception cause, NonEmptyString siteName) => new(
        Code: Text("HTTP-003"),
        InternalMessage: Text($"Request to '{url}' timed out: {cause.Message}"),
        ExternalMessage: Text($"استغرق الاتصال بموقع {siteName} وقتاً طويلاً."),
        FixMessage: Text("تحقق من اتصال الإنترنت وحاول مرة أخرى."),
        Cause: cause);

    public static DomainError NotFound(HttpUrl url) => new(
        Code: NotFoundCode,
        InternalMessage: Text($"Request to '{url}' returned 404 Not Found."),
        ExternalMessage: Text("المشروع غير موجود."),
        HttpStatusCode: HttpStatusCodeValue.From(PlainInt.From(404)));

    public static DomainError Unexpected(HttpUrl url, Exception cause, NonEmptyString siteName) => new(
        Code: Text("HTTP-005"),
        InternalMessage: Text($"Unexpected error requesting '{url}': {cause.Message}"),
        ExternalMessage: Text($"حدث خطأ غير متوقع أثناء الاتصال بموقع {siteName}."),
        Cause: cause);

    public static DomainError ParseFailed(HttpUrl url, Exception cause, NonEmptyString siteName) => new(
        Code: Text("HTTP-006"),
        InternalMessage: Text($"Failed to parse response from '{url}': {cause.Message}"),
        ExternalMessage: Text($"تعذر تحليل بيانات موقع {siteName}."),
        Cause: cause);

    // v4 R1.10: an AWS WAF JavaScript challenge answers HTTP 202 (a 2xx, so it is NOT caught by
    // EnsureSuccessStatusCode) with a ~2 KB interstitial that is not the page. Returning it as a
    // successful body is what makes a blocked request look like an empty scrape. This is a distinct
    // error so the caller records it honestly (snapshot error_kind = waf_challenge) and so the
    // module's fetcher can force-refresh and retry once on exactly this signal — the code, never the
    // message, is what that retry matches on.
    public static readonly NonEmptyString WafChallengeCode = Text("HTTP-007");

    /// <summary>Named like <c>WafChallengeCode</c> above: callers that must distinguish a 404 from a
    /// transport failure compare codes, and a literal here would drift from the factory that emits it.</summary>
    public static readonly NonEmptyString NotFoundCode = Text("HTTP-004");

    public static DomainError WafChallenge(HttpUrl url, HttpStatusCodeValue statusCode, NonEmptyString siteName) => new(
        Code: WafChallengeCode,
        InternalMessage: Text($"Request to '{url}' returned WAF challenge (status {statusCode}); no page content."),
        ExternalMessage: Text($"انتظر الموقع للتحقق من أنك لست روبوتًا قبل إظهار محتوى {siteName}."),
        HttpStatusCode: statusCode);
}
