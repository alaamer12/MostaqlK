using System.Net;
using MostaqlK.Core;
using MostaqlK.Core.Business;
using MostaqlK.Core.Transport;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.Types.Shapes;

namespace MostaqlK.Engine.Tests;

/// <summary>
/// Ring 1 — pure policy + classifier matrices: <see cref="AutoTransportLadderPolicy"/>
/// hysteresis/cooldown/probe-down and the full <see cref="HttpFailurePolicy.ClassifyTransport"/>
/// signal table.
/// </summary>
public sealed class TransportLadderPolicyTests
{
    private static readonly UtcInstant Now = UtcInstant.From(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));

    private static TransportRequirement Req(TransportTier tier) =>
        new(tier, null, null);

    // ---------- AutoTransportLadderPolicy ----------

    [Fact]
    public void Requests_requirement_always_selects_requests()
    {
        var result = AutoTransportLadderPolicy.DecideStart(
            Req(TransportTier.Requests), null, Now, PlainBool.False);

        var decision = result.Value;
        Assert.Equal(AutoStartKind.Requests, decision.Kind);
        Assert.Equal(EffectiveTransportTier.Requests, decision.Tier);
        Assert.False(decision.CffiDegraded.Value);
    }

    [Fact]
    public void Custom_requirement_passes_through_for_plugin_resolution()
    {
        var result = AutoTransportLadderPolicy.DecideStart(
            Req(TransportTier.Custom), null, Now, PlainBool.False);

        var decision = result.Value;
        Assert.Equal(AutoStartKind.Custom, decision.Kind);
        Assert.Equal(EffectiveTransportTier.Custom, decision.Tier);
    }

    [Fact]
    public void Cffi_requirement_without_engine_is_TR004()
    {
        var result = AutoTransportLadderPolicy.DecideStart(
            Req(TransportTier.Cffi), null, Now, PlainBool.False);

        Assert.True(result.IsError.Value);
        Assert.Equal("TR-004", result.Error.Code.Value);
    }

    [Fact]
    public void Cffi_requirement_with_engine_selects_cffi()
    {
        var result = AutoTransportLadderPolicy.DecideStart(
            Req(TransportTier.Cffi), null, Now, PlainBool.True);

        var decision = result.Value;
        Assert.Equal(AutoStartKind.Cffi, decision.Kind);
        Assert.Equal(EffectiveTransportTier.Cffi, decision.Tier);
    }

    [Fact]
    public void Auto_without_engine_degrades_to_requests_with_TR003_flag()
    {
        var result = AutoTransportLadderPolicy.DecideStart(
            Req(TransportTier.Auto), null, Now, PlainBool.False);

        var decision = result.Value;
        Assert.Equal(AutoStartKind.Requests, decision.Kind);
        Assert.True(decision.CffiDegraded.Value);
    }

    [Fact]
    public void Auto_with_no_persisted_state_starts_on_requests()
    {
        var result = AutoTransportLadderPolicy.DecideStart(
            Req(TransportTier.Auto), null, Now, PlainBool.True);

        var decision = result.Value;
        Assert.Equal(AutoStartKind.Requests, decision.Kind);
        Assert.Equal(EffectiveTransportTier.Requests, decision.Tier);
        Assert.False(decision.IsProbe.Value);
    }

    [Fact]
    public void Auto_stays_on_cffi_until_probe_is_due()
    {
        var persisted = new PersistedTransportLadderState(
            EffectiveTransportTier.Cffi, UtcInstant.From(Now.Value.AddHours(1)));

        var decision = AutoTransportLadderPolicy.DecideStart(
            Req(TransportTier.Auto), persisted, Now, PlainBool.True).Value;

        Assert.Equal(AutoStartKind.Cffi, decision.Kind);
        Assert.Equal(EffectiveTransportTier.Cffi, decision.Tier);
        Assert.False(decision.IsProbe.Value);
    }

    [Fact]
    public void Auto_emits_exactly_one_requests_probe_when_due()
    {
        var persisted = new PersistedTransportLadderState(
            EffectiveTransportTier.Cffi, UtcInstant.From(Now.Value.AddMinutes(-1)));

        var decision = AutoTransportLadderPolicy.DecideStart(
            Req(TransportTier.Auto), persisted, Now, PlainBool.True).Value;

        Assert.Equal(AutoStartKind.RequestsProbe, decision.Kind);
        Assert.Equal(EffectiveTransportTier.Requests, decision.Tier);
        Assert.True(decision.IsProbe.Value);
    }

    [Fact]
    public void Auto_probe_boundary_is_inclusive()
    {
        var persisted = new PersistedTransportLadderState(
            EffectiveTransportTier.Cffi, Now);

        var decision = AutoTransportLadderPolicy.DecideStart(
            Req(TransportTier.Auto), persisted, Now, PlainBool.True).Value;

        Assert.Equal(AutoStartKind.RequestsProbe, decision.Kind);
    }

    [Fact]
    public void Auto_with_persisted_requests_tier_restarts_on_requests()
    {
        var persisted = new PersistedTransportLadderState(
            EffectiveTransportTier.Requests, null);

        var decision = AutoTransportLadderPolicy.DecideStart(
            Req(TransportTier.Auto), persisted, Now, PlainBool.True).Value;

        Assert.Equal(AutoStartKind.Requests, decision.Kind);
        Assert.False(decision.IsProbe.Value);
    }

    // ---------- HttpFailurePolicy.ClassifyTransport ----------

    public static IEnumerable<object?[]> FailureMatrix()
    {
        yield return Row(404, null, TransportSignalKind.Missing, false);
        yield return Row(410, null, TransportSignalKind.Missing, false);
        yield return Row(429, null, TransportSignalKind.RateLimited429, false);
        yield return Row(403, null, TransportSignalKind.ClientError4xx, true);
        yield return Row(400, null, TransportSignalKind.ClientError4xx, false);
        yield return Row(401, null, TransportSignalKind.ClientError4xx, false);
        yield return Row(500, null, TransportSignalKind.ServerError5xx, false);
        yield return Row(503, null, TransportSignalKind.ServerError5xx, false);
        yield return Row(302, null, TransportSignalKind.TransientNetwork, false);
        yield return Row(null, "TR-007", TransportSignalKind.SecurityViolation, false);
        yield return Row(null, "TR-005", TransportSignalKind.TlsOrWafBlocked, false);
        yield return Row(null, "HTTP-007", TransportSignalKind.WafTokenRequired, false);
        yield return Row(null, "HTTP-004", TransportSignalKind.Missing, false);
        yield return Row(null, "HTTP-001", TransportSignalKind.ClientError4xx, false);
    }

    [Theory]
    [MemberData(nameof(FailureMatrix))]
    public void ClassifyTransport_maps_status_and_code_to_signal(
        int? status, string? code, TransportSignalKind expectedSignal, bool expectedIs403Block)
    {
        var error = Error(status, code);

        var assessment = HttpFailurePolicy.ClassifyTransport(error);

        Assert.Equal(expectedSignal, assessment.Signal);
        Assert.Equal(expectedIs403Block, assessment.Is403Block.Value);
    }

    [Fact]
    public void ClassifyTransport_network_cause_is_transient()
    {
        var error = new DomainError(
            NonEmptyString.From(PlainString.From("HTTP-002")),
            NonEmptyString.From(PlainString.From("request failed")),
            NonEmptyString.From(PlainString.From("request failed")),
            Cause: new HttpRequestException("boom", null, null));

        var assessment = HttpFailurePolicy.ClassifyTransport(error);

        Assert.Equal(TransportSignalKind.TransientNetwork, assessment.Signal);
    }

    [Fact]
    public void ClassifyTransport_status_from_inner_exception()
    {
        var error = new DomainError(
            NonEmptyString.From(PlainString.From("HTTP-002")),
            NonEmptyString.From(PlainString.From("request failed")),
            NonEmptyString.From(PlainString.From("request failed")),
            Cause: new HttpRequestException("boom", null, HttpStatusCode.ServiceUnavailable));

        var assessment = HttpFailurePolicy.ClassifyTransport(error);

        Assert.Equal(TransportSignalKind.ServerError5xx, assessment.Signal);
    }

    [Fact]
    public void ClassifyTransport_plain_error_without_status_or_cause_is_client_error()
    {
        var error = new DomainError(
            NonEmptyString.From(PlainString.From("HTTP-001")),
            NonEmptyString.From(PlainString.From("bad request")),
            NonEmptyString.From(PlainString.From("bad request")));

        var assessment = HttpFailurePolicy.ClassifyTransport(error);

        Assert.Equal(TransportSignalKind.ClientError4xx, assessment.Signal);
    }

    // ---------- helpers ----------

    private static object?[] Row(int? status, string? code, TransportSignalKind signal, bool is403) =>
        [status, code, signal, is403];

    private static DomainError Error(int? status, string? code)
    {
        var statusValue = status is { } s
            ? HttpStatusCodeValue.From(PlainInt.From(s))
            : (HttpStatusCodeValue?)null;
        return new DomainError(
            NonEmptyString.From(PlainString.From(code ?? "HTTP-002")),
            NonEmptyString.From(PlainString.From("test failure")),
            NonEmptyString.From(PlainString.From("test failure")),
            HttpStatusCode: statusValue);
    }
}
