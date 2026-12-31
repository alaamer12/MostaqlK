using System.Net;
using System.Text;
using Dapper;
using Microsoft.Extensions.Time.Testing;
using MostaqlK.Core.FlowControl;
using MostaqlK.Core.Languages;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Buffers;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Infrastructure.Http.Transport;
using MostaqlK.Services.FlowControl;
using MostaqlK.Services.Pipeline.WorkerPool;
using MostaqlK.TestSupport.Generators;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Engine.Tests;

/// <summary>
/// Ring 1/2 — ADR-0024 v2.1 Deterministic Simulation &amp; Torture Test Suites (<c>DST-1..DST-4</c>,
/// <c>DST-6</c>, <c>DST-8</c>, <c>DST-9</c>). Uses <see cref="FakeTimeProvider"/> and No-String Rule
/// generators from <see cref="FlowControlGenerators"/>.
/// </summary>
public sealed class FlowControlDstTests
{
    [Fact]
    public void DST1_FourSource_10000Tick_ZeroStarvation_And_DiscoveryIsolation()
    {
        var clock = new FakeTimeProvider(FlowControlGenerators.FixedOriginUtc.Value);
        var sources = FlowControlGenerators.AllFourSources();
        var scheduler = new FrontierScheduler<SourceId>();
        var discoveryValves = new Dictionary<SourceId, GcraValve>();
        var workValves = new Dictionary<SourceId, GcraValve>();
        var admitted = sources.ToDictionary(s => s.Id, _ => 0);

        foreach (var source in sources)
        {
            var profile = source.TrafficProfile;
            scheduler.RegisterTributary(source.Id, profile.InitialWeight, profile.MaxConcurrency);
            discoveryValves[source.Id] = new GcraValve(
                NonNegativeDouble.From(PlainDouble.From(1.0)),
                profile.MinWireSpacingAdminMs,
                PositiveInt.From(PlainInt.From(1)));
            workValves[source.Id] = new GcraValve(
                NonNegativeDouble.From(PlainDouble.From(source.DefaultRequestsPerMinute.Primitive.Value)),
                profile.MinWireSpacingAdminMs,
                profile.BurstAllowance);
        }

        for (var tick = 0; tick < 10_000; tick++)
        {
            var now = UtcInstant.From(clock.GetUtcNow());
            foreach (var source in sources)
            {
                // Fire Discovery periodically without touching WorkValve's 60s clock.
                if (tick % 60 == 0)
                {
                    _ = discoveryValves[source.Id].TryAcquire(now, PositiveInt.From(PlainInt.From(1)));
                }

                var nextReady = workValves[source.Id].PeekNextReadyAtUtc(now);
                scheduler.UpdateReadiness(source.Id, PlainBool.True, PlainBool.True, nextReady, source.TrafficProfile.MaxConcurrency);
            }

            var verdict = scheduler.SelectNext(now, ResourcePressureLevel.Normal);
            verdict.Match(
                dispatch =>
                {
                    var acquired = workValves[dispatch.Key].TryAcquire(now, PositiveInt.From(PlainInt.From(1)));
                    acquired.Match(
                        _ => admitted[dispatch.Key]++,
                        _ => { });
                },
                _ => { },
                _ => { },
                _ => { });

            clock.Advance(TimeSpan.FromSeconds(1));
        }

        foreach (var source in sources)
        {
            Assert.True(admitted[source.Id] > 0, $"Source '{source.Id}' was starved across 10,000 simulated seconds.");
        }
    }

