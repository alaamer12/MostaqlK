using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Core.Transport;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Infrastructure.Http.Transport;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.Types.Shapes;
using static MostaqlK.Engine.Tests.TransportTestStubs;

namespace MostaqlK.Engine.Tests;

/// <summary>
/// Ring 2 — contract-verified fakes through the real <see cref="SourceTransportPipeline"/>:
/// SSRF (<c>TR-007</c>), HTTPS-downgrade block, the ≤3 redirect cap, per-hop
/// <see cref="ISourceRequestGate"/> acquisition, and sliced per-attempt deadlines.
/// </summary>
public sealed class TransportPipelineContractTests
{
    private static readonly Uri Site = new("https://mostaql.com/project/1");

    // The registry resolves Requests plugins itself — inject the scripted plugin through a
    // Custom contribution instead so the pipeline exercises the same dispatch path.
    private static SourceTransportPipeline PipelineWith(
        ScriptedPlugin plugin,
        IHttpClientPolicyFactory? policies = null) =>
        new(new TransportPluginRegistry(UnavailableCffiHttpEngine.Instance,
                [new SingleContribution(plugin)]),
            UnavailableCffiHttpEngine.Instance,
            policies ?? new GatePolicyFactory(new CountingGate()));

    [Fact]
    public async Task Approved_redirect_chain_wins_and_gate_runs_per_hop()
    {
        var plugin = new ScriptedPlugin(
        [
            Result<TransportSendResponse>.Ok(Redirect("/next")),
            Result<TransportSendResponse>.Ok(Ok()),
        ]);
        var gate = new CountingGate();
        var descriptor = Descriptor(new TransportRequirement(
            TransportTier.Custom, null,
            TransportPluginKey.From(PlainString.From("test.scripted"))));
        var pipeline = PipelineWith(plugin, new GatePolicyFactory(gate));

        var outcome = await pipeline.SendAsync(descriptor, Get(Site), Options(), CancellationToken.None);

        var won = Assert.IsType<TransportAttemptOutcome.Won>(outcome);
        Assert.Equal(2, plugin.Requests.Count);
        Assert.Equal(new Uri("https://mostaql.com/next"), plugin.Requests[1].Url);
        Assert.Equal(2, gate.WaitCount);
        Assert.Equal(200, won.Response.Status.Primitive.Value);
    }

    [Fact]
    public async Task Redirect_to_private_ip_is_security_violation_TR007()
    {
        var plugin = new ScriptedPlugin(
            [Result<TransportSendResponse>.Ok(Redirect("https://127.0.0.1/internal"))]);
        var descriptor = Descriptor(CustomReq());
        var pipeline = PipelineWith(plugin);

        var outcome = await pipeline.SendAsync(
            descriptor, Get(Site), Options(_ => true), CancellationToken.None);

        var exhausted = Assert.IsType<TransportAttemptOutcome.Exhausted>(outcome);
        Assert.Equal("TR-007", exhausted.LastError.Code.Value);
        Assert.Single(plugin.Requests); // denied before the second hop
    }

    [Fact]
    public async Task Https_to_http_downgrade_is_blocked()
    {
        var plugin = new ScriptedPlugin(
            [Result<TransportSendResponse>.Ok(Redirect("http://mostaql.com/downgrade"))]);
        var descriptor = Descriptor(CustomReq());
        var pipeline = PipelineWith(plugin);

        var outcome = await pipeline.SendAsync(
            descriptor, Get(Site), Options(), CancellationToken.None);

        var exhausted = Assert.IsType<TransportAttemptOutcome.Exhausted>(outcome);
        Assert.Equal("TR-007", exhausted.LastError.Code.Value);
        Assert.Single(plugin.Requests);
    }

    [Fact]
    public async Task Redirect_to_unapproved_host_is_blocked()
    {
        var plugin = new ScriptedPlugin(
            [Result<TransportSendResponse>.Ok(Redirect("https://evil.example/x"))]);
        var descriptor = Descriptor(CustomReq());
        var pipeline = PipelineWith(plugin);

        var outcome = await pipeline.SendAsync(
            descriptor, Get(Site), Options(), CancellationToken.None);

        var exhausted = Assert.IsType<TransportAttemptOutcome.Exhausted>(outcome);
        Assert.Equal("TR-007", exhausted.LastError.Code.Value);
        Assert.Single(plugin.Requests);
    }

