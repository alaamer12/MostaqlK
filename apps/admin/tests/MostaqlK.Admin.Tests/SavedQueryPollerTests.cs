using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using MostaqlK.Admin.Api.Platform;
using MostaqlK.Admin.Configuration;
using MostaqlK.Admin.Ingestion;
using MostaqlK.Admin.Persistence;
using MostaqlK.Admin.Services;
using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Infrastructure.Database.Schema;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Models;
using MostaqlK.Services;
using MostaqlK.Services.Pipeline;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Sources.Nafezly;
using MostaqlK.TestSupport;
using MostaqlK.TestSupport.Fakes;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Tests;

/// <summary>
/// Ring-3 coverage for <see cref="SavedQueryPoller"/>: real migrated SQLite (core +
/// ingestion + platform_api), real rate/access guards, scripted
/// <see cref="FakeSourceDiscovery"/> listings — proves due-selection, atomic claiming,
/// hit attribution, batch persistence, and failure accounting end to end.
/// </summary>
public sealed class SavedQueryPollerTests
{
    [Fact]
    public async Task Poll_DueQuery_FetchesAttributesAndSaves()
    {
        using var fixture = new PollerFixture();
        var queryId = await fixture.SeedQueryAsync(subscriberCount: 1);
        fixture.MostaqlDiscovery.ReturnSummaries(2);

        var polled = await fixture.Poller.PollDueAsync(CancellationToken.None);

        Assert.Equal(1, polled.Value);
        Assert.Equal(1, fixture.MostaqlDiscovery.CallCount.Value);

        var row = await fixture.Queries.FindByIdAsync(queryId);
        Assert.Equal("active", row!.Status);
        Assert.Equal(0, row.ConsecutiveFailures);
        Assert.Equal(2, row.ProjectCount);

        // Both surfaced projects landed in the projects table AND the hits table.
        Assert.Equal(2, await fixture.CountAsync("SELECT COUNT(*) FROM api_project_query_hits WHERE query_id = $p0;", queryId));
        Assert.True(await fixture.CountAsync("SELECT COUNT(*) FROM projects WHERE source_id = 'mostaql';") >= 2);

        // Second immediate tick: the claim stamped last_polled — nothing is due.
        Assert.Equal(0, (await fixture.Poller.PollDueAsync(CancellationToken.None)).Value);
        Assert.Equal(1, fixture.MostaqlDiscovery.CallCount.Value);
    }

    [Fact]
    public async Task Poll_ExpeditesEnrichment_ForAttributedProjects()
    {
        using var fixture = new PollerFixture();
        await fixture.SeedQueryAsync(subscriberCount: 1);
        fixture.MostaqlDiscovery.ReturnSummaries(2);

        await fixture.Poller.PollDueAsync(CancellationToken.None);

        // Subscribers wait on query hits: their enrichment items must claim ahead of the
        // normal backlog (priority = WorkPriority.Expedited) without being re-queued.
        var expedited = await fixture.CountAsync("""
            SELECT COUNT(*) FROM admin_work_items
            WHERE source_id = 'mostaql' AND kind = 'enrichment'
              AND status = 'pending' AND priority = 1;
            """);
        Assert.Equal(2, expedited);
        var untouched = await fixture.CountAsync("""
            SELECT COUNT(*) FROM admin_work_items
            WHERE source_id = 'mostaql' AND kind = 'enrichment' AND priority = 0;
            """);
        Assert.Equal(0, untouched);
    }

    [Fact]
    public async Task Poll_DisabledSource_SkipsWithoutFailureStamp()
    {
        using var fixture = new PollerFixture();
        var queryId = await fixture.SeedQueryAsync(subscriberCount: 1);
        fixture.Enablement.TrySetEnabled(MostaqlSource.Instance.Id, PlainBool.False);

        var polled = await fixture.Poller.PollDueAsync(CancellationToken.None);

        Assert.Equal(1, polled.Value); // claimed, then skipped inside PollOne
        Assert.Equal(0, fixture.MostaqlDiscovery.CallCount.Value);
        var row = await fixture.Queries.FindByIdAsync(queryId);
        Assert.Equal(0, row!.ConsecutiveFailures);
        Assert.Equal("active", row.Status);
    }

    [Fact]
    public async Task Poll_FailingDiscovery_StampsFailure_WithoutTouchingSourceError()
    {
        using var fixture = new PollerFixture();
        var queryId = await fixture.SeedQueryAsync(subscriberCount: 1);
        fixture.MostaqlDiscovery.Handler = _ => FailingDiscovery();

        await fixture.Poller.PollDueAsync(CancellationToken.None);

        var row = await fixture.Queries.FindByIdAsync(queryId);
        Assert.Equal(1, row!.ConsecutiveFailures);
        Assert.Equal("active", row.Status);
    }