    [Fact]
    public void DST2_DualLoop_AntiOscillation_Deadband_And_MostaqlNonZeroFloor()
    {
        var clock = new FakeTimeProvider(FlowControlGenerators.FixedOriginUtc.Value);
        var governor = new DualLoopGradient2AimdGovernor();
        var controller = new DualLoopAdaptiveController(
            governor,
            NonNegativeDouble.From(PlainDouble.From(2.0)),
            NonNegativeDouble.From(PlainDouble.From(60.0)),
            NonNegativeDouble.From(PlainDouble.From(0.5)),
            ConcurrencyPermitCount.From(PlainInt.From(2)),
            ConcurrencyPermitCount.From(PlainInt.From(4)));

        // Seed baseline RTT.
        controller.RecordSuccess(UtcInstant.From(clock.GetUtcNow()), NonNegativeLong.From(PlainLong.From(500)));
        var initial = controller.Evaluate(UtcInstant.From(clock.GetUtcNow()), ResourcePressureLevel.Normal);

        // Sinusoidal +/- 10% jitter stays strictly inside [0.85, 1.15] deadband -> zero flips.
        for (var i = 0; i < 12; i++)
        {
            clock.Advance(TimeSpan.FromSeconds(10));
            var sampleMs = i % 2 == 0 ? 540L : 460L;
            controller.RecordSuccess(UtcInstant.From(clock.GetUtcNow()), NonNegativeLong.From(PlainLong.From(sampleMs)));
            var decision = controller.Evaluate(UtcInstant.From(clock.GetUtcNow()), ResourcePressureLevel.Normal);
            Assert.Equal(initial.EffectiveConcurrency, decision.EffectiveConcurrency);
            Assert.Equal(initial.EffectiveWorkRpm.Value, decision.EffectiveWorkRpm.Value, 3);
        }

        // Single 429 on 2 RPM source must retain >= 0.5 RPM floor and honor Retry-After.
        var retryAfter = UtcInstant.From(clock.GetUtcNow().AddSeconds(120));
        controller.RecordFailure(UtcInstant.From(clock.GetUtcNow()), PlainBool.True, retryAfter);
        var after429 = controller.Evaluate(UtcInstant.From(clock.GetUtcNow()), ResourcePressureLevel.Normal);

        Assert.True(after429.EffectiveWorkRpm.Value >= 0.5, $"Work RPM dropped below floor: {after429.EffectiveWorkRpm.Value}");
        Assert.Equal(1, after429.EffectiveConcurrency.Primitive.Value);
        Assert.Equal(FlowReasonCode.RetryAfter, after429.Reason);
        Assert.Equal(retryAfter, after429.BackoffUntilUtc);
    }

    [Fact]
    public void DST3_HtbCreditPool_And_LoopB_PressureHysteresis()
    {
        var clock = new FakeTimeProvider(FlowControlGenerators.FixedOriginUtc.Value);
        var pool = new HtbCreditPool<SourceId>(FlowCreditCount.From(PlainInt.From(4)));
        var s1 = FlowControlGenerators.MostaqlLike().Id;
        var s2 = FlowControlGenerators.ElharefaLike().Id;
        pool.RegisterTributary(s1, FlowCreditCount.One, FlowCreditCount.From(PlainInt.From(4)));
        pool.RegisterTributary(s2, FlowCreditCount.One, FlowCreditCount.From(PlainInt.From(4)));

        // Soft pressure freezes Cold lane and halves floating pool, but preserves minShare = 1.
        Assert.True(pool.TryAcquire(s1, FlowCreditCount.One, ResourcePressureLevel.Soft, out var tok1));
        Assert.True(pool.TryAcquire(s2, FlowCreditCount.One, ResourcePressureLevel.Soft, out var tok2));
        pool.Release(s1, tok1);
        pool.Release(s2, tok2);

        // Hard pressure blocks all new dispatches and schedules a 5s timed wake.
        Assert.False(pool.TryAcquire(s1, FlowCreditCount.One, ResourcePressureLevel.Hard, out _));
        var scheduler = new FrontierScheduler<SourceId>();
        scheduler.RegisterTributary(s1, TributaryWeight.Default, ConcurrencyPermitCount.From(PlainInt.From(2)));
        var now = UtcInstant.From(clock.GetUtcNow());
        var verdict = scheduler.SelectNext(now, ResourcePressureLevel.Hard);
        verdict.Match(
            _ => Assert.Fail("Hard pressure must not dispatch."),
            wait => Assert.Equal(now.Value.AddSeconds(5), wait.WakeAtUtc.Value),
            _ => Assert.Fail("Hard pressure must return timed WaitUntil, not Idle."),
            _ => Assert.Fail("Hard pressure must not shed here."));
    }

    [Fact]
    public async Task DST4_SqliteWriteBarrier_16Writers_8Readers_And_SingleRowFaultIsolation()
    {
        var tempDb = Path.Combine(Path.GetTempPath(), $"mostaqlk-dst4-{Guid.NewGuid():N}.db");
        try
        {
            var factory = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(tempDb)), ensureSchema: false);
            var barrier = factory.GetWriteBarrier(maxBatchSize: 16, flushWindowMs: 15);
            await barrier.ExecuteImmediateAsync(async (ctx, ct) =>
            {
                await ctx.Connection.ExecuteAsync(new CommandDefinition(
                    "CREATE TABLE IF NOT EXISTS dst_items (id INTEGER PRIMARY KEY, val TEXT NOT NULL UNIQUE);",
                    transaction: ctx.Transaction, cancellationToken: ct));
                return 0;
            });