    [Fact]
    public async Task Redirect_cap_allows_at_most_three_followed_hops()
    {
        // Every response redirects again — the 4th send must hit the cap.
        var plugin = new ScriptedPlugin(Enumerable.Range(0, 8).Select(_ =>
            Result<TransportSendResponse>.Ok(Redirect("/hop"))));
        var descriptor = Descriptor(CustomReq());
        var pipeline = PipelineWith(plugin);

        var outcome = await pipeline.SendAsync(
            descriptor, Get(Site), Options(), CancellationToken.None);

        var exhausted = Assert.IsType<TransportAttemptOutcome.Exhausted>(outcome);
        Assert.Equal("TR-007", exhausted.LastError.Code.Value);
        Assert.Equal(4, plugin.Requests.Count); // initial + 3 followed redirects
    }

    [Fact]
    public async Task Per_attempt_timeout_is_sliced_to_remaining_budget()
    {
        var plugin = new ScriptedPlugin([Result<TransportSendResponse>.Ok(Ok())]);
        var descriptor = Descriptor(CustomReq());
        var pipeline = PipelineWith(plugin);

        await pipeline.SendAsync(
            descriptor, Get(Site, TimeSpan.FromSeconds(30)), Options(budgetMs: 500), CancellationToken.None);

        var sent = Assert.Single(plugin.Requests);
        Assert.True(sent.Timeout < TimeSpan.FromSeconds(30),
            $"Expected sliced timeout, got {sent.Timeout}");
        Assert.True(sent.Timeout <= TimeSpan.FromMilliseconds(600),
            $"Timeout {sent.Timeout} exceeded the 500ms budget window");
    }

    [Fact]
    public async Task Waf_mint_merges_cookie_instead_of_replacing_session()
    {
        var plugin = new ScriptedPlugin(
        [
            Result<TransportSendResponse>.Err(HttpErrors.WafChallenge(
                HttpUrl.From(PlainString.From(Site.AbsoluteUri)),
                HttpStatusCodeValue.From(PlainInt.From(202)),
                NonEmptyString.From(PlainString.From("test")))),
            Result<TransportSendResponse>.Ok(Ok()),
        ]);
        var descriptor = Descriptor(CustomReq());
        var pipeline = new SourceTransportPipeline(
            new TransportPluginRegistry(UnavailableCffiHttpEngine.Instance, [new SingleContribution(plugin)]),
            UnavailableCffiHttpEngine.Instance,
            new GatePolicyFactory(new CountingGate()),
            wafTokenProvider: new FixedWafTokenProvider("waf_token=fresh123"));

        var request = Get(Site) with
        {
            Headers = [new KeyValuePair<string, string>("Cookie", "session=abc; other=1")],
        };
        var outcome = await pipeline.SendAsync(descriptor, request, Options(), CancellationToken.None);

        Assert.IsType<TransportAttemptOutcome.Won>(outcome);
        Assert.Equal(2, plugin.Requests.Count);
        var cookie = plugin.Requests[1].Headers
            .First(pair => pair.Key.Equals("Cookie", StringComparison.OrdinalIgnoreCase)).Value;
        Assert.Contains("session=abc", cookie);
        Assert.Contains("other=1", cookie);
        Assert.Contains("waf_token=fresh123", cookie);
    }

    private static TransportRequirement CustomReq() =>
        new(TransportTier.Custom, null,
            TransportPluginKey.From(PlainString.From("test.scripted")));

    private sealed class SingleContribution(ITransportPlugin plugin) : ISourceTransportContribution
    {
        public TransportPluginKey Key => TransportPluginKey.From(PlainString.From("test.scripted"));

        public ITransportPlugin CreatePlugin(ISourceDescriptor descriptor) => plugin;
    }
}
