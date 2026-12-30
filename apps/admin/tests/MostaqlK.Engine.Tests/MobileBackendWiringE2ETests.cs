using System.Collections.Concurrent;
using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Storage;
using MostaqlK.Core;
using MostaqlK.Core.Authority;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Infrastructure.Database.Schema;
using MostaqlK.Infrastructure.Database.SearchIndex;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Infrastructure.Security;
using MostaqlK.Models;
using MostaqlK.Runtime.Authority;
using MostaqlK.Services;
using MostaqlK.Services.Background;
using MostaqlK.Services.Onboarding;
using MostaqlK.Services.Pipeline;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Sources.Nafezly;
using MostaqlK.TestSupport;
using MostaqlK.TestSupport.Generators;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Engine.Tests;

/// <summary>
/// E2E-01..E2E-14 — headless service-boundary end-to-end suite (mobile-backend-wiring-plan
/// §4.2, Ring R3). Every test drives the FINAL entrypoint function a mobile screen/button calls
/// against the real managed collaborators a phone runs — real SQLite v14 (<see cref="TestDatabase"/>),
/// real <see cref="SourcePipelineFactory"/> + orchestrator + poll/worker loops, real
/// <see cref="SourceFeedStore"/>, <see cref="FtsQueryService"/>, <see cref="NotificationGrouper"/>,
/// <see cref="PlatformEnablement"/>, <see cref="CookieStoreProvider"/> and the real repositories —
/// with fakes ONLY at unmanaged external ports (<see cref="FakeSourceDiscovery"/>,
/// <see cref="FakeSourceEnrichment"/>, <see cref="MemorySettingsRepository"/>,
/// <see cref="RecordingNotificationSender"/>). No Appium: the same C# functions the UI invokes are
/// invoked directly. All tests are offline-deterministic (Polling + TCS, no timing sleeps except
/// the single bounded negative-assertion settle used by RX-08's precedent).
/// </summary>
public sealed class MobileBackendWiringE2ETests
{
    private static readonly TimeSpan Generous = TimeSpan.FromSeconds(30);

    /// <summary>For polls awaiting a full pipeline round-trip (discover → enrich → notify →
    /// feed publish). Under the gate's parallel suite load the worker drain alone can exceed
    /// <see cref="Generous"/>; still bounded so a real hang fails, not stalls.</summary>
    private static readonly TimeSpan Patient = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(25);

    private static PositiveInt P(int value) => PositiveInt.From(PlainInt.From(value));
    private static NonNegativeInt N(int value) => NonNegativeInt.From(PlainInt.From(value));
    private static SourceProjectId Key(SourceId source, ProjectSummary summary) => new(source, summary.ProjectId);

    private static async Task<long> ScalarAsync(SqliteConnectionFactory db, string sql)
    {
        using var connection = db.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        var result = await command.ExecuteScalarAsync().ConfigureAwait(false);
        return result is null or DBNull ? 0 : Convert.ToInt64(result, CultureInfo.InvariantCulture);
    }