            // 16 concurrent writers + 8 concurrent readers -> 0 SQLITE_BUSY, 0 lost rows.
            var writers = Enumerable.Range(1, 16).Select(i => barrier.EnqueueCoalescedAsync(async (ctx, ct) =>
            {
                await ctx.Connection.ExecuteAsync(new CommandDefinition(
                    "INSERT INTO dst_items (id, val) VALUES (@id, @val);",
                    new { id = i, val = $"row-{i}" }, transaction: ctx.Transaction, cancellationToken: ct));
                return i;
            })).ToArray();

            var readers = Enumerable.Range(1, 8).Select(_ => Task.Run(async () =>
            {
                using var conn = factory.CreateConnection();
                return await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dst_items;");
            })).ToArray();

            await Task.WhenAll(writers);
            await Task.WhenAll(readers);

            // Inject 1 duplicate-key bad row inside a batch with valid siblings -> only bad row fails!
            var good1 = barrier.EnqueueCoalescedAsync(async (ctx, ct) =>
            {
                await ctx.Connection.ExecuteAsync(new CommandDefinition(
                    "INSERT INTO dst_items (id, val) VALUES (101, 'good-101');",
                    transaction: ctx.Transaction, cancellationToken: ct));
                return true;
            });
            var bad = barrier.EnqueueCoalescedAsync(async (ctx, ct) =>
            {
                await ctx.Connection.ExecuteAsync(new CommandDefinition(
                    "INSERT INTO dst_items (id, val) VALUES (102, 'row-1');", // UNIQUE violation!
                    transaction: ctx.Transaction, cancellationToken: ct));
                return true;
            });
            var good2 = barrier.EnqueueCoalescedAsync(async (ctx, ct) =>
            {
                await ctx.Connection.ExecuteAsync(new CommandDefinition(
                    "INSERT INTO dst_items (id, val) VALUES (103, 'good-103');",
                    transaction: ctx.Transaction, cancellationToken: ct));
                return true;
            });

            Assert.True(await good1);
            await Assert.ThrowsAnyAsync<Exception>(async () => await bad);
            Assert.True(await good2);

