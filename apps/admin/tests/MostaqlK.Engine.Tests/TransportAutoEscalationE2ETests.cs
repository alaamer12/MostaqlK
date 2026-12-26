using System.Net;
using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Core.Transport;
using MostaqlK.Infrastructure.Database.Schema;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Infrastructure.Http.Transport;
using MostaqlK.TestSupport;
using MostaqlK.TestSupport.Fakes;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.Types.Shapes;
using static MostaqlK.Engine.Tests.TransportTestStubs;

namespace MostaqlK.Engine.Tests;

/// <summary>
/// Ring 3 — end-to-end Auto ladder through the REAL <see cref="SourceTransportPipeline"/>,
/// real <see cref="TransportPluginRegistry"/>, real <see cref="SqliteTransportLadderStateStore"/>,
/// and scripted wire/engine doubles: Requests 403-challenge → Cffi escalation → persisted
/// hysteresis → clock-advanced probe → clean de-escalation.
/// </summary>
public sealed class TransportAutoEscalationE2ETests
{
    private static readonly Uri Site = new("https://mostaql.com/project/1");
    private static readonly DateTimeOffset T0 = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Requests_block_escalates_to_cffi_persists_then_probe_deescalates()
    {
        using var db = TestDatabase.Create([new CoreSchemaModule(), new TransportStateSchemaModule()]);
        var clock = new MutableTimeProvider(T0);
        var store = new SqliteTransportLadderStateStore(db.Factory);
        var cffi = new ScriptedCffiEngine();
        var requests = new ScriptedHandler();
        var registry = new TransportPluginRegistry(cffi, null, _ => requests);
        var descriptor = Descriptor(new TransportRequirement(TransportTier.Auto, null, null));

        // ---- Phase 1: Requests hits a WAF challenge → escalate → Cffi wins → persist ----
        requests.Enqueue(ChallengeResponse());
        var pipeline1 = Pipeline(registry, cffi, store, clock);
        var outcome1 = await pipeline1.SendAsync(
            descriptor, Get(Site), Options(escalation: true), CancellationToken.None);

        var won1 = Assert.IsType<TransportAttemptOutcome.Won>(outcome1);
        Assert.Equal(EffectiveTransportTier.Cffi, won1.Audit.Winner);
        Assert.Equal("win.clean", won1.Audit.WinningRuleId.Primitive.Value);
        Assert.Single(cffi.Requests);

        var persisted = await store.GetAsync(descriptor.Id, CancellationToken.None);
        Assert.Equal(EffectiveTransportTier.Cffi, persisted!.ActiveTier);
        Assert.Equal(T0.AddMinutes(30), persisted.NextProbeAtUtc!.Value.Value);

        // ---- Phase 2: probe cooldown elapses → exactly one Requests probe → clean win → de-escalate ----
        clock.Advance(TimeSpan.FromMinutes(31));
        requests.Enqueue(OkResponse());
        var pipeline2 = Pipeline(registry, cffi, store, clock);
        var outcome2 = await pipeline2.SendAsync(
            descriptor, Get(Site), Options(escalation: true), CancellationToken.None);

        var won2 = Assert.IsType<TransportAttemptOutcome.Won>(outcome2);
        Assert.Equal(EffectiveTransportTier.Requests, won2.Audit.Winner);
        Assert.Equal(2, requests.RequestCount); // probe attempt + nothing else on Requests

        var deescalated = await store.GetAsync(descriptor.Id, CancellationToken.None);
        Assert.Equal(EffectiveTransportTier.Requests, deescalated!.ActiveTier);
        Assert.Null(deescalated.NextProbeAtUtc);
    }

    [Fact]
    public async Task Auto_without_cffi_engine_degrades_to_requests_only()
    {
        var clock = new MutableTimeProvider(T0);
        var requests = new ScriptedHandler();
        requests.Enqueue(OkResponse());
        var registry = new TransportPluginRegistry(
            UnavailableCffiHttpEngine.Instance, null, _ => requests);
        var descriptor = Descriptor(new TransportRequirement(TransportTier.Auto, null, null));
        var pipeline = new SourceTransportPipeline(
            registry, UnavailableCffiHttpEngine.Instance, new GatePolicyFactory(new CountingGate()),
            clock: clock);

        var outcome = await pipeline.SendAsync(
            descriptor, Get(Site), Options(), CancellationToken.None);

        var won = Assert.IsType<TransportAttemptOutcome.Won>(outcome);
        Assert.Equal(EffectiveTransportTier.Requests, won.Audit.Winner);
        Assert.Single(requests.Requests);
    }

    private static SourceTransportPipeline Pipeline(
        TransportPluginRegistry registry,
        ICffiHttpEngine cffi,
        ITransportLadderStateStore store,
        TimeProvider clock) =>
        new(registry, cffi, new GatePolicyFactory(new CountingGate()), store, clock: clock);

    private static HttpResponseMessage ChallengeResponse()
    {
        var response = new HttpResponseMessage(HttpStatusCode.Forbidden)
        {
            Content = new StringContent("challenge"),
        };
        response.Headers.TryAddWithoutValidation("cf-mitigated", "challenge");
        return response;
    }

    private static HttpResponseMessage OkResponse() =>
        new(HttpStatusCode.OK) { Content = new StringContent("ok") };
}