    [Fact]
    public async Task Poll_NoSubscribersOrPaused_ReturnsZero()
    {
        using var fixture = new PollerFixture();
        await fixture.SeedQueryAsync(subscriberCount: 0);

        Assert.Equal(0, (await fixture.Poller.PollDueAsync(CancellationToken.None)).Value);

        fixture.Settings.SetGlobal(SettingsKeys.IsPollingActive, false);
        await fixture.SeedQueryAsync(subscriberCount: 1, query: "category=other");
        Assert.Equal(0, (await fixture.Poller.PollDueAsync(CancellationToken.None)).Value);
        Assert.Equal(0, fixture.MostaqlDiscovery.CallCount.Value);
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "test scripts a failed discovery Result; the poller under test owns the failure path")]
    private static Task<Result<IReadOnlyList<ProjectSummary>>> FailingDiscovery() =>
        Task.FromResult(Result<IReadOnlyList<ProjectSummary>>.Err(IngestionErrors.Paused()));

    private sealed class PollerFixture : IDisposable
    {
        private readonly string _directory;

        public PollerFixture()
        {
            _directory = Path.Combine(Path.GetTempPath(), "mostaqlk-tg-poller-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
            Db = TestDatabase.Create(
            [
                new CoreSchemaModule(),
                new AdminIngestionSchemaModule(),
                new AdminPlatformApiSchemaModule(),
            ]);
            Factory = Db.Factory;
            Registry = new SourceRegistry([MostaqlSource.Instance, NafezlySource.Instance]);
            Ingestion = new AdminIngestionStore(Factory, Registry);
            Ingestion.InitializeSources(Registry.All.Select(d => d.Id));
            Queries = new SavedQueryStore(Factory);
            Settings = new MemorySettingsRepository();
            foreach (var descriptor in Registry.All)
            {
                Settings.Set(descriptor.Id, SettingsKeys.MaxRequestsPerMinute, 28);
            }

            Enablement = new PlatformEnablement(Settings, Registry);
            var readiness = new SourceReadiness();
            readiness.Initialize(() => Task.CompletedTask);
            var jars = new CookieJarProvider(Registry.All);
            var cookies = new CookieStoreProvider(Registry.All, new InMemorySecretRepository(), jars);
            var options = new AdminOptions { DataRoot = _directory, HangfireWorkerCount = 1 };
            var runtimes = new SourceRuntimeCollection(
                Registry, options, Settings,
                _ => new SourceRateController(RateLimitRpm.From(PlainInt.From(28)), paceRequests: PlainBool.False));
            var signal = new IngestionWorkSignal();
            var access = new SourceAccessPolicy(Registry, cookies, readiness, Ingestion, NullLogger<SourceAccessPolicy>.Instance);

            MostaqlDiscovery = new FakeSourceDiscovery(MostaqlSource.Instance.Id);
            var nafezlyDiscovery = new FakeSourceDiscovery(NafezlySource.Instance.Id);
            Poller = new SavedQueryPoller(
                Queries, Ingestion, [MostaqlDiscovery, nafezlyDiscovery], Registry,
                runtimes, access, Enablement, Settings, signal,
                NullLogger<SavedQueryPoller>.Instance);
        }

        public TestDatabase Db { get; }
        public SqliteConnectionFactory Factory { get; }
        public SourceRegistry Registry { get; }
        public AdminIngestionStore Ingestion { get; }
        public SavedQueryStore Queries { get; }
        public MemorySettingsRepository Settings { get; }
        public PlatformEnablement Enablement { get; }
        public FakeSourceDiscovery MostaqlDiscovery { get; }
        public SavedQueryPoller Poller { get; }

        public async Task<string> SeedQueryAsync(int subscriberCount, string query = "category=design&sort=latest")
        {
            var input = new SavedQueryInput(
                SourceId.Mostaql, query, SavedQueryCanonicalizer.ComputeHash(SourceId.Mostaql, query));
            var queryId = await Queries.UpsertAsync(input, PlainBool.True, NonNegativeInt.Zero);
            if (subscriberCount > 0)
            {
                await Queries.AdjustSubscribersAsync(queryId, subscriberCount);
            }

            return queryId;
        }

        public async Task<long> CountAsync(string sql, params object[] args)
        {
            await using var connection = Factory.CreateConnection();
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            for (var i = 0; i < args.Length; i++)
            {
                command.Parameters.AddWithValue($"$p{i}", args[i]);
            }

            var result = await command.ExecuteScalarAsync();
            return Convert.ToInt64(result, CultureInfo.InvariantCulture);
        }

        public void Dispose() => Db.Dispose();
    }
}
