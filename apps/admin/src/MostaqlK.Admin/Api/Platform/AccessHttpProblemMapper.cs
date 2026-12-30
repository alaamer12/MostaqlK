using Microsoft.AspNetCore.Http;
using MostaqlK.Core.Access;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Api.Platform;

/// <summary>
/// Exhaustive interpreter mapping an <see cref="AccessVerdict"/> to an
/// RFC 9457 problem (ADR-0021). This is the ONLY place verdicts become HTTP —
/// it never re-derives precedence. <c>Hidden</c> maps to 404 (existence
/// hiding: the feature must look nonexistent, never a paywall);
/// <c>Forbidden</c>→403, <c>RequiresUpgrade</c>→402 with the upgrade contract
/// in <c>errors[]</c>, <c>QuotaExceeded</c>→429 + Retry-After,
/// <c>UnavailableBySource</c>→422, <c>UnsupportedOnHost</c>→501.
/// <c>Allowed</c>/<c>Degraded</c> are not problems — callers handle them
/// before mapping. New codes append (API-017..API-021); existing codes are
/// never reused.
/// </summary>
public static class AccessHttpProblemMapper
{
    /// <summary>402 Payment Required — appended code for plan-gated denials.</summary>
    private const string UpgradeRequiredCode = "API-018";

    /// <summary>
    /// Writes the problem response for a non-usable verdict and returns it.
    /// <c>QuotaExceeded</c> stamps <c>Retry-After</c> from the window reset
    /// BEFORE writing the response body so Kestrel never throws on started headers.
    /// </summary>
    /// <exception cref="InvalidOperationException">Verdict is Allowed/Degraded — not a denial.</exception>
    public static async Task<PlatformApiProblem> WriteAsync(
        HttpContext http, AccessVerdict verdict, TimeProvider clock)
    {
        var problem = ToProblem(verdict);
        if (verdict is AccessVerdict.AccessQuotaExceeded quota)
        {
            var seconds = Math.Max(1, (long)(quota.ResetAtUtc.Primitive.Value - clock.GetUtcNow()).TotalSeconds);
            http.Response.Headers[V1ApiRoutes.Headers.RetryAfter] =
                seconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        await PlatformApiProblemMapper.WriteAsync(http, problem).ConfigureAwait(false);
        return problem;
    }

    /// <summary>Pure verdict → problem mapping via exhaustive Dunet <c>.Match(...)</c> (no I/O; testable headlessly).</summary>
    /// <exception cref="InvalidOperationException">Verdict is Allowed/Degraded — not a denial.</exception>
    public static PlatformApiProblem ToProblem(AccessVerdict verdict) => verdict.Match(
        allowed => throw new InvalidOperationException(
            $"Access verdict '{allowed.GetType().Name}' is not a denial; Allowed/Degraded are not problems."),
        degraded => throw new InvalidOperationException(
            $"Access verdict '{degraded.GetType().Name}' is not a denial; Allowed/Degraded are not problems."),
        upgrade => new PlatformApiProblem(
            StatusCodes.Status402PaymentRequired,
            UpgradeRequiredCode,
            "Upgrade required",
            upgrade.Message?.Value ?? "This feature requires a higher plan.",
            null,
            [
                new PlatformApiErrorInfo("requiredPlan", null, null,
                    upgrade.RequiredPlan.ToString(), null),
                new PlatformApiErrorInfo("presentation", null, null,
                    upgrade.Presentation.ToString(), null),
                new PlatformApiErrorInfo("upgradeActionKey", null, null,
                    upgrade.UpgradeActionKey.ToString(), null),
            ]),
        quota => new PlatformApiProblem(
            StatusCodes.Status429TooManyRequests,
            "API-019",
            "Quota exceeded",
            $"Quota '{quota.Metric}' exhausted ({quota.Used.Value}/{quota.Limit.Value}).",
            null,
            [
                new PlatformApiErrorInfo("metric", null, null, quota.Metric.ToString(), null),
                new PlatformApiErrorInfo("used", null, null, quota.Used.Value.ToString(System.Globalization.CultureInfo.InvariantCulture), null),
                new PlatformApiErrorInfo("limit", null, null, quota.Limit.Value.ToString(System.Globalization.CultureInfo.InvariantCulture), null),
                new PlatformApiErrorInfo("resetAtUtc", null, null, quota.ResetAtUtc.ToString(), null),
                new PlatformApiErrorInfo("upgradeActionKey", null, null, quota.UpgradeActionKey.ToString(), null),
            ]),
        unavailable => new PlatformApiProblem(
            StatusCodes.Status422UnprocessableEntity,
            "API-020",
            "Unavailable by source",
            unavailable.Reason.Value,
            null),
        unsupported => new PlatformApiProblem(
            StatusCodes.Status501NotImplemented,
            "API-021",
            "Unsupported on host",
            unsupported.Requirement.Value,
            null),
        forbidden => new PlatformApiProblem(
            StatusCodes.Status403Forbidden,
            "API-017",
            "Forbidden",
            $"Access denied by policy '{forbidden.Policy}'.",
            null),
        // Existence hiding: identical shape to any unknown resource.
        _ => PlatformApiErrors.NotFound(
            "The requested feature is not available."));
}