            using var verifyConn = factory.CreateConnection();
            var total = await verifyConn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dst_items;");
            Assert.Equal(18, total);
        }
        finally
        {
            foreach (var suffix in new[] { "", "-wal", "-shm" })
            {
                var p = tempDb + suffix;
                if (File.Exists(p))
                {
                    try { File.Delete(p); } catch { /* best-effort temp cleanup */ }
                }
            }
        }
    }

    [Fact]
    public void DST6_DelayWheel_CapacityOverflow_Returns_FLW008()
    {
        var wheel = new DelayWheel<int>(PositiveInt.From(PlainInt.From(2)));
        var now = FlowControlGenerators.FixedOriginUtc;
        Assert.True(wheel.Schedule(1, UtcInstant.From(now.Value.AddSeconds(10))).IsOk.Value);
        Assert.True(wheel.Schedule(2, UtcInstant.From(now.Value.AddSeconds(20))).IsOk.Value);

        var overflow = wheel.Schedule(3, UtcInstant.From(now.Value.AddSeconds(30)));
        Assert.True(overflow.IsError.Value);
        Assert.Equal("FLW-008", overflow.Error.Code.Value);

        var due = wheel.DrainDue(UtcInstant.From(now.Value.AddSeconds(15)));
        Assert.Single(due);
        Assert.Equal(1, due[0]);
    }

    [Fact]
    public void DST8_LanguageKeys_BiDiIsolation_And_PushTokenRedaction()
    {
        var token = FlowControlGenerators.SyntheticPushToken(1);
        Assert.Equal("[REDACTED]", token.ToString());
        Assert.NotEqual("[REDACTED]", token.ExposeSecretForBoundary().Value);

        string[] requiredKeys =
        [
            "flow.err.invalid_bound",
            "flow.err.duplicate_tributary",
            "flow.err.credits_exhausted",
            "flow.err.codel_shed",
            "flow.err.write_barrier_timeout",
            "flow.err.rate_limited_backoff",
            "flow.err.transport_disallowed",
            "flow.err.delay_wheel_full",
            "flow.err.mobile_quota_exhausted",
            "flow.err.cloud_push_unavailable",
            "mobile.sync.local_label",
            "mobile.sync.cloud_label",
            "mobile.sync.cloud_offline",
            "mobile.sync.temp_local_action",
            "notification.channel.monitoring",
            "notification.channel.projects",
            "notification.channel.projects_critical",
            "notification.monitoring.running",
            "notification.monitoring.stop",
        ];

        foreach (var rawKey in requiredKeys)
        {
            var key = LabelKey.From(PlainString.From(rawKey));
            Assert.True(BuiltInLanguagePacks.EnglishLanguagePack.Labels.ContainsKey(key), $"Missing en label: {rawKey}");
            Assert.True(BuiltInLanguagePacks.ArabicLanguagePack.Labels.ContainsKey(key), $"Missing ar label: {rawKey}");
        }

        var cloudAr = BuiltInLanguagePacks.ArabicLanguagePack.Labels[LabelKey.From(PlainString.From("mobile.sync.cloud_label"))].Value;
        Assert.Contains("\u206824/7\u2069", cloudAr, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DST9_Q4_LibraryTrio_Caching304_PooledStream_And_HandlerReuse()
    {
        // 1. PooledStreamFactory returns reusable MemoryStream without failing on > 1MB payload.
        using (var stream = PooledStreamFactory.GetStream("dst9"))
        {
            var chunk = new byte[128 * 1024];
            for (var i = 0; i < 10; i++)
            {
                await stream.WriteAsync(chunk);
            }
            Assert.Equal(10 * 128 * 1024, stream.Length);
        }

        // 2. Meziantou RFC 9111 handler respects ETag / 304 Not Modified deterministically with FakeTimeProvider.
        var clock = new FakeTimeProvider(FlowControlGenerators.FixedOriginUtc.Value);
        var wireCalls = 0;
        var stub = new StubHttpHandler(req =>
        {
            wireCalls++;
            if (req.Headers.IfNoneMatch.Any(t => t.Tag == "\"v1\""))
            {
                return new HttpResponseMessage(HttpStatusCode.NotModified);
            }

            var resp = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"ok\":true}", Encoding.UTF8, "application/json"),
            };
            resp.Headers.ETag = new System.Net.Http.Headers.EntityTagHeaderValue("\"v1\"");
            resp.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { MaxAge = TimeSpan.FromSeconds(10) };
            return resp;
        });

        using var cachedHandler = InternalApiHttpClientBuilder.CreateCachedHandler(stub, clock);
        using var client = new HttpClient(cachedHandler) { BaseAddress = new Uri(InertUrlGenerator.Root) };
        var r1 = await client.GetStringAsync("/api/v1/sources");
        var r2 = await client.GetStringAsync("/api/v1/sources");
        Assert.Equal(r1, r2);
        Assert.Equal(1, wireCalls); // served fresh from RFC 9111 cache

        clock.Advance(TimeSpan.FromSeconds(15));
        var r3 = await client.GetStringAsync("/api/v1/sources");
        Assert.Equal(r1, r3);
        Assert.Equal(2, wireCalls); // revalidated via If-None-Match -> 304 Not Modified

        // 3. HandlerBackedCffiHttpEngine reuses one handler factory instance across multiple calls (FLW-W10).
        var factoryInvocations = 0;
        await using var engine = new HandlerBackedCffiHttpEngine(
            () =>
            {
                factoryInvocations++;
                return new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("ok", Encoding.UTF8, "text/plain"),
                });
            },
            [ImpersonationProfile.ChromeLatest]);

        var req1 = new TransportSendRequest(
            HttpMethod.Get,
            new Uri(InertUrlGenerator.DetailPage(1)),
            [],
            null,
            TimeSpan.FromSeconds(5),
            PositiveLong.From(PlainLong.From(1024)));
        var req2 = req1 with { Url = new Uri(InertUrlGenerator.DetailPage(2)) };

        Assert.True((await engine.SendAsync(FlowControlGenerators.MostaqlLike(), req1, ImpersonationProfile.ChromeLatest, CancellationToken.None)).IsOk.Value);
        Assert.True((await engine.SendAsync(FlowControlGenerators.MostaqlLike(), req2, ImpersonationProfile.ChromeLatest, CancellationToken.None)).IsOk.Value);
        Assert.Equal(1, factoryInvocations);
    }

    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}