    private static async Task ExecAsync(SqliteConnectionFactory db, string sql)
    {
        using var connection = db.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private static async Task<string?> ScalarTextAsync(SqliteConnectionFactory db, string sql)
    {
        using var connection = db.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        var result = await command.ExecuteScalarAsync().ConfigureAwait(false);
        return result is null or DBNull ? null : Convert.ToString(result);
    }

    // ------------------------------------------------------------------
    // E2E-01 — historical upgrade and fresh bootstrap produce identical schema
    // ------------------------------------------------------------------
    [Fact]
    public async Task SchemaV14_UpgradeFromV13_AndFreshBootstrap_MatchExactly()
    {
        await AssertUpgradeMatchesBootstrapAsync(fromVersion: 13);
    }

    /// <summary>
    /// v15 (ADR-0022 attribute tables) must apply cleanly on top of a real v14
    /// database and converge to the same schema a fresh bootstrap produces.
    /// </summary>
    [Fact]
    public async Task SchemaV15_UpgradeFromV14_AndFreshBootstrap_MatchExactly()
    {
        await AssertUpgradeMatchesBootstrapAsync(fromVersion: 14);
    }

    private static async Task AssertUpgradeMatchesBootstrapAsync(int fromVersion)
    {
        // Fresh bootstrap path (what a new install gets).
        using var fresh = TestDatabase.Core();
        HashSet<string> freshObjects;
        await using (var connection = fresh.Factory.CreateConnection())
        {
            freshObjects = SchemaObjects(connection);
        }

        // Upgrade path: replay the real historical migration chain through
        // <paramref name="fromVersion"/> on an empty database, stamp
        // user_version back, then run the real EnsureSchema — the same call app
        // boot makes — which applies every migration after it.
        string upgradedPath = Path.Combine(
            Path.GetTempPath(), $"mostaqlk-e2e-v{fromVersion}-{Guid.NewGuid():N}.db");
        try
        {
            await BuildDatabaseAtVersionAsync(upgradedPath, fromVersion);
            var upgradedFactory = new SqliteConnectionFactory(
                FilePathBrand.From(PlainString.From(upgradedPath)), ensureSchema: false);
            HashSet<string> upgradedObjects;
            long userVersion;
            await using (var connection = upgradedFactory.CreateConnection())
            {
                SqliteConnectionFactory.EnsureSchema(connection, [new CoreSchemaModule()]);
                upgradedObjects = SchemaObjects(connection);
                using var versionCommand = connection.CreateCommand();
                versionCommand.CommandText = "PRAGMA user_version;";
                userVersion = (long)(versionCommand.ExecuteScalar() ?? 0L);

                using var fkCommand = connection.CreateCommand();
                fkCommand.CommandText = "PRAGMA foreign_key_check;";
                using var reader = fkCommand.ExecuteReader();
                Assert.False(reader.HasRows, $"foreign_key_check reported violations after v{fromVersion} upgrade.");
            }

            Assert.Equal(SqliteConnectionFactory.CurrentSchemaVersion, userVersion);
            Assert.True(freshObjects.SetEquals(upgradedObjects),
                "Bootstrap and migrated schemas diverged. Only-in-bootstrap: " +
                string.Join(", ", freshObjects.Except(upgradedObjects, StringComparer.Ordinal)) +
                " | Only-in-upgrade: " + string.Join(", ", upgradedObjects.Except(freshObjects, StringComparer.Ordinal)));
            Assert.Contains("table|project_read_state", freshObjects);
            Assert.Contains("table|user_profile_missing_fields", freshObjects);
            Assert.Contains("table|project_attributes", freshObjects);
            Assert.Contains("table|owner_attributes", freshObjects);
            Assert.Contains("table|source_attribute_definitions", freshObjects);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            foreach (var suffix in new[] { "", "-wal", "-shm", "-journal" })
            {
                var path = upgradedPath + suffix;
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
        }
    }

    /// <summary>
    /// Replays the numbered migration scripts through <paramref name="version"/> on an
    /// empty database so the upgrade path under test is the real historical chain,
    /// not a hand-trimmed bootstrap copy.
    /// </summary>
    private static async Task BuildDatabaseAtVersionAsync(string dbPath, int version)
    {
        if (File.Exists(dbPath))
        {
            File.Delete(dbPath);
        }

        var module = new CoreSchemaModule();
        await using var connection = new SqliteConnection(
            new SqliteConnectionStringBuilder { DataSource = dbPath }.ToString());
        await connection.OpenAsync().ConfigureAwait(false);
        foreach (var step in module.Migrations
                     .Where(m => m.Version.Value <= version)
                     .OrderBy(m => m.Version.Value))
        {
            using var command = connection.CreateCommand();
            command.CommandText = step.Sql.Value;
            await command.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        using (var versionCommand = connection.CreateCommand())
        {
            versionCommand.CommandText = $"PRAGMA user_version = {version};";
            await versionCommand.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }

    private static HashSet<string> SchemaObjects(SqliteConnection connection)
    {
        var objects = new HashSet<string>(StringComparer.Ordinal);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT type || '|' || name FROM sqlite_master WHERE name NOT LIKE 'sqlite_%';";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            objects.Add(reader.GetString(0));
        }

        return objects;
    }

    // ------------------------------------------------------------------
    // E2E-02 — PollOnceAsync → WorkerPool → feed store, backlog drained
    // ------------------------------------------------------------------
    [Fact]
    public async Task PollAndEnrich_FullPipeline_PersistsAndRefreshesFeedStore()
    {
        await using var h = MobileE2EHarness.Create();
        var mostaql = SourceId.Mostaql;

        // Gate enrichment so the pending+backlog state is observable deterministically.
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Inner.MostaqlEnrichment.Handler = async (key, _) =>
        {
            await release.Task.ConfigureAwait(false);
            return Result<ProjectDetails>.Ok(EnrichmentDetailsGenerator.Enriched(key.Source, key.ProjectId));
        };
        h.Inner.MostaqlDiscovery.ReturnSummaries(2);

        var pipeline = h.Inner.Orchestrator.For(mostaql);
        Assert.True((await pipeline.Poll.PollOnceAsync()).IsOk.Value);

        // Discovery committed summaries + backlog rows; feed store reflects pending rows.
        await Polling.PollUntilAsync(
            () => h.Inner.FeedStore.Peek(mostaql)?.Items.Count == 2,
            Generous, Tick);
        Assert.Equal(2, await ScalarAsync(h.Db,
            $"SELECT COUNT(*) FROM discovery_backlog WHERE source_id = '{mostaql}';"));

        var pending = await h.Inner.Projects.GetRecentAsync(mostaql, P(10));
        Assert.Equal(2, pending.Value.Count);
        Assert.All(pending.Value, s => Assert.Equal(EnrichmentStatus.Pending, s.EnrichmentStatus));

        release.SetResult();
        // Enriched is a mid-flight proxy: the worker commits the status inside ProcessAsync,
        // then still persists bidders/notifies before RunAsync removes the backlog row. Wait for
        // the terminal condition (backlog drained) so the asserts below cannot race the tail.
        await Polling.PollUntilAsync(
            async () => h.Inner.FeedStore.Peek(mostaql)?.Items.All(
                    i => i.Summary?.EnrichmentStatus == EnrichmentStatus.Enriched) == true
                && await ScalarAsync(h.Db,
                    $"SELECT COUNT(*) FROM discovery_backlog WHERE source_id = '{mostaql}';") == 0,
            Generous, Tick);

        // Backlog rows removed on success; details + owner persisted.
        Assert.Equal(0, await ScalarAsync(h.Db,
            $"SELECT COUNT(*) FROM discovery_backlog WHERE source_id = '{mostaql}';"));
        var identity = Key(mostaql, pending.Value[0]);
        var details = await h.Inner.Projects.GetDetailsAsync(identity);
        Assert.True(details.IsOk.Value);
        Assert.Equal(EnrichmentStatus.Enriched, details.Value!.EnrichmentStatus);
        Assert.False(string.IsNullOrWhiteSpace(details.Value.Owner.Name.Value));

        var snapshot = h.Inner.FeedStore.Peek(mostaql);
        Assert.NotNull(snapshot);
        Assert.Equal(2, snapshot.Counts.Tracked.Value);
        Assert.Equal(2, snapshot.Counts.Unread.Value);
        Assert.All(snapshot.Items, i => Assert.Equal(FeedRowState.Confirmed, i.State));
    }

    // ------------------------------------------------------------------
    // E2E-03 — saved projects survive the top-100 recency window; ClearAll is atomic
    // ------------------------------------------------------------------
    [Fact]
    public async Task SavedProjects_PersistsBeyondTop100_AndSyncsOnClearAll()
    {
        await using var h = MobileE2EHarness.Create();
        var mostaql = SourceId.Mostaql;

        var bookmarked = ProjectGenerator.Summary(mostaql);
        Assert.True((await h.Inner.Projects.InsertSummaryAsync(bookmarked)).IsOk.Value);
        var bookmarkId = Key(mostaql, bookmarked);
        Assert.True((await h.Saved.SetSavedAsync(bookmarkId, PlainBool.True)).IsOk.Value);

        // 120 newer projects push the bookmark far past any recency page.
        foreach (var _ in Enumerable.Range(0, 120))
        {
            Assert.True((await h.Inner.Projects.InsertSummaryAsync(ProjectGenerator.Summary(mostaql))).IsOk.Value);
        }

        var saved = await h.Saved.GetSavedSummariesAsync(mostaql);
        Assert.True(saved.IsOk.Value);
        Assert.Contains(saved.Value, s => s.ProjectId == bookmarked.ProjectId);
        var count = await h.Saved.CountSavedAsync();
        Assert.Equal(1, count.Value.Value);

        Assert.True((await h.Inner.Projects.ClearAllAsync()).IsOk.Value);

        foreach (var table in new[] { "saved_projects", "projects", "discovery_backlog", "owners", "performers", "project_bidders" })
        {
            Assert.Equal(0, await ScalarAsync(h.Db, $"SELECT COUNT(*) FROM {table};"));
        }

        var afterClear = await h.Saved.GetSavedSummariesAsync(mostaql);
        Assert.True(afterClear.IsOk.Value);
        Assert.Empty(afterClear.Value);
    }

    // ------------------------------------------------------------------
    // E2E-04 — global + per-source settings clamp and propagate to live pipelines
    // ------------------------------------------------------------------
    [Fact]
    public async Task Settings_GlobalAndPerSource_ClampAndPropagateLive()
    {
        await using var h = MobileE2EHarness.Create();
        var mostaql = SourceId.Mostaql;
        var nafezly = NafezlySource.Instance.Id;
        var mostaqlPipeline = h.Inner.Orchestrator.For(mostaql);
        var nafezlyPipeline = h.Inner.Orchestrator.For(nafezly);

        // The same writes + clamp/apply sequence SettingsViewModel.ApplyPollSettings runs.
        h.Inner.Settings.SetGlobal(SettingsKeys.PollIntervalSeconds, 15);
        var interval = PollIntervalSeconds.From(PlainInt.From(
            h.Inner.Settings.GetGlobal(SettingsKeys.PollIntervalSeconds, 30)));
        foreach (var pipeline in h.Inner.Orchestrator.All)
        {
            pipeline.Poll.PollIntervalSeconds = pipeline.Descriptor.ClampPollInterval(interval);
        }

        Assert.Equal(15, mostaqlPipeline.Poll.PollIntervalSeconds.Primitive.Value);
        Assert.Equal(60, nafezlyPipeline.Poll.PollIntervalSeconds.Primitive.Value);

        // Per-source RPM clamps to the descriptor ceiling (nafezly MaxRequestsPerMinute = 6).
        h.Inner.Settings.Set(nafezly, SettingsKeys.MaxRequestsPerMinute, 99);
        var rpm = nafezlyPipeline.Descriptor.ClampRequestsPerMinute(RateLimitRpm.From(PlainInt.From(
            h.Inner.Settings.Get(nafezly, SettingsKeys.MaxRequestsPerMinute, 6))));
        var safe = PlainBool.From(h.Inner.Settings.GetGlobal(SettingsKeys.SafeRequests, true));
        foreach (var pipeline in h.Inner.Orchestrator.All)
        {
            pipeline.Limiter.Reconfigure(rpm, safe);
        }

        Assert.Equal(6, nafezlyPipeline.Limiter.Capacity.Value);

        // Global worker budget reaches every pool live (ApplyWorkerSettings).
        foreach (var pipeline in h.Inner.Orchestrator.All)
        {
            pipeline.Pool.Reconfigure(P(3));
        }

        Assert.Equal(3, mostaqlPipeline.Pool.WorkerCount.Value);
        Assert.Equal(3, nafezlyPipeline.Pool.WorkerCount.Value);

        // IncludeAssets is per-source on the enrichment service (ApplyAssetSettings).
        mostaqlPipeline.Enrichment.DownloadAssets = PlainBool.True;
        nafezlyPipeline.Enrichment.DownloadAssets = PlainBool.False;
        Assert.True(mostaqlPipeline.Enrichment.DownloadAssets.Value);
        Assert.False(nafezlyPipeline.Enrichment.DownloadAssets.Value);

        // "تنبيهات هذه المنصة": mute nafezly only — toast buffer silenced, peer untouched.
        h.Inner.Settings.Set(nafezly, SettingsKeys.EnableSourceNotifications, false);
        Assert.True(NotificationMute.IsMuted(h.Inner.Settings, nafezly).Value);
        Assert.False(NotificationMute.IsMuted(h.Inner.Settings, mostaql).Value);

        var batchesBefore = h.SenderBatches.Count;
        Assert.True((await h.Inner.Dispatcher.NotifyNewProjectsAsync([ProjectGenerator.Summary(nafezly)])).IsOk.Value);
        Assert.Equal(batchesBefore, h.SenderBatches.Count);

        Assert.True((await h.Inner.Dispatcher.NotifyNewProjectsAsync([ProjectGenerator.Summary(mostaql)])).IsOk.Value);
        Assert.Equal(batchesBefore + 1, h.SenderBatches.Count);
        Assert.Equal(mostaql, h.SenderBatches[^1][0].Source);

        // The settings page publishes the policy change on the authority bus; subscribers see it.
        var policySeen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Inner.Bus.Subscribe<NotificationPolicyChanged>(e =>
        {
            if (e.Signal.Source == nafezly)
            {
                policySeen.TrySetResult();
            }
        });
        h.Inner.Bus.Publish(new NotificationPolicyChanged(nafezly, PlainBool.True));
        await policySeen.Task.WaitAsync(Generous);
    }

    // ------------------------------------------------------------------
    // E2E-05 — last-enabled platform locked; disable enforces network silence
    // ------------------------------------------------------------------
    [Fact]
    public async Task PlatformEnablement_LastLocked_AndAuthorityBusEnforcesNetworkSilence()
    {
        await using var h = MobileE2EHarness.Create();
        var mostaql = SourceId.Mostaql;
        var nafezly = NafezlySource.Instance.Id;
        var mostaqlPipeline = h.Inner.Orchestrator.For(mostaql);
        var nafezlyPipeline = h.Inner.Orchestrator.For(nafezly);

        // Stored nafezly row must remain readable regardless of enablement.
        var stored = ProjectGenerator.Summary(nafezly);
        Assert.True((await h.Inner.Projects.InsertSummaryAsync(stored)).IsOk.Value);

        var disabled = h.Inner.Enablement.TrySetEnabled(nafezly, PlainBool.False);
        Assert.True(disabled.Applied.Value);
        // Elharefa is mounted alongside Mostaql & Nafezly in MobileReactiveHarness (W7.3);
        // disable it too so Mostaql is the sole remaining enabled platform.
        var elharefa = MostaqlK.Sources.Elharefa.ElharefaSource.Instance.Id;
        if (h.Inner.Enablement.IsEnabled(elharefa).Value)
        {
            Assert.True(h.Inner.Enablement.TrySetEnabled(elharefa, PlainBool.False).Applied.Value);
        }

        await Polling.PollUntilAsync(
            () => !nafezlyPipeline.Poll.PlatformEnabled.Value && nafezlyPipeline.Pool.IsSuspended.Value,
            Generous, Tick);
        Assert.True(mostaqlPipeline.Poll.PlatformEnabled.Value);
        Assert.False(mostaqlPipeline.Pool.IsSuspended.Value);

        // The sole remaining platform cannot be switched off.
        var locked = h.Inner.Enablement.TrySetEnabled(mostaql, PlainBool.False);
        Assert.False(locked.Applied.Value);
        Assert.NotNull(locked.ReasonKey);
        Assert.True(h.Inner.Enablement.IsEnabled(mostaql).Value);

        // Stored rows stay readable through repository and feed store.
        var recent = await h.Inner.Projects.GetRecentAsync(nafezly, P(10));
        Assert.Contains(recent.Value, s => s.ProjectId == stored.ProjectId);
        await h.Inner.FeedStore.RefreshAsync(nafezly);
        await Polling.PollUntilAsync(
            () => h.Inner.FeedStore.Peek(nafezly)?.Items.Any(i => i.ProjectId == stored.ProjectId) == true,
            Generous, Tick);

        // Network silence at the worker: a queued nafezly item is held, never enriched.
        var held = ProjectGenerator.Summary(nafezly);
        Assert.True((await h.Inner.Projects.InsertSummaryAsync(held)).IsOk.Value);
        await nafezlyPipeline.Queue.EnqueueAsync(Key(nafezly, held));
        await Task.Delay(300);
        Assert.Equal(0, h.Inner.NafezlyEnrichment.CallCount.Value);

        // Re-enable resumes the held item on the same queue. Poll on the persisted status
        // itself — CallCount increments at fetch start, before the upsert commits.
        Assert.True(h.Inner.Enablement.TrySetEnabled(nafezly, PlainBool.True).Applied.Value);
        await Polling.PollUntilAsync(
            async () =>
            {
                var details = await h.Inner.Projects.GetDetailsAsync(Key(nafezly, held));
                return details.IsOk.Value && details.Value?.EnrichmentStatus == EnrichmentStatus.Enriched;
            },
            Generous, Tick);
        var heldDetails = await h.Inner.Projects.GetDetailsAsync(Key(nafezly, held));
        Assert.Equal(EnrichmentStatus.Enriched, heldDetails.Value!.EnrichmentStatus);
    }

    // ------------------------------------------------------------------
    // E2E-06 — cookie save installs a domain-filtered jar header; clear emits invalidation
    // ------------------------------------------------------------------
    [Fact]
    public async Task SessionCookie_SaveAndClear_UpdatesJarAndPublishesInvalidation()
    {
        await using var h = MobileE2EHarness.Create();
        var mostaql = SourceId.Mostaql;
        var nafezly = NafezlySource.Instance.Id;

        var mostaqlStore = h.CookieStores.For(mostaql);
        var nafezlyStore = h.CookieStores.For(nafezly);

        // One Netscape file carrying BOTH platforms' rows — the per-source domain filter
        // must keep each store to its own host only.
        var mostaqlDomain = MostaqlSource.Instance.Domain.ToString();
        var nafezlyDomain = NafezlySource.Instance.Domain.ToString();
        var cookieFile = string.Join('\n',
            "# Netscape HTTP Cookie File",
            $".{mostaqlDomain}\tTRUE\t/\tTRUE\t0\tsession_token\te2e-mostaql-value",
            $".{nafezlyDomain}\tTRUE\t/\tTRUE\t0\tsession_token\te2e-nafezly-value",
            string.Empty);

        var saved = await mostaqlStore.SaveFromFileContentAsync(PlainString.From(cookieFile));
        Assert.True(saved.IsOk.Value);
        Assert.Equal(1, saved.Value.Value);
        Assert.True(mostaqlStore.HasCookie.Value);
        Assert.False(nafezlyStore.HasCookie.Value);

        // Encrypted-at-rest via ISecretProtector into app_secrets under the namespaced key.
        var stored = await h.Secrets.GetAsync(MostaqlSource.Instance.CookieSecretKey);
        Assert.True(stored.IsOk.Value);
        var storedSecret = stored.Value?.ToString();
        Assert.NotNull(storedSecret);
        Assert.Contains("e2e-mostaql-value", storedSecret);
        Assert.DoesNotContain("e2e-nafezly-value", storedSecret);

        // The jar serving HTTP carries the header for mostaql and nothing for nafezly —
        // the CookieStore wires SecureProvider onto THIS provider's per-source jars.
        var mostaqlHeader = h.CookieJars.For(mostaql).SecureProvider?.Invoke()?.ExposeSecretForBoundary().Value;
        Assert.NotNull(mostaqlHeader);
        Assert.Contains("e2e-mostaql-value", mostaqlHeader);
        Assert.DoesNotContain("e2e-nafezly-value", mostaqlHeader);
        Assert.Null(h.CookieJars.For(nafezly).SecureProvider?.Invoke());

        var invalidated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Inner.Bus.Subscribe<SessionCookiesInvalidated>(e =>
        {
            if (e.Signal.Source == mostaql)
            {
                invalidated.TrySetResult();
            }
        });

        var cleared = await mostaqlStore.ClearAsync();
        Assert.True(cleared.IsOk.Value);
        Assert.False(mostaqlStore.HasCookie.Value);
        Assert.Equal(0, mostaqlStore.CookieCount.Value);

        var afterClear = await h.Secrets.GetAsync(MostaqlSource.Instance.CookieSecretKey);
        Assert.True(afterClear.IsOk.Value);
        Assert.Null(afterClear.Value);

        await invalidated.Task.WaitAsync(Generous);
    }

    // ------------------------------------------------------------------
    // E2E-07 — retry enrichment enters the project's OWN source queue and resets DB
    // ------------------------------------------------------------------
    [Fact]
    public async Task RetryEnrichment_EnqueuesIntoProjectsOwnSourceQueue_AndResetsDb()
    {
        await using var h = MobileE2EHarness.Create();
        var nafezly = NafezlySource.Instance.Id;

        var target = ProjectGenerator.Summary(nafezly);
        h.Inner.NafezlyDiscovery.Handler = _ =>
            Task.FromResult(Result<IReadOnlyList<ProjectSummary>>.Ok(new[] { target }));
        h.Inner.NafezlyEnrichment.Handler = (key, _) => Task.FromResult(Result<ProjectDetails>.Ok(
            EnrichmentDetailsGenerator.Failed("e2e terminal failure", key.Source, key.ProjectId)));

        var nafezlyPipeline = h.Inner.Orchestrator.For(nafezly);
        Assert.True((await nafezlyPipeline.Poll.PollOnceAsync()).IsOk.Value);

        var identity = Key(nafezly, target);
        // Terminal failure drains the backlog only after ProcessAsync returns — poll the row
        // itself, not the Failed status (which is stamped mid-flight, before the drain).
        var internalId = h.Registry.ToInternalProjectId(identity).Primitive.Value;
        await Polling.PollUntilAsync(
            async () => (await h.Inner.Projects.GetDetailsAsync(identity)).Value?.EnrichmentStatus == EnrichmentStatus.Failed
                && await ScalarAsync(h.Db,
                    $"SELECT COUNT(*) FROM discovery_backlog WHERE source_id = '{nafezly}' AND project_id = {internalId};") == 0,
            Generous, Tick);
        Assert.Equal(0, await ScalarAsync(h.Db,
            $"SELECT COUNT(*) FROM discovery_backlog WHERE source_id = '{nafezly}' AND project_id = {internalId};"));
        Assert.Equal("Failed", await ScalarTextAsync(h.Db,
            $"SELECT enrichment_status FROM projects WHERE source_id = '{nafezly}' AND site_project_id = {identity.ProjectId.Primitive.Value};"));

        // The retry entrypoint the details page calls for a peer-source project.
        var nafezlySeen = new ConcurrentQueue<SourceProjectId>();
        var mostaqlSeen = new ConcurrentQueue<SourceProjectId>();
        h.Inner.NafezlyEnrichment.Handler = (key, _) =>
        {
            nafezlySeen.Enqueue(key);
            return Task.FromResult(Result<ProjectDetails>.Ok(
                EnrichmentDetailsGenerator.Enriched(key.Source, key.ProjectId)));
        };
        h.Inner.MostaqlEnrichment.Handler = (key, _) =>
        {
            mostaqlSeen.Enqueue(key);
            return Task.FromResult(Result<ProjectDetails>.Ok(
                EnrichmentDetailsGenerator.Enriched(key.Source, key.ProjectId)));
        };

        Assert.True((await h.Inner.Projects.ResetEnrichmentToPendingAsync(identity)).IsOk.Value);
        var reset = await h.Inner.Projects.GetDetailsAsync(identity);
        Assert.Equal(EnrichmentStatus.Pending, reset.Value!.EnrichmentStatus);
        Assert.Equal("Pending", await ScalarTextAsync(h.Db,
            $"SELECT enrichment_status FROM projects WHERE source_id = '{nafezly}' AND site_project_id = {identity.ProjectId.Primitive.Value};"));

        // Enqueue into the queue of the source that OWNS the project — never the active source's.
        await h.Inner.Orchestrator.For(identity.Source).Queue.EnqueueAsync(identity);

        // Same mid-flight proxy: Enriched commits before bidders/notification/backlog-drain.
        await Polling.PollUntilAsync(
            async () => (await h.Inner.Projects.GetDetailsAsync(identity)).Value?.EnrichmentStatus == EnrichmentStatus.Enriched
                && await ScalarAsync(h.Db,
                    $"SELECT COUNT(*) FROM discovery_backlog WHERE source_id = '{nafezly}' AND project_id = {internalId};") == 0,
            Generous, Tick);

        Assert.Contains(identity, nafezlySeen);
        Assert.DoesNotContain(identity, mostaqlSeen);
        Assert.Equal(0, await ScalarAsync(h.Db,
            $"SELECT COUNT(*) FROM discovery_backlog WHERE source_id = '{nafezly}' AND project_id = {internalId};"));
    }

    // ------------------------------------------------------------------
    // E2E-08 — details carry project type/renewal, bidders, performer metrics, owner history
    // ------------------------------------------------------------------
    [Fact]
    public async Task ProjectDetails_BiddersPerformerOwnerHistory_AndProjectType()
    {
        await using var h = MobileE2EHarness.Create();
        var mostaql = SourceId.Mostaql;

        var performerKey = PerformerKey.From(PlainString.From("e2e-performer-1"));
        Assert.True((await h.Performers.UpsertAsync(new Performer
        {
            Source = mostaql,
            PerformerKey = performerKey,
            DisplayName = PlainString.From("Performer One"),
            Rating = RatingScore.From(PlainDouble.From(4.5d)),
            CompletedProjectsCount = N(12),
            CompletionRate = PercentageDecimal.From(PlainDecimal.From(87.5m)),
        })).IsOk.Value);

        var ownerId = OwnerId.From(PlainLong.From(ProjectGenerator.NextId().Primitive.Value));
        var listing = new List<ProjectSummary>
        {
            ProjectGenerator.Summary(mostaql),
            ProjectGenerator.Summary(mostaql),
        };
        h.Inner.MostaqlDiscovery.Handler = _ =>
            Task.FromResult(Result<IReadOnlyList<ProjectSummary>>.Ok(listing.ToArray()));

        h.Inner.MostaqlEnrichment.Handler = (key, _) =>
        {
            var details = EnrichmentDetailsGenerator.WithBidders(2, key.Source, key.ProjectId);
            details.RenewalPeriod = RenewalPeriodText.From(PlainString.From("شهري"));
            details.Owner = new Owner
            {
                Source = key.Source,
                OwnerId = ownerId,
                Name = PlainString.From("Owner One"),
            };
            // First bidder resolves to the seeded performer; keep the second resolved-but-unknown,
            // and append one offer-scoped bidder that must stay unresolved.
            details.Bidders[0] = new ProjectBidder
            {
                Source = key.Source,
                SiteProjectId = key.ProjectId,
                PerformerKey = performerKey,
                DisplayName = NonEmptyString.From(PlainString.From("Bidder Known")),
                BidAmount = NonNegativeDecimal.From(PlainDecimal.From(120m)),
                DeliveredDays = DurationDays.From(PlainInt.From(4)),
                State = NonEmptyString.From(PlainString.From("submitted")),
            };
            details.Bidders.Add(new ProjectBidder
            {
                Source = key.Source,
                SiteProjectId = key.ProjectId,
                PerformerKey = PerformerKey.From(PlainString.From("offer:anonymous-1")),
                DisplayName = NonEmptyString.From(PlainString.From("Bidder Anonymous")),
            });
            return Task.FromResult(Result<ProjectDetails>.Ok(details));
        };

        var pipeline = h.Inner.Orchestrator.For(mostaql);
        Assert.True((await pipeline.Poll.PollOnceAsync()).IsOk.Value);

        // Enriched is a mid-flight proxy: bidders persist and the sibling's owner link land
        // after the status commits, and the backlog row is removed only when the worker is
        // fully done. Wait for the terminal drain or the asserts below race the tail.
        await Polling.PollUntilAsync(
            async () =>
            {
                var d0 = await h.Inner.Projects.GetDetailsAsync(Key(mostaql, listing[0]));
                var d1 = await h.Inner.Projects.GetDetailsAsync(Key(mostaql, listing[1]));
                return d0.Value?.EnrichmentStatus == EnrichmentStatus.Enriched
                    && d1.Value?.EnrichmentStatus == EnrichmentStatus.Enriched
                    && await ScalarAsync(h.Db,
                        $"SELECT COUNT(*) FROM discovery_backlog WHERE source_id = '{mostaql}';") == 0;
            },
            Generous, Tick);

        var details = await h.Inner.Projects.GetDetailsAsync(Key(mostaql, listing[0]));
        Assert.True(details.IsOk.Value);
        Assert.NotNull(details.Value!.ProjectType);
        Assert.NotNull(details.Value.RenewalPeriod);

        var bidders = await h.Bidders.GetForProjectAsync(mostaql, listing[0].ProjectId);
        Assert.True(bidders.IsOk.Value);
        Assert.Equal(3, bidders.Value.Count);
        Assert.Equal(2, bidders.Value.Count(b => b.IsResolvedIdentity.Value));
        Assert.Single(bidders.Value, b => !b.IsResolvedIdentity.Value);

        var performer = await h.Performers.GetByKeyAsync(mostaql, performerKey);
        Assert.True(performer.IsOk.Value);
        Assert.NotNull(performer.Value);
        Assert.Equal(4.5d, performer.Value.Rating!.Value.Primitive.Value, precision: 3);
        Assert.Equal(12, performer.Value.CompletedProjectsCount!.Value.Value);
        Assert.NotNull(performer.Value.CompletionRate);

        // Both listing projects share the owner — owner history returns the sibling too.
        var ownerProjects = await h.Inner.Projects.GetByOwnerAsync(mostaql, ownerId, P(10));
        Assert.True(ownerProjects.IsOk.Value);
        Assert.Equal(2, ownerProjects.Value.Count);
        Assert.Contains(ownerProjects.Value, s => s.ProjectId == listing[1].ProjectId);
    }

    // ------------------------------------------------------------------
    // E2E-09 — read/unread flips persist in SQLite and survive a store rebuild
    // ------------------------------------------------------------------
    [Fact]
    public async Task MarkAsRead_AndMarkAsUnread_PersistAcrossStoreAndRestart()
    {
        await using var h = MobileE2EHarness.Create();
        var mostaql = SourceId.Mostaql;

        var first = ProjectGenerator.Summary(mostaql);
        var second = ProjectGenerator.Summary(mostaql);
        Assert.True((await h.Inner.Projects.InsertSummaryAsync(first)).IsOk.Value);
        Assert.True((await h.Inner.Projects.InsertSummaryAsync(second)).IsOk.Value);

        await h.Inner.FeedStore.RefreshAsync(mostaql);
        await Polling.PollUntilAsync(
            () => h.Inner.FeedStore.Peek(mostaql)?.Counts.Unread.Value == 2,
            Generous, Tick);

        var identity = Key(mostaql, first);
        h.Inner.FeedStore.ApplyOptimisticRead(mostaql, first.ProjectId);
        Assert.True((await h.Inner.Projects.MarkAsReadAsync(identity)).IsOk.Value);

        await Polling.PollUntilAsync(
            () => h.Inner.FeedStore.Peek(mostaql)?.Counts.Unread.Value == 1,
            Generous, Tick);
        // core v14: read state is a project_read_state row, not a projects column.
        Assert.Equal("1", await ScalarTextAsync(h.Db,
            $"SELECT COUNT(*) FROM project_read_state WHERE source_id = '{mostaql}' AND site_project_id = {first.ProjectId.Primitive.Value};"));

        // A brand-new store over the same DB (the "app restart" read model) sees the read state.
        var restarted = h.NewFeedStore();
        await restarted.RefreshAsync(mostaql);
        await Polling.PollUntilAsync(
            () => restarted.Peek(mostaql)?.Counts.Unread.Value == 1,
            Generous, Tick);
        Assert.False(restarted.Peek(mostaql)!.Items.First(i => i.ProjectId == first.ProjectId).IsUnread.Value);

        // Swipe "mark unread" deletes the read-state row end to end.
        h.Inner.FeedStore.ApplyOptimisticUnread(mostaql, first.ProjectId);
        Assert.True((await h.Inner.Projects.MarkAsUnreadAsync(identity)).IsOk.Value);
        await restarted.RefreshAsync(mostaql);
        await Polling.PollUntilAsync(
            () => restarted.Peek(mostaql)?.Counts.Unread.Value == 2,
            Generous, Tick);
        Assert.Equal("0", await ScalarTextAsync(h.Db,
            $"SELECT COUNT(*) FROM project_read_state WHERE source_id = '{mostaql}' AND site_project_id = {first.ProjectId.Primitive.Value};"));

        // Mark-all-read is source-scoped and total.
        Assert.True((await h.Inner.Projects.MarkAllAsReadAsync(mostaql)).IsOk.Value);
        await restarted.RefreshAsync(mostaql);
        await Polling.PollUntilAsync(
            () => restarted.Peek(mostaql)?.Counts.Unread.Value == 0,
            Generous, Tick);
    }

    // ------------------------------------------------------------------
    // E2E-10 — FTS search: diacritic-normalized, per-source, cross-source, paginated
    // ------------------------------------------------------------------
    [Fact]
    public async Task FtsSearch_ActiveSource_CrossSource_AndPagination()
    {
        await using var h = MobileE2EHarness.Create();
        var mostaql = SourceId.Mostaql;
        var nafezly = NafezlySource.Instance.Id;

        static ProjectSummary WithText(ProjectSummary s, string title, string description)
        {
            s.Title = ProjectTitle.From(PlainString.From(title));
            s.Url = ProjectGenerator.CanonicalUrl(s.Source, s.ProjectId, s.Title);
            s.Description = PlainString.From(description);
            return s;
        }

        var titleHit = WithText(ProjectGenerator.Summary(mostaql), "مشروع تَصْمِيم خاص", "وصف عادي");
        var descHitA = WithText(ProjectGenerator.Summary(mostaql), "موضوع أول", "يحتوي needledesc في الوصف");
        var descHitB = WithText(ProjectGenerator.Summary(mostaql), "موضوع ثان", "needledesc مرة أخرى");
        var skillHit = WithText(ProjectGenerator.Summary(mostaql), "موضوع ثالث", "بلا كلمات مفتاحية");
        var peerHit = WithText(ProjectGenerator.Summary(nafezly), "peer needledesc title", "peer desc");
        var noise = WithText(ProjectGenerator.Summary(mostaql), "موضوع رابع", "لا توجد مطابقة");

        foreach (var summary in new[] { titleHit, descHitA, descHitB, skillHit, peerHit, noise })
        {
            Assert.True((await h.Inner.Projects.InsertSummaryAsync(summary)).IsOk.Value);
        }

        // Skills enter the FTS row only through the details upsert (title-only row at discovery).
        var skillDetails = ProjectGenerator.Enriched(mostaql, skillHit.ProjectId);
        skillDetails.Skills.Add(new ProjectSkill { Name = SkillName.From(PlainString.From("needleskill")) });
        Assert.True((await h.Inner.Projects.UpsertDetailsAsync(skillDetails)).IsOk.Value);

        // 1) Diacritic-normalized Arabic prefix on title: stored "تَصْمِيم" matches plain "تصميم".
        var titleResults = await h.Fts.SearchAsync(mostaql, PlainString.From("تصميم"));
        Assert.True(titleResults.IsOk.Value);
        var titleItems = titleResults.Value;
        Assert.Contains(titleItems, s => s.ProjectId == titleHit.ProjectId);
        Assert.DoesNotContain(titleItems, s => s.ProjectId == descHitA.ProjectId);

        // 2) Description-term search stays inside the queried source.
        var descResults = await h.Fts.SearchAsync(mostaql, PlainString.From("needledesc"));
        Assert.True(descResults.IsOk.Value);
        Assert.Equal(2, descResults.Value.Count(s => s.ProjectId is { } id
            && (id == descHitA.ProjectId || id == descHitB.ProjectId)));
        Assert.DoesNotContain(descResults.Value, s => s.ProjectId == peerHit.ProjectId);
        Assert.DoesNotContain(descResults.Value, s => s.ProjectId == noise.ProjectId);

        // 3) Skills column participates in MATCH.
        var skillResults = await h.Fts.SearchAsync(mostaql, PlainString.From("needleskill"));
        Assert.True(skillResults.IsOk.Value);
        Assert.Contains(skillResults.Value, s => s.ProjectId == skillHit.ProjectId);

        // 4) source: null spans both platforms.
        var cross = await h.Fts.SearchAsync(null, PlainString.From("needledesc"), P(50), N(0));
        Assert.True(cross.IsOk.Value);
        Assert.Contains(cross.Value.Items, s => s.ProjectId == peerHit.ProjectId);
        Assert.Contains(cross.Value.Items, s => s.ProjectId == descHitA.ProjectId);

        // 5) Pagination past the 50-row page bound with zero duplicates.
        for (var i = 0; i < 55; i++)
        {
            var paged = WithText(ProjectGenerator.Summary(mostaql), $"صفحة {i}", "pagetoken descriptor");
            Assert.True((await h.Inner.Projects.InsertSummaryAsync(paged)).IsOk.Value);
        }

        var page1 = await h.Fts.SearchAsync(null, PlainString.From("pagetoken"), P(50), N(0));
        var page2 = await h.Fts.SearchAsync(null, PlainString.From("pagetoken"), P(50), N(50));
        Assert.True(page1.IsOk.Value && page2.IsOk.Value);
        Assert.Equal(50, page1.Value.Items.Count);
        Assert.Equal(5, page2.Value.Items.Count);
        Assert.True(page1.Value.HasMore.Value);
        Assert.False(page2.Value.HasMore.Value);
        var page1Ids = page1.Value.Items.Select(s => (s.Source, s.ProjectId)).ToHashSet();
        Assert.DoesNotContain(page2.Value.Items, s => page1Ids.Contains((s.Source, s.ProjectId)));
        Assert.Equal(55, page1.Value.Total.Value);
    }

    // ------------------------------------------------------------------
    // E2E-11 — per-source notification buckets, mark-read isolation, grouper flush
    // ------------------------------------------------------------------
    [Fact]
    public async Task Notifications_PerSourceBuckets_MarkReadIsolation_AndGrouperFlush()
    {
        await using var h = MobileE2EHarness.Create();
        var mostaql = SourceId.Mostaql;
        var nafezly = NafezlySource.Instance.Id;

        h.Grouper.Enabled = PlainBool.True;
        h.Grouper.Mode = NotificationGroupingMode.AfterCount;
        h.Grouper.AfterCountThreshold = P(5);

        // 25 nafezly projects: bucketed per source, flushed in same-source batches of 5.
        var nafezlyBatch = Enumerable.Range(0, 25).Select(_ => ProjectGenerator.Summary(nafezly)).ToArray();
        Assert.True((await h.Inner.Dispatcher.NotifyNewProjectsAsync(nafezlyBatch)).IsOk.Value);
        Assert.Equal(5, h.SenderBatches.Count);
        Assert.All(h.SenderBatches, batch => Assert.All(batch, p => Assert.Equal(nafezly, p.Source)));

        // 3 mostaql projects stay buffered — the nafezly flood never evicts their bucket.
        var mostaqlBatch = Enumerable.Range(0, 3).Select(_ => ProjectGenerator.Summary(mostaql)).ToArray();
        Assert.True((await h.Inner.Dispatcher.NotifyNewProjectsAsync(mostaqlBatch)).IsOk.Value);
        Assert.Equal(5, h.SenderBatches.Count);
        Assert.Equal(3, h.Inner.Dispatcher.RecentHistory.Count(p => p.Source == mostaql));
        Assert.All(mostaqlBatch, p => Assert.True(
            h.Inner.Dispatcher.RecentHistory.First(h => h.ProjectId == p.ProjectId && h.Source == mostaql).IsUnread.Value));

        h.Grouper.FlushNow();
        Assert.Equal(6, h.SenderBatches.Count);
        Assert.All(h.SenderBatches[5], p => Assert.Equal(mostaql, p.Source));
        Assert.Equal(3, h.SenderBatches[5].Count);

        // Mark one mostaql notification read: DB row + only that source's unread state flips.
        var readTarget = mostaqlBatch[0];
        var readId = Key(mostaql, readTarget);
        Assert.True((await h.Inner.Projects.InsertSummaryAsync(readTarget)).IsOk.Value);
        h.Inner.Dispatcher.MarkItemAsRead(readId);
        Assert.True((await h.Inner.Projects.MarkAsReadAsync(readId)).IsOk.Value);
        Assert.False(h.Inner.Dispatcher.RecentHistory.First(
            p => p.Source == mostaql && p.ProjectId == readTarget.ProjectId).IsUnread.Value);
        Assert.True(h.Inner.Dispatcher.RecentHistory.Count(
            p => p.Source == nafezly && p.IsUnread.Value) == nafezlyBatch.Length);

        // Source-scoped mark-all: mostaql history reads, nafezly stays unread.
        h.Inner.Dispatcher.MarkHistoryAsRead(mostaql);
        Assert.DoesNotContain(h.Inner.Dispatcher.RecentHistory,
            p => p.Source == mostaql && p.IsUnread.Value);
        Assert.Contains(h.Inner.Dispatcher.RecentHistory,
            p => p.Source == nafezly && p.IsUnread.Value);

        // Disabling grouping flushes the next item immediately — no FlushNow needed.
        h.Grouper.Enabled = PlainBool.False;
        Assert.True((await h.Inner.Dispatcher.NotifyNewProjectsAsync([ProjectGenerator.Summary(mostaql)])).IsOk.Value);
        Assert.Equal(7, h.SenderBatches.Count);
        Assert.Single(h.SenderBatches[6]);
        Assert.Equal(mostaql, h.SenderBatches[6][0].Source);

        h.Inner.Dispatcher.ClearHistory();
        Assert.Empty(h.Inner.Dispatcher.RecentHistory);
    }

    // ------------------------------------------------------------------
    // E2E-12 — profile crawl: username gates the read; ok/fail rows never overwrite good data
    // ------------------------------------------------------------------
    [Fact]
    public async Task UserProfile_AndProfileCrawl_EndToEndActivation()
    {
        await using var h = MobileE2EHarness.Create();
        var mostaql = SourceId.Mostaql;

        var read = new UsernameGatedProfileRead(mostaql, h.Profiles);
        read.NextResult = UsernameGatedProfileRead.OkResult();
        var runner = new ProfileCrawlRunner(read, h.Inner.Snapshots, N(1), authorityBus: h.Inner.Bus);

        // No username stored → the read is not attempted at all (dormant, not failed).
        Assert.True((await h.Profiles.UpsertAsync(new UserProfile { Source = mostaql })).IsOk.Value);
        var dormant = await runner.RunNowAsync(default);
        Assert.True(dormant.IsOk.Value);
        Assert.Null(dormant.Value);
        Assert.Equal(1, read.CallCount);
        var noRow = await h.Inner.Snapshots.GetLatestAsync(mostaql);
        Assert.True(noRow.IsOk.Value);
        Assert.Null(noRow.Value);

        // Username saved → crawl runs, ok row persisted with site facts.
        Assert.True((await h.Profiles.UpsertAsync(new UserProfile
        {
            Source = mostaql,
            Username = NonEmptyString.From(PlainString.From("e2e-user")),
            DisplayName = NonEmptyString.From(PlainString.From("E2E User")),
        })).IsOk.Value);
        var crawled = await runner.RunNowAsync(default);
        Assert.True(crawled.IsOk.Value);
        Assert.NotNull(crawled.Value);
        Assert.True(crawled.Value.Ok.Value);
        Assert.NotNull(crawled.Value.FieldsJson);

        var latestOk = await h.Inner.Snapshots.GetLatestOkAsync(mostaql);
        Assert.True(latestOk.IsOk.Value);
        Assert.NotNull(latestOk.Value);
        Assert.True(latestOk.Value.Ok.Value);

        // Failed crawl (waf_challenge) records ok=0 with the exact kind, keeps last-good row.
        read.NextResult = new ProfileReadResult(
            PlainBool.False,
            new Dictionary<ProfileCanonKey, PlainString?>(),
            ProfileReadErrorKind.WafChallenge,
            HttpStatus: null,
            BodyBytes: null,
            PagesRead: null);
        var failed = await runner.RunNowAsync(default);
        Assert.True(failed.IsOk.Value);
        Assert.False(failed.Value!.Ok.Value);

        var latest = await h.Inner.Snapshots.GetLatestAsync(mostaql);
        Assert.True(latest.IsOk.Value);
        Assert.Equal(PlainBool.False, latest.Value!.Ok);
        Assert.Equal(ProfileReadErrorKind.WafChallenge, latest.Value.ErrorKind);

        var stillGood = await h.Inner.Snapshots.GetLatestOkAsync(mostaql);
        Assert.True(stillGood.IsOk.Value);
        Assert.NotNull(stillGood.Value!.FieldsJson);
    }

    /// <summary>Username-gated own-profile read: dormant until the profile row carries a username,
    /// then returns the scripted result — mirrors how real source reads decide "nothing to read as".</summary>
    private sealed class UsernameGatedProfileRead(SourceId source, IUserProfileRepository profiles) : ISourceProfileRead
    {
        public SourceId Source { get; } = source;
        public int CallCount;
        public ProfileReadResult? NextResult { get; set; }

        public static ProfileReadResult OkResult() => new(
            PlainBool.True,
            new Dictionary<ProfileCanonKey, PlainString?>
            {
                [ProfileCanonKey.From(PlainString.From("display_name"))] = PlainString.From("E2E User"),
            },
            ErrorKind: null,
            HttpStatus: null,
            BodyBytes: null,
            PagesRead: PositiveInt.From(PlainInt.From(1)));

        public async Task<ProfileReadResult?> ReadOwnProfileAsync(CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref CallCount);
            var profile = await profiles.GetAsync(Source, cancellationToken).ConfigureAwait(false);
            var hasUsername = profile.IsOk.Value && profile.Value?.Username is not null;
            return hasUsername ? NextResult : null;
        }
    }

    // ------------------------------------------------------------------
    // E2E-13 — onboarding first run + re-entry: Arabic tags, both pipelines, latch fires once
    // ------------------------------------------------------------------
    [Fact]
    public async Task Onboarding_FirstRunAndReEntry_PersistsArabicTagsAndMultiSourceQueries()
    {
        await using var h = MobileE2EHarness.Create();
        var mostaql = SourceId.Mostaql;
        var nafezly = NafezlySource.Instance.Id;

        // Slugs shared by BOTH source vocabularies — the wizard's common interest list.
        var commonSlugs = MostaqlQueryVocabulary.CategoryFacets.Select(f => f.Slug.ToString())
            .Intersect(NafezlyQueryVocabulary.SpecializeFacets.Select(f => f.Slug.ToString()), StringComparer.Ordinal)
            .ToArray();
        Assert.True(commonSlugs.Length >= 2, "vocabularies share fewer than two slugs");

        static OnboardingInterestSelection SelectionFor(string slug) => new(
            NonEmptyString.From(PlainString.From(slug)),
            MostaqlQueryVocabulary.CategoryFacets.First(f => string.Equals(f.Slug.ToString(), slug, StringComparison.Ordinal)).LabelAr);

        var firstPicks = new[] { SelectionFor(commonSlugs[0]), SelectionFor(commonSlugs[1]) };
        var onboarding = h.Onboarding();
        var completedEvents = 0;
        onboarding.Completed += (_, _) => Interlocked.Increment(ref completedEvents);

        var completed = await onboarding.CompleteAsync(
            firstPicks,
            displayName: NonEmptyString.From(PlainString.From("E2E User")),
            headline: NonEmptyString.From(PlainString.From("E2E Headline")),
            username: NonEmptyString.From(PlainString.From("e2e-onboard")));

        Assert.True(completed.Value);
        Assert.True(onboarding.IsCompleted.Value);
        Assert.Equal(1, completedEvents);

        // Every registered source got the SAME localized selections: Arabic Name, never the slug.
        foreach (var source in new[] { mostaql, nafezly })
        {
            var profile = await h.Profiles.GetAsync(source);
            Assert.True(profile.IsOk.Value);
            Assert.NotNull(profile.Value);
            Assert.Equal(2, profile.Value.Interests.Count);
            Assert.All(profile.Value.Interests, tag =>
            {
                Assert.Contains(tag.Name.Value, firstPicks.Select(p => p.LabelAr.Value), StringComparer.Ordinal);
                Assert.DoesNotContain(tag.Name.Value, commonSlugs, StringComparer.Ordinal);
            });
            Assert.Equal("e2e-onboard", profile.Value.Username?.Value);
            Assert.Equal("E2E User", profile.Value.DisplayName?.Value);
            Assert.Equal("E2E Headline", profile.Value.Headline?.Value);

            var storedQuery = h.Inner.Settings.Get(source, SettingsKeys.QueryParams, string.Empty);
            Assert.False(string.IsNullOrWhiteSpace(storedQuery));
            Assert.Equal(storedQuery, h.Inner.Orchestrator.For(source).Poll.QueryParams.ToString());
        }

        // Re-entry: CompleteAsync persists the new selections but the first-run latch stays silent.
        var secondPicks = new[] { SelectionFor(commonSlugs[0]) };
        var reentry = await onboarding.CompleteAsync(secondPicks);
        Assert.False(reentry.Value);
        Assert.Equal(1, completedEvents);

        var updated = await h.Profiles.GetAsync(mostaql);
        Assert.Single(updated.Value!.Interests);
        Assert.Equal(secondPicks[0].LabelAr, updated.Value.Interests[0].Name);
        // Untouched quick-profile fields survive the re-entry merge.
        Assert.Equal("e2e-onboard", updated.Value.Username?.Value);
        Assert.Equal("E2E User", updated.Value.DisplayName?.Value);

        var reentryQuery = h.Inner.Settings.Get(mostaql, SettingsKeys.QueryParams, string.Empty);
        Assert.False(string.IsNullOrWhiteSpace(reentryQuery));
        Assert.Equal(reentryQuery, h.Inner.Orchestrator.For(mostaql).Poll.QueryParams.ToString());
    }

    // ------------------------------------------------------------------
    // E2E-14 — bounded cold-wake cycle honors settings, enriches, flushes notifications
    // ------------------------------------------------------------------
    [Fact]
    public async Task BoundedBackgroundCycle_ColdWake_RespectsSettingsEnrichesAndFlushes()
    {
        await using var h = MobileE2EHarness.Create();
        var mostaql = SourceId.Mostaql;
        var nafezly = NafezlySource.Instance.Id;

        var onboarding = h.Onboarding();
        var services = new ServiceCollection();
        services.AddSingleton<ISettingsRepository>(h.Inner.Settings);
        services.AddSingleton(onboarding);
        services.AddSingleton(h.Inner.Orchestrator);
        services.AddSingleton(h.Inner.Enablement);
        services.AddSingleton(h.Grouper);
        services.AddSingleton(new AppLifecycleService());
        services.AddSingleton<MostaqlK.Features.Flags.IMobileFeatureFacade>(new AlwaysOnMobileFeatureFacade());
        var provider = services.BuildServiceProvider();

        h.Inner.MostaqlDiscovery.ReturnSummaries(3);

        // Inactive polling → zero network calls, even with everything else ready.
        h.Inner.Settings.SetGlobal(SettingsKeys.IsPollingActive, false);
        var mostaqlCalls = h.Inner.MostaqlDiscovery.CallCount.Value;
        var nafezlyCalls = h.Inner.NafezlyDiscovery.CallCount.Value;
        await BoundedBackgroundCycle.RunAsync(provider, TimeSpan.FromSeconds(30));
        Assert.Equal(mostaqlCalls, h.Inner.MostaqlDiscovery.CallCount.Value);
        Assert.Equal(nafezlyCalls, h.Inner.NafezlyDiscovery.CallCount.Value);

        // Complete onboarding (latches IsPollingActive = true), disable nafezly, unpark mostaql.
        await onboarding.CompleteAsync([new OnboardingInterestSelection(
            NonEmptyString.From(PlainString.From("design")),
            MostaqlQueryVocabulary.CategoryFacets.First(f => string.Equals(f.Slug.ToString(), "design", StringComparison.Ordinal)).LabelAr)]);
        Assert.True(h.Inner.Enablement.TrySetEnabled(nafezly, PlainBool.False).Applied.Value);
        var mostaqlPipeline = h.Inner.Orchestrator.For(mostaql);
        mostaqlPipeline.Poll.SetPaused(PlainBool.False);

        var batchesBefore = h.SenderBatches.Count;
        await BoundedBackgroundCycle.RunAsync(provider, TimeSpan.FromSeconds(30));

        // Mostaql polled exactly once more; nafezly never touched.
        Assert.Equal(mostaqlCalls + 1, h.Inner.MostaqlDiscovery.CallCount.Value);
        Assert.Equal(nafezlyCalls, h.Inner.NafezlyDiscovery.CallCount.Value);

        // Saved QueryParams from onboarding reached the running pipeline's poll service.
        var savedQuery = h.Inner.Settings.Get(mostaql, SettingsKeys.QueryParams, string.Empty);
        Assert.False(string.IsNullOrWhiteSpace(savedQuery));
        Assert.Equal(savedQuery, mostaqlPipeline.Poll.QueryParams.ToString());

        // Discovered projects enriched within the budget and the grouper flushed to the sender.
        await Polling.PollUntilAsync(
            () => h.Inner.FeedStore.Peek(mostaql)?.Items.Count == 3
                && h.Inner.FeedStore.Peek(mostaql)!.Items.All(
                    i => i.Summary?.EnrichmentStatus == EnrichmentStatus.Enriched),
            Patient, Tick);
        await Polling.PollUntilAsync(
            () => h.SenderBatches.Count > batchesBefore,
            Patient, Tick);
        Assert.All(h.SenderBatches.Skip(batchesBefore), batch =>
            Assert.All(batch, p => Assert.Equal(mostaql, p.Source)));
    }
}

/// <summary>
/// Per-test composition root for the E2E suite: the real RX harness stack (SQLite v13, real
/// pipelines/orchestrator/feed store/bus/dispatcher) plus the service-boundary collaborators the
/// mobile screens touch directly — saved projects, user profile, performers, secrets/cookies and
/// FTS. Fakes stay at unmanaged ports only.
/// </summary>
internal sealed class MobileE2EHarness : IAsyncDisposable
{
    private MobileE2EHarness(MobileReactiveHarness inner)
    {
        Inner = inner;
        Saved = new SavedProjectRepository(inner.Db.Factory, inner.Registry);
        Profiles = new UserProfileRepository(inner.Db.Factory);
        Performers = new PerformerRepository(inner.Db.Factory);
        Bidders = inner.Bidders;
        Snapshots = inner.Snapshots;
        Preferences = new InMemoryPreferences();
        Secrets = new SecretRepository(inner.Db.Factory, new PlaintextSecretProtector());
        Fts = new FtsQueryService(inner.Db.Factory, inner.Registry);
        CookieJars = new CookieJarProvider(inner.Registry.All);
        CookieStores = new CookieStoreProvider(
            inner.Registry.All, Secrets, CookieJars, inner.Bus);
    }

    public MobileReactiveHarness Inner { get; }
    public SavedProjectRepository Saved { get; }
    public UserProfileRepository Profiles { get; }
    public PerformerRepository Performers { get; }
    public ProjectBidderRepository Bidders { get; }
    public ProfileSnapshotRepository Snapshots { get; }
    public SecretRepository Secrets { get; }
    public FtsQueryService Fts { get; }
    public CookieStoreProvider CookieStores { get; }
    public CookieJarProvider CookieJars { get; }
    public InMemoryPreferences Preferences { get; }

    public SqliteConnectionFactory Db => Inner.Db.Factory;
    public SourceRegistry Registry => Inner.Registry;

    /// <summary>Batches flushed to the recording sender, in arrival order.</summary>
    public IReadOnlyList<IReadOnlyList<ProjectSummary>> SenderBatches => Inner.SenderBatches;

    /// <summary>Notification grouper the dispatcher feeds (tests toggle mode/threshold).</summary>
    public NotificationGrouper Grouper => Inner.Grouper;

    /// <summary>The real notification grouper instance the dispatcher was built with.</summary>
    public static MobileE2EHarness Create() => new(MobileReactiveHarness.CreateStack());

    /// <summary>A second feed store over the SAME database — the "app restart" read model.</summary>
    public SourceFeedStore NewFeedStore() => new(
        new RepositorySourceFeedDataProvider(
            Inner.Projects,
            (source, query, limit, ct) => Task.FromResult(
                Result<IReadOnlyList<ProjectSummary>>.Ok(Array.Empty<ProjectSummary>()))),
        Inner.FeedStore.Sources,
        notifications: Inner.Dispatcher);

    /// <summary>The onboarding service wired exactly like the app: orchestrator + enablement + prefs.</summary>
    public OnboardingStateService Onboarding() => new(
        Inner.Orchestrator.For(SourceId.Mostaql).Poll,
        Inner.Settings,
        Inner.Registry,
        Profiles,
        Inner.Orchestrator,
        Inner.Enablement,
        Preferences);

    public async ValueTask DisposeAsync()
    {
        Inner.Dispose();
        await ValueTask.CompletedTask;
    }
}

/// <summary>In-memory <see cref="IPreferences"/> for headless onboarding tests (no MAUI platform).</summary>
internal sealed class InMemoryPreferences : IPreferences
{
    private readonly Dictionary<string, object?> _values = new(StringComparer.Ordinal);

    public bool ContainsKey(string key, string? sharedName = null) => _values.ContainsKey(key);

    public T Get<T>(string key, T defaultValue, string? sharedName = null) =>
        _values.TryGetValue(key, out var value) && value is T typed ? typed : defaultValue;

    public void Set<T>(string key, T value, string? sharedName = null) => _values[key] = value;

    public void Remove(string key, string? sharedName = null) => _values.Remove(key);

    public void Clear(string? sharedName = null) => _values.Clear();
}

/// <summary>Pass-through protector so headless tests exercise the real SecretRepository crypto seam.</summary>
internal sealed class PlaintextSecretProtector : ISecretProtector
{
    public PlainBool IsHardwareBacked => PlainBool.False;
    public NonEmptyString Protect(NonEmptyString plaintext) => plaintext;
    public PlainString? TryUnprotect(PlainString? cipherBase64) => cipherBase64;
}

/// <summary>Enabled mobile facade stub for headless cold-wake cycle verification (W7.2 fail-closed).</summary>
internal sealed class AlwaysOnMobileFeatureFacade : MostaqlK.Features.Flags.IMobileFeatureFacade
{
    public PlainBool CanUseBackgroundPolling => PlainBool.True;
}
