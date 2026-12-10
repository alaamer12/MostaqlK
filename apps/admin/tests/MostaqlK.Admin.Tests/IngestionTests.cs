using Hangfire;
using Hangfire.Common;
using Hangfire.States;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using MostaqlK.Admin.Configuration;
using MostaqlK.Admin.Ingestion;
using MostaqlK.Admin.Security;
using MostaqlK.Admin.Services;
using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Models;
using MostaqlK.Services;
using MostaqlK.Services.Pipeline;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Sources.Nafezly;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Tests;

public sealed class IngestionTests
{
    [Fact]
    public async Task ClaimsAreSourceScopedAndStaleWorkersCannotCommit()
    {
        using var fixture = new IngestionFixture();
        var nafezly = NafezlySource.Instance.Id;
        var mostaql = MostaqlSource.Instance.Id;
        await fixture.EnqueueAsync(nafezly, 7);
        await fixture.EnqueueAsync(mostaql, 7);

        var first = await fixture.Store.ClaimNextAsync(nafezly, 1, CancellationToken.None);
        var otherSource = await fixture.Store.ClaimNextAsync(mostaql, 1, CancellationToken.None);
        Assert.NotNull(first);
        Assert.NotNull(otherSource);
        Assert.Equal(nafezly, first.Source);
        Assert.Equal(mostaql, otherSource.Source);

        await fixture.ExecuteNonQueryAsync(
            "UPDATE admin_work_items SET lease_until_utc = @until WHERE id = @id;",
            ("@until", DateTimeOffset.UtcNow.AddMinutes(-1).ToString("O")),
            ("@id", first.WorkItemId));
        var recovered = await fixture.Store.ClaimNextAsync(nafezly, 1, CancellationToken.None);
        Assert.NotNull(recovered);
        Assert.NotEqual(first.FencingToken, recovered.FencingToken);

        var details = FixtureDetails(nafezly, 7, "first");
        var decision = ActiveDecision();
        var stale = await fixture.Store.CommitAsync(first, details, decision, "anonymous", CancellationToken.None);
        Assert.True(stale.Fenced);
        Assert.Equal("synthetic summary", await fixture.ReadStringAsync(
            "SELECT description FROM projects WHERE source_id = @source AND site_project_id = @id;",
            ("@source", nafezly.ToString()),
            ("@id", 7)));

        var committed = await fixture.Store.CommitAsync(recovered, details, decision, "anonymous", CancellationToken.None);
        Assert.True(committed.Committed);
        Assert.Equal("first", await fixture.ReadStringAsync(
            "SELECT description FROM projects WHERE source_id = @source AND site_project_id = @id;",
            ("@source", nafezly.ToString()),
            ("@id", 7)));
        Assert.Equal(1L, await fixture.ReadInt64Async(
            "SELECT COUNT(*) FROM owners WHERE source_id = @source AND owner_id = @ownerId;",
            ("@source", nafezly.ToString()),
            ("@ownerId", fixture.Registry.ToInternalId(new SourceProjectId(nafezly, 42)))));
    }

    [Fact]
    public async Task DiscoveryPreservesEnrichedDescriptionsAndDeduplicatesUnchangedSnapshots()
    {
        using var fixture = new IngestionFixture();
        var source = NafezlySource.Instance.Id;
        await fixture.EnqueueAsync(source, 61);
        fixture.Enrichment.Handler = (key, _) => Task.FromResult(
            Result<ProjectDetails>.Ok(FixtureDetails(key.Source, key.ProjectId, "full detail description")));
        Assert.Equal(1, await fixture.Processor.ProcessOneAsync(CancellationToken.None));
        Assert.Equal(2L, await fixture.ReadInt64Async("SELECT COUNT(*) FROM project_snapshots;"));

        await fixture.Store.SaveDiscoveryBatchAsync(
            source,
            [FixtureSummary(source, 61)],
            new HashSet<SourceProjectId>(),
            "anonymous",
            CancellationToken.None);
        await fixture.Store.SaveDiscoveryBatchAsync(
            source,
            [FixtureSummary(source, 61)],
            new HashSet<SourceProjectId>(),
            "anonymous",
            CancellationToken.None);

        Assert.Equal("full detail description", await fixture.ReadStringAsync(
            "SELECT description FROM projects WHERE source_id = @source AND site_project_id = @id;",
            ("@source", source.ToString()),
            ("@id", 61)));
        Assert.Equal("Enriched", await fixture.ReadStringAsync(
            "SELECT enrichment_status FROM projects WHERE source_id = @source AND site_project_id = @id;",
            ("@source", source.ToString()),
            ("@id", 61)));
        Assert.Equal(3L, await fixture.ReadInt64Async("SELECT COUNT(*) FROM project_snapshots;"));
    }

    [Fact]
    public async Task FailuresRemainDurableAndBecomeTerminalWithoutDeletingSummary()
    {
        using var fixture = new IngestionFixture();
        var source = NafezlySource.Instance.Id;
        await fixture.EnqueueAsync(source, 11);
        fixture.Enrichment.Handler = (_, _) => Task.FromResult(
            Result<ProjectDetails>.Err(new DomainError("TEST-001", "synthetic failure", "synthetic failure")));

        for (var attempt = 1; attempt <= AdminIngestionStore.MaxAttempts; attempt++)
        {
            if (attempt > 1)
            {
                await fixture.ExecuteNonQueryAsync(
                    "UPDATE admin_work_items SET status = 'retryable', due_at_utc = @now WHERE source_id = @source AND site_project_id = @id;",
                    ("@now", DateTimeOffset.UtcNow.ToString("O")),
                    ("@source", source.ToString()),
                    ("@id", 11));
            }

            Assert.Equal(1, await fixture.Processor.ProcessOneAsync(CancellationToken.None));
        }

        Assert.Equal(AdminIngestionStore.MaxAttempts, fixture.Enrichment.CallCount);
        Assert.Equal("failed", await fixture.ReadStringAsync(
            "SELECT status FROM admin_work_items WHERE source_id = @source AND site_project_id = @id;",
            ("@source", source.ToString()),
            ("@id", 11)));
        Assert.Equal(AdminIngestionStore.MaxAttempts, await fixture.ReadInt64Async(
            "SELECT attempt_count FROM admin_work_items WHERE source_id = @source AND site_project_id = @id;",
            ("@source", source.ToString()),
            ("@id", 11)));
        Assert.Equal("synthetic 11", await fixture.ReadStringAsync(
            "SELECT title FROM projects WHERE source_id = @source AND site_project_id = @id;",
            ("@source", source.ToString()),
            ("@id", 11)));
    }

    [Fact]
    public async Task PreExecutionReleaseDoesNotConsumeAttemptsOrTerminallyFail()
    {
        using var fixture = new IngestionFixture();
        var source = NafezlySource.Instance.Id;
        await fixture.EnqueueAsync(source, 12);

        DomainError[] releaseReasons =
        [
            IngestionErrors.Paused(),
            IngestionErrors.Disabled(),
            IngestionErrors.Cancelled(),
        ];

        foreach (var reason in releaseReasons)
        {
            await fixture.ExecuteNonQueryAsync(
                """
                UPDATE admin_work_items
                SET status = 'pending', due_at_utc = @now, attempt_count = @attempts
                WHERE source_id = @source AND site_project_id = @id;
                """,
                ("@now", DateTimeOffset.UtcNow.ToString("O")),
                ("@attempts", AdminIngestionStore.MaxAttempts),
                ("@source", source.ToString()),
                ("@id", 12));

            var lease = await fixture.Store.ClaimNextAsync(source, 1, CancellationToken.None);
            Assert.NotNull(lease);
            Assert.Equal(AdminIngestionStore.MaxAttempts, lease.Attempt);
            Assert.Equal(AdminIngestionStore.MaxAttempts, await fixture.ReadInt64Async(
                "SELECT attempt_count FROM admin_work_items WHERE source_id = @source AND site_project_id = @id;",
                ("@source", source.ToString()),
                ("@id", 12)));

            await fixture.Store.ReleaseLeaseAsync(
                lease,
                reason,
                TimeSpan.FromSeconds(30),
                CancellationToken.None);

            Assert.Equal("retryable", await fixture.ReadStringAsync(
                "SELECT status FROM admin_work_items WHERE source_id = @source AND site_project_id = @id;",
                ("@source", source.ToString()),
                ("@id", 12)));
            Assert.Equal(AdminIngestionStore.MaxAttempts, await fixture.ReadInt64Async(
                "SELECT attempt_count FROM admin_work_items WHERE source_id = @source AND site_project_id = @id;",
                ("@source", source.ToString()),
                ("@id", 12)));
            Assert.Equal(reason.Code, await fixture.ReadStringAsync(
                "SELECT last_error_code FROM admin_work_items WHERE source_id = @source AND site_project_id = @id;",
                ("@source", source.ToString()),
                ("@id", 12)));
        }
    }

    [Fact]
    public async Task ExecutionStartConsumesOneAttemptAndEnablesTerminalFailure()
    {
        using var fixture = new IngestionFixture();
        var source = NafezlySource.Instance.Id;
        await fixture.EnqueueAsync(source, 13);
        await fixture.ExecuteNonQueryAsync(
            """
            UPDATE admin_work_items SET attempt_count = @attempts
            WHERE source_id = @source AND site_project_id = @id;
            """,
            ("@attempts", AdminIngestionStore.MaxAttempts - 1),
            ("@source", source.ToString()),
            ("@id", 13));

        var lease = await fixture.Store.ClaimNextAsync(source, 1, CancellationToken.None);
        Assert.NotNull(lease);
        var execution = await fixture.Store.StartWorkExecutionAsync(lease, CancellationToken.None);
        Assert.NotNull(execution);
        Assert.Equal(AdminIngestionStore.MaxAttempts, execution.Attempt);
        Assert.Null(await fixture.Store.StartWorkExecutionAsync(lease, CancellationToken.None));
        Assert.Equal(AdminIngestionStore.MaxAttempts, await fixture.ReadInt64Async(
            "SELECT attempt_count FROM admin_work_items WHERE source_id = @source AND site_project_id = @id;",
            ("@source", source.ToString()),
            ("@id", 13)));

        await fixture.Store.MarkFailureAsync(
            execution,
            new DomainError("TEST-001", "synthetic failure", "synthetic failure"),
            terminal: false,
            missing: false,
            retryDelay: null,
            CancellationToken.None);

        Assert.Equal("failed", await fixture.ReadStringAsync(
            "SELECT status FROM admin_work_items WHERE source_id = @source AND site_project_id = @id;",
            ("@source", source.ToString()),
            ("@id", 13)));
    }

    [Fact]
    public void DwrrSchedulerReservesColdLaneUnderSaturation()
    {
        var scheduler = new DwrrScheduler();
        var lanes = new HashSet<int> { 1, 2, 3 };
        var selected = new List<int>();
        for (var index = 0; index < 11; index++)
        {
            var lane = scheduler.SelectLane(lanes, DateTimeOffset.UtcNow);
            Assert.NotNull(lane);
            selected.Add(lane!.Value);
        }

        Assert.Equal(6, selected.Count(lane => lane == 1));
        Assert.Equal(3, selected.Count(lane => lane == 2));
        Assert.Equal(2, selected.Count(lane => lane == 3));

        var hotAndCold = new DwrrScheduler();
        var sparseLanes = new HashSet<int> { 1, 3 };
        var sparse = new List<int>();
        for (var index = 0; index < 8; index++)
        {
            var lane = hotAndCold.SelectLane(sparseLanes, DateTimeOffset.UtcNow);
            Assert.NotNull(lane);
            sparse.Add(lane!.Value);
        }

        Assert.Contains(3, sparse);
        hotAndCold.FreezeColdLane(TimeSpan.FromMinutes(10));
        for (var index = 0; index < 6; index++)
        {
            Assert.Equal(1, hotAndCold.SelectLane(sparseLanes, DateTimeOffset.UtcNow));
        }
    }

    [Fact]
    public async Task DisabledSourceMakesNoDiscoveryOrEnrichmentCalls()
    {
        using var fixture = new IngestionFixture();
        var source = NafezlySource.Instance.Id;
        Assert.True(fixture.Enablement.TrySetEnabled(source, PlainBool.False).Applied.Value);
        await fixture.EnqueueAsync(source, 21);

        Assert.Equal(0, await fixture.Processor.ProcessOneAsync(CancellationToken.None));
        await fixture.Coordinator.ExecutePipelineAsync("pipeline:disabled-test", source.ToString(), null, CancellationToken.None);
        Assert.Equal(0, fixture.Discovery.CallCount);
        Assert.Equal(0, fixture.Enrichment.CallCount);
    }

    [Fact]
    public async Task BusyDiscoveryLeaseIsRecordedAsSkippedNotSucceeded()
    {
        using var fixture = new IngestionFixture();
        var source = NafezlySource.Instance.Id;
        await fixture.ExecuteNonQueryAsync(
            """
            UPDATE admin_source_state
            SET discovery_lease_token = @token, discovery_lease_until_utc = @until
            WHERE source_id = @source;
            """,
            ("@token", "other-worker"),
            ("@until", DateTimeOffset.UtcNow.AddMinutes(5).ToString("O")),
            ("@source", source.ToString()));

        await fixture.Coordinator.ExecutePipelineAsync("pipeline:busy-test", source.ToString(), null, CancellationToken.None);

        Assert.Equal(0, fixture.Discovery.CallCount);
        Assert.Equal("skipped", await fixture.ReadStringAsync(
            "SELECT status FROM job_runs WHERE logical_run_key = @key;",
            ("@key", "pipeline:busy-test")));
    }

    [Fact]
    public async Task BatchProcessingIsBounded()
    {
        using var fixture = new IngestionFixture();
        var source = NafezlySource.Instance.Id;
        var summaries = Enumerable.Range(1, 75)
            .Select(id => FixtureSummary(source, id))
            .ToArray();
        await fixture.Store.SaveDiscoveryBatchAsync(
            source,
            summaries,
            summaries.Select(summary => new SourceProjectId(source, summary.ProjectId)).ToHashSet(),
            "anonymous",
            CancellationToken.None);

        Assert.Equal(10, await fixture.Processor.ProcessBatchAsync(10, CancellationToken.None));
        Assert.Equal(10, fixture.Enrichment.CallCount);
        Assert.Equal(65, await fixture.ReadInt64Async(
            "SELECT COUNT(*) FROM admin_work_items WHERE source_id = @source AND status IN ('pending', 'retryable', 'processing');",
            ("@source", source.ToString())));
    }

    [Fact]
    public async Task RunNowIsIdempotentAndStatusIsTruthful()
    {
        using var fixture = new IngestionFixture();
        var source = NafezlySource.Instance.Id;
        await fixture.EnqueueAsync(source, 31);

        var firstRequest = fixture.Coordinator.RunNowAsync(source.ToString(), CancellationToken.None);
        var secondRequest = fixture.Coordinator.RunNowAsync(source.ToString(), CancellationToken.None);
        var responses = await Task.WhenAll(firstRequest, secondRequest);
        var first = responses[0];
        var second = responses[1];
        Assert.True(first.IsOk);
        Assert.True(second.IsOk);
        Assert.Equal(first.Value.OperationId, second.Value.OperationId);
        Assert.Single(fixture.Jobs.Created);
        Assert.Equal(nameof(MostaqlK.Admin.Jobs.PipelineJobs.PipelineDispatcher), fixture.Jobs.Created[0].Method.Name);
        Assert.Contains(first.Value.OperationId, fixture.Jobs.Created[0].Args.OfType<string>());

        var status = await fixture.Coordinator.GetStatusAsync(CancellationToken.None);
        Assert.True(status.IsOk);
        Assert.True(status.Value.IsRunning);
        Assert.Equal(2, status.Value.ConfiguredWorkers);
        Assert.Equal(1, status.Value.QueueDepth);
        Assert.Equal(status.Value.Sources.Sum(item => item.RequestsPerMinute), status.Value.RequestsPerMinute);
        Assert.All(status.Value.Sources, item => Assert.InRange(item.RequestsPerMinute, 1, 28));
        Assert.Contains(status.Value.Sources, item => item.Source == source.ToString() && item.Enabled);

        await fixture.Coordinator.SetRunningAsync(false, CancellationToken.None);
        Assert.False(fixture.Settings.GetGlobal(SettingsKeys.IsPollingActive, true));
        Assert.False(fixture.Signal.IsAcceptingWork.Value);
        var paused = await fixture.Coordinator.GetStatusAsync(CancellationToken.None);
        Assert.False(paused.Value.IsRunning);

        await fixture.Coordinator.SetRunningAsync(true, CancellationToken.None);
        Assert.True(fixture.Signal.IsAcceptingWork.Value);
    }

    [Theory]
    [InlineData("succeeded")]
    [InlineData("failed")]
    public async Task RunNowAfterFinishedRunInSameMinuteCreatesNewInvocation(string finishedStatus)
    {
        using var fixture = new IngestionFixture();
        var source = NafezlySource.Instance.Id;

        var first = await fixture.Coordinator.RunNowAsync(source.ToString(), CancellationToken.None);
        Assert.True(first.IsOk);
        await fixture.ExecuteNonQueryAsync(
            """
            UPDATE job_runs
            SET status = @status, finished_at_utc = @finished
            WHERE logical_run_key = @key;
            """,
            ("@status", finishedStatus),
            ("@finished", DateTimeOffset.UtcNow.ToString("O")),
            ("@key", first.Value.OperationId));

        var second = await fixture.Coordinator.RunNowAsync(source.ToString(), CancellationToken.None);
        Assert.True(second.IsOk);
        Assert.NotEqual(first.Value.OperationId, second.Value.OperationId);
        Assert.Equal(2, fixture.Jobs.Created.Count);
        Assert.Contains(second.Value.OperationId, fixture.Jobs.Created[1].Args.OfType<string>());
    }

    [Fact]
    public async Task StartupRecoveryRepairsRunInsertedBeforeEnqueueAndExecutesOnce()
    {
        using var fixture = new IngestionFixture();
        var source = NafezlySource.Instance.Id;
        var orphan = await fixture.Store.CreateManualRunAsync("pipeline", source.ToString(), CancellationToken.None);
        Assert.Null(orphan.HangfireJobId);

        var restarted = fixture.CreateCoordinator();
        Assert.True(await restarted.RecoverManualRunsAsync(CancellationToken.None));
        var retry = await restarted.RunNowAsync(source.ToString(), CancellationToken.None);

        Assert.True(retry.IsOk);
        Assert.Equal(orphan.LogicalRunKey, retry.Value.OperationId);
        Assert.Single(fixture.Jobs.Created);
        await ExecuteManualJobsAsync(fixture, restarted, source.ToString());
        Assert.Equal(1, fixture.Discovery.CallCount);
        Assert.Equal("succeeded", await fixture.ReadStringAsync(
            "SELECT status FROM job_runs WHERE logical_run_key = @key;",
            ("@key", orphan.LogicalRunKey)));
    }

    [Fact]
    public async Task HostedStartupReconcilesOrphanBeforeServingRequests()
    {
        using var fixture = new IngestionFixture();
        var source = NafezlySource.Instance.Id;
        var orphan = await fixture.Store.CreateManualRunAsync("pipeline", source.ToString(), CancellationToken.None);
        var restarted = fixture.CreateCoordinator();

        await restarted.StartAsync(CancellationToken.None);

        Assert.Single(fixture.Jobs.Created);
        var persisted = await fixture.Store.GetRunAsync(orphan.LogicalRunKey, CancellationToken.None);
        Assert.NotNull(persisted);
        Assert.NotNull(persisted.HangfireJobId);
    }

    [Fact]
    public async Task HostingStartupRegistersCoordinatorAsHostedService()
    {
        using var fixture = new IngestionFixture();
        var builder = WebApplication.CreateBuilder();
        new PipelineCoordinatorHostingStartup().Configure(builder.WebHost);
        builder.Services.AddSingleton(fixture.Coordinator);
        await using var app = builder.Build();

        var hosted = Assert.Single(app.Services.GetServices<IHostedService>().OfType<PipelineCoordinator>());

        Assert.Same(fixture.Coordinator, hosted);
    }

    [Fact]
    public async Task RunNowRepairsCrashAfterEnqueueAndDuplicateJobsExecuteOnlyOnce()
    {
        using var fixture = new IngestionFixture();
        var source = NafezlySource.Instance.Id;
        fixture.Jobs.AfterCreateFailure = new OperationCanceledException("simulated crash after enqueue");

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            fixture.Coordinator.RunNowAsync(source.ToString(), CancellationToken.None));
        var runKey = await fixture.ReadStringAsync(
            "SELECT logical_run_key FROM job_runs ORDER BY created_at_utc DESC LIMIT 1;");
        Assert.NotNull(runKey);
        var orphan = await fixture.Store.GetRunAsync(runKey!, CancellationToken.None);
        Assert.NotNull(orphan);
        Assert.Equal("queued", orphan.Status);
        Assert.Null(orphan.HangfireJobId);
        Assert.Single(fixture.Jobs.Created);

        fixture.Jobs.AfterCreateFailure = null;
        var restarted = fixture.CreateCoordinator();
        var retry = await restarted.RunNowAsync(source.ToString(), CancellationToken.None);

        Assert.True(retry.IsOk);
        Assert.Equal(runKey, retry.Value.OperationId);
        Assert.Equal(2, fixture.Jobs.Created.Count);
        await ExecuteManualJobsAsync(fixture, restarted, source.ToString());
        Assert.Equal(1, fixture.Discovery.CallCount);
        Assert.Equal("succeeded", await fixture.ReadStringAsync(
            "SELECT status FROM job_runs WHERE logical_run_key = @key;",
            ("@key", runKey)));
    }

    [Fact]
    public async Task RunNowCoalescesCrashAfterBindWithoutEnqueueingAgain()
    {
        using var fixture = new IngestionFixture();
        var source = NafezlySource.Instance.Id;
        fixture.Audit.SuccessFailure = new OperationCanceledException("simulated crash after bind");

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            fixture.Coordinator.RunNowAsync(source.ToString(), CancellationToken.None));
        var runKey = await fixture.ReadStringAsync(
            "SELECT logical_run_key FROM job_runs ORDER BY created_at_utc DESC LIMIT 1;");
        Assert.NotNull(runKey);
        var bound = await fixture.Store.GetRunAsync(runKey!, CancellationToken.None);
        Assert.NotNull(bound);
        Assert.Equal("queued", bound.Status);
        Assert.NotNull(bound.HangfireJobId);
        Assert.Single(fixture.Jobs.Created);

        fixture.Audit.SuccessFailure = null;
        var restarted = fixture.CreateCoordinator();
        var retry = await restarted.RunNowAsync(source.ToString(), CancellationToken.None);

        Assert.True(retry.IsOk);
        Assert.Equal(runKey, retry.Value.OperationId);
        Assert.Single(fixture.Jobs.Created);
        await ExecuteManualJobsAsync(fixture, restarted, source.ToString());
        Assert.Equal(1, fixture.Discovery.CallCount);
        Assert.Equal("succeeded", await fixture.ReadStringAsync(
            "SELECT status FROM job_runs WHERE logical_run_key = @key;",
            ("@key", runKey)));
    }

    [Fact]
    public async Task SourceEnablementPersistsThroughSettingsAndKeepsOneSourceEnabled()
    {
        using var fixture = new IngestionFixture();
        var mostaql = MostaqlSource.Instance.Id;
        var nafezly = NafezlySource.Instance.Id;
        Assert.True((await fixture.Coordinator.SetSourceEnabledAsync(nafezly.ToString(), false, CancellationToken.None)).IsOk);
        Assert.False(fixture.Enablement.IsEnabled(nafezly));
        Assert.Contains(nafezly.ToString(), fixture.Settings.GetGlobal(SettingsKeys.DisabledPlatforms, string.Empty).Split(','));
        var disabledStatus = await fixture.Coordinator.GetStatusAsync(CancellationToken.None);
        Assert.Equal(28, disabledStatus.Value.RequestsPerMinute);

        var refused = await fixture.Coordinator.SetSourceEnabledAsync(mostaql.ToString(), false, CancellationToken.None);
        Assert.True(refused.IsError);
        Assert.Equal(IngestionErrors.LastEnabledSource().Code, refused.Error.Code);
        Assert.True(fixture.Enablement.IsEnabled(mostaql));

        Assert.True((await fixture.Coordinator.SetSourceEnabledAsync(nafezly.ToString(), true, CancellationToken.None)).IsOk);
        Assert.True(fixture.Enablement.IsEnabled(nafezly));
    }

    [Fact]
    public async Task CancellationReleasesLeaseForRecovery()
    {
        using var fixture = new IngestionFixture();
        var source = NafezlySource.Instance.Id;
        await fixture.EnqueueAsync(source, 41);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Enrichment.Handler = async (_, cancellationToken) =>
        {
            started.SetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            throw new InvalidOperationException("unreachable");
        };

        using var cancellation = new CancellationTokenSource();
        var processing = fixture.Processor.ProcessOneAsync(cancellation.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await processing);

        Assert.Equal("retryable", await fixture.ReadStringAsync(
            "SELECT status FROM admin_work_items WHERE source_id = @source AND site_project_id = @id;",
            ("@source", source.ToString()),
            ("@id", 41)));
        Assert.Null(await fixture.ReadStringAsync(
            "SELECT lease_token FROM admin_work_items WHERE source_id = @source AND site_project_id = @id;",
            ("@source", source.ToString()),
            ("@id", 41)));
        Assert.Equal(1, await fixture.ReadInt64Async(
            "SELECT attempt_count FROM admin_work_items WHERE source_id = @source AND site_project_id = @id;",
            ("@source", source.ToString()),
            ("@id", 41)));
    }

    [Fact]
    public async Task LongEnrichmentRenewsItsWorkLease()
    {
        using var fixture = new IngestionFixture();
        var source = NafezlySource.Instance.Id;
        await fixture.EnqueueAsync(source, 42);
        fixture.Enrichment.Handler = async (key, _) =>
        {
            var before = await fixture.ReadStringAsync(
                "SELECT lease_until_utc FROM admin_work_items WHERE source_id = @source AND site_project_id = @id;",
                ("@source", key.Source.ToString()),
                ("@id", key.ProjectId));
            await Task.Delay(120);
            var after = await fixture.ReadStringAsync(
                "SELECT lease_until_utc FROM admin_work_items WHERE source_id = @source AND site_project_id = @id;",
                ("@source", key.Source.ToString()),
                ("@id", key.ProjectId));
            Assert.True(DateTimeOffset.Parse(after!) > DateTimeOffset.Parse(before!));
            return Result<ProjectDetails>.Ok(FixtureDetails(key.Source, key.ProjectId, "heartbeat"));
        };

        Assert.Equal(1, await fixture.Processor.ProcessOneAsync(CancellationToken.None));
    }

    [Fact]
    public async Task EnrichmentRefreshesFtsAfterReplacingSkills()
    {
        using var fixture = new IngestionFixture();
        var source = NafezlySource.Instance.Id;
        await fixture.EnqueueAsync(source, 43);
        fixture.Enrichment.Handler = (key, _) =>
        {
            var details = FixtureDetails(key.Source, key.ProjectId, "fts");
            details.Skills.Add(new ProjectSkill { Name = "new-skill" });
            return Task.FromResult(Result<ProjectDetails>.Ok(details));
        };

        Assert.Equal(1, await fixture.Processor.ProcessOneAsync(CancellationToken.None));
        var skills = await fixture.ReadStringAsync(
            "SELECT skills FROM projects_fts WHERE project_id = @id;",
            ("@id", fixture.Registry.ToInternalId(new SourceProjectId(source, 43))));
        Assert.Contains("new-skill", skills);
    }

    [Fact]
    public async Task TransportFailureContaining404InUrlDoesNotMarkProjectMissing()
    {
        using var fixture = new IngestionFixture();
        var source = NafezlySource.Instance.Id;
        await fixture.EnqueueAsync(source, 12);
        fixture.Enrichment.Handler = (_, _) => Task.FromResult(
            Result<ProjectDetails>.Err(new DomainError(
                "HTTP-001",
                "HTTP request to 'https://example.invalid/projects/404' failed: connection reset.",
                "Synthetic transport failure.")));

        for (var attempt = 1; attempt <= 2; attempt++)
        {
            if (attempt > 1)
            {
                await fixture.ExecuteNonQueryAsync(
                    "UPDATE admin_work_items SET status = 'retryable', due_at_utc = @now WHERE source_id = @source AND site_project_id = @id;",
                    ("@now", DateTimeOffset.UtcNow.ToString("O")),
                    ("@source", source.ToString()),
                    ("@id", 12));
            }

            Assert.Equal(1, await fixture.Processor.ProcessOneAsync(CancellationToken.None));
        }

        Assert.Equal("Active", await fixture.ReadStringAsync(
            "SELECT tracking_state FROM admin_project_state WHERE source_id = @source AND site_project_id = @id;",
            ("@source", source.ToString()),
            ("@id", 12)));
        Assert.Equal(0, await fixture.ReadInt64Async(
            "SELECT missing_count FROM admin_project_state WHERE source_id = @source AND site_project_id = @id;",
            ("@source", source.ToString()),
            ("@id", 12)));
    }

    [Fact]
    public async Task LifecycleDispatcherEnqueuesDueWorkAndSnapshotsAreAppendOnly()
    {
        using var fixture = new IngestionFixture();
        var source = NafezlySource.Instance.Id;
        await fixture.EnqueueAsync(source, 51);
        fixture.Enrichment.Handler = (key, _) => Task.FromResult(
            Result<ProjectDetails>.Ok(FixtureDetails(key.Source, key.ProjectId, "first", proposalCount: 1)));
        Assert.Equal(1, await fixture.Processor.ProcessOneAsync(CancellationToken.None));
        Assert.Equal(2L, await fixture.ReadInt64Async("SELECT COUNT(*) FROM project_snapshots;"));

        await fixture.ExecuteNonQueryAsync(
            "UPDATE admin_project_state SET next_recheck_at_utc = @now WHERE source_id = @source AND site_project_id = @id;",
            ("@now", DateTimeOffset.UtcNow.AddMinutes(-1).ToString("O")),
            ("@source", source.ToString()),
            ("@id", 51));
        fixture.Enrichment.Handler = (key, _) => Task.FromResult(
            Result<ProjectDetails>.Ok(FixtureDetails(key.Source, key.ProjectId, "second", proposalCount: 2)));

        await fixture.Coordinator.ExecuteLifecycleAsync("lifecycle:test", source.ToString(), null, CancellationToken.None);
        Assert.Equal(1L, await fixture.ReadInt64Async(
            "SELECT COUNT(*) FROM admin_work_items WHERE source_id = @source AND kind = 'lifecycle' AND status = 'pending';",
            ("@source", source.ToString())));
        Assert.Equal(1, await fixture.Processor.ProcessOneAsync(CancellationToken.None));
        Assert.Equal(3L, await fixture.ReadInt64Async("SELECT COUNT(*) FROM project_snapshots;"));
        Assert.True(await fixture.ReadInt64Async("SELECT COUNT(*) FROM lifecycle_events;") >= 2);
    }

    [Fact]
    public async Task ReopenResetsDeletionStateAndFailedLifecycleWork()
    {
        using var fixture = new IngestionFixture();
        var source = NafezlySource.Instance.Id;
        await fixture.EnqueueAsync(source, 52);
        var now = DateTimeOffset.UtcNow;

        await fixture.ExecuteNonQueryAsync(
            """
            UPDATE admin_project_state
            SET tracking_state = 'Settled', missing_count = 2, close_reason = 'Deleted',
                next_recheck_at_utc = NULL
            WHERE source_id = @source AND site_project_id = @id;
            """,
            ("@source", source.ToString()),
            ("@id", 52));
        await fixture.ExecuteNonQueryAsync(
            """
            INSERT INTO admin_work_items
                (source_id, site_project_id, kind, status, lane, due_at_utc,
                 interval_minutes, attempt_count, created_at_utc, last_error_code,
                 last_error_at_utc, completed_at_utc)
            VALUES
                (@source, @id, 'lifecycle', 'failed', 3, @now, 60, 5, @now,
                 'TEST-FAILED', @now, @now);
            """,
            ("@source", source.ToString()),
            ("@id", 52),
            ("@now", now.ToString("O")));

        var reopened = await fixture.Store.SaveDiscoveryBatchAsync(
            source,
            [FixtureSummary(source, 52)],
            new HashSet<SourceProjectId>(),
            "anonymous",
            CancellationToken.None);

        Assert.Equal(1, reopened.Reopened);
        Assert.Equal("Active", await fixture.ReadStringAsync(
            "SELECT tracking_state FROM admin_project_state WHERE source_id = @source AND site_project_id = @id;",
            ("@source", source.ToString()),
            ("@id", 52)));
        Assert.Equal(0, await fixture.ReadInt64Async(
            "SELECT missing_count FROM admin_project_state WHERE source_id = @source AND site_project_id = @id;",
            ("@source", source.ToString()),
            ("@id", 52)));
        Assert.Null(await fixture.ReadStringAsync(
            "SELECT close_reason FROM admin_project_state WHERE source_id = @source AND site_project_id = @id;",
            ("@source", source.ToString()),
            ("@id", 52)));
        Assert.NotNull(await fixture.ReadStringAsync(
            "SELECT next_recheck_at_utc FROM admin_project_state WHERE source_id = @source AND site_project_id = @id;",
            ("@source", source.ToString()),
            ("@id", 52)));
        Assert.Equal("pending", await fixture.ReadStringAsync(
            """
            SELECT status FROM admin_work_items
            WHERE source_id = @source AND site_project_id = @id AND kind = 'lifecycle';
            """,
            ("@source", source.ToString()),
            ("@id", 52)));
        Assert.Equal(1, await fixture.ReadInt64Async(
            """
            SELECT lane FROM admin_work_items
            WHERE source_id = @source AND site_project_id = @id AND kind = 'lifecycle';
            """,
            ("@source", source.ToString()),
            ("@id", 52)));
        Assert.Equal(0, await fixture.ReadInt64Async(
            """
            SELECT attempt_count FROM admin_work_items
            WHERE source_id = @source AND site_project_id = @id AND kind = 'lifecycle';
            """,
            ("@source", source.ToString()),
            ("@id", 52)));
        Assert.Null(await fixture.ReadStringAsync(
            """
            SELECT last_error_code FROM admin_work_items
            WHERE source_id = @source AND site_project_id = @id AND kind = 'lifecycle';
            """,
            ("@source", source.ToString()),
            ("@id", 52)));

        await fixture.ExecuteNonQueryAsync(
            """
            UPDATE admin_work_items SET status = 'completed'
            WHERE source_id = @source AND site_project_id = @id AND kind = 'enrichment';
            """,
            ("@source", source.ToString()),
            ("@id", 52));
        var lifecycleLease = await fixture.Store.ClaimNextAsync(source, 1, CancellationToken.None);
        Assert.NotNull(lifecycleLease);
        Assert.Equal(IngestionWorkKind.Lifecycle, lifecycleLease.Kind);
    }

    [Fact]
    public async Task PauseAfterClaimReleasesWithoutStartingAnAttempt()
    {
        var readinessStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var readinessGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var fixture = new IngestionFixture(() =>
        {
            readinessStarted.SetResult();
            return readinessGate.Task;
        });
        var source = NafezlySource.Instance.Id;
        await fixture.EnqueueAsync(source, 14);

        var processing = fixture.Processor.ProcessOneAsync(CancellationToken.None);
        await readinessStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True((await fixture.Coordinator.SetRunningAsync(false, CancellationToken.None)).IsOk);
        readinessGate.SetResult();

        Assert.Equal(1, await processing.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(0, fixture.Enrichment.CallCount);
        Assert.Equal(0, await fixture.ReadInt64Async(
            "SELECT attempt_count FROM admin_work_items WHERE source_id = @source AND site_project_id = @id;",
            ("@source", source.ToString()),
            ("@id", 14)));
        Assert.Equal("retryable", await fixture.ReadStringAsync(
            "SELECT status FROM admin_work_items WHERE source_id = @source AND site_project_id = @id;",
            ("@source", source.ToString()),
            ("@id", 14)));
        Assert.Equal(IngestionErrors.Paused().Code, await fixture.ReadStringAsync(
            "SELECT last_error_code FROM admin_work_items WHERE source_id = @source AND site_project_id = @id;",
            ("@source", source.ToString()),
            ("@id", 14)));
    }

    [Fact]
    public async Task ReadinessGatePrecedesNetwork()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var fixture = new IngestionFixture(() => gate.Task);
        var source = NafezlySource.Instance.Id;
        await fixture.EnqueueAsync(source, 61);

        var processing = fixture.Processor.ProcessOneAsync(CancellationToken.None);
        await Task.Delay(50);
        Assert.Equal(0, fixture.Enrichment.CallCount);
        Assert.False(processing.IsCompleted);
        gate.SetResult();
        Assert.Equal(1, await processing.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(1, fixture.Enrichment.CallCount);
    }

    [Fact]
    public async Task AnonymousModeIsPersistedAndSessionRequiredEnrichmentDoesNotCallNetwork()
    {
        using var fixture = new IngestionFixture();
        var source = MostaqlSource.Instance.Id;
        fixture.MostaqlDiscovery.Handler = _ => Task.FromResult(
            Result<IReadOnlyList<ProjectSummary>>.Ok([FixtureSummary(source, 71)]));

        await fixture.Coordinator.ExecutePipelineAsync("pipeline:anonymous-test", source.ToString(), null, CancellationToken.None);
        Assert.Equal(1, fixture.MostaqlDiscovery.CallCount);
        Assert.Equal("anonymous", await fixture.ReadStringAsync(
            "SELECT auth_mode FROM admin_source_state WHERE source_id = @source;",
            ("@source", source.ToString())));

        Assert.Equal(1, await fixture.Processor.ProcessOneAsync(CancellationToken.None));
        Assert.Equal(0, fixture.MostaqlEnrichment.CallCount);
        Assert.Equal(IngestionErrors.SessionRequired(source).Code, await fixture.ReadStringAsync(
            "SELECT last_error_code FROM admin_work_items WHERE source_id = @source AND site_project_id = @id;",
            ("@source", source.ToString()),
            ("@id", 71)));
    }

    [Fact]
    public async Task IncompleteDetailsAreStoredAsTerminalFailureNotSuccess()
    {
        using var fixture = new IngestionFixture();
        var source = NafezlySource.Instance.Id;
        await fixture.EnqueueAsync(source, 81);
        fixture.Enrichment.Handler = (key, _) =>
        {
            var details = FixtureDetails(key.Source, key.ProjectId, "partial");
            details.EnrichmentStatus = EnrichmentStatus.Failed;
            details.EnrichedAt = null;
            return Task.FromResult(Result<ProjectDetails>.Ok(details));
        };

        Assert.Equal(1, await fixture.Processor.ProcessOneAsync(CancellationToken.None));
        Assert.Equal("failed", await fixture.ReadStringAsync(
            "SELECT status FROM admin_work_items WHERE source_id = @source AND site_project_id = @id;",
            ("@source", source.ToString()),
            ("@id", 81)));
        Assert.Equal("synthetic summary", await fixture.ReadStringAsync(
            "SELECT description FROM projects WHERE source_id = @source AND site_project_id = @id;",
            ("@source", source.ToString()),
            ("@id", 81)));
        Assert.Equal("Failed", await fixture.ReadStringAsync(
            "SELECT enrichment_status FROM projects WHERE source_id = @source AND site_project_id = @id;",
            ("@source", source.ToString()),
            ("@id", 81)));
    }

    [Fact]
    public void AdaptiveRateLimitHalvesBudgetAndRecoversAfterCleanWindow()
    {
        var conservative = new SourceRateController(2);
        Assert.Equal(2, conservative.EffectiveRpm);
        conservative.OnRateLimited();
        Assert.Equal(1, conservative.EffectiveRpm);
        Assert.False(conservative.HasWorkBudget);

        var now = DateTimeOffset.UtcNow;
        conservative.OnSuccess(now);
        conservative.MaybeRecover(now.AddMinutes(6));
        Assert.Equal(2, conservative.EffectiveRpm);
        Assert.True(conservative.HasWorkBudget);

        var higher = new SourceRateController(28);
        higher.OnRateLimited();
        Assert.InRange(higher.EffectiveRpm, 14.0, 15.0);
    }

    [Fact]
    public void RefreshBaseRaisesWorkBudgetFromTwoToTwentyEight()
    {
        var rate = new SourceRateController(2);

        rate.RefreshBase(28);

        Assert.Equal(28, rate.EffectiveRpm);
        Assert.True(rate.HasWorkBudget);
    }

    [Fact]
    public void RefreshBasePreservesFrozenPenaltyAndStartsCleanRecovery()
    {
        var rate = new SourceRateController(2);
        rate.OnRateLimited();
        Assert.Equal(1, rate.EffectiveRpm);
        Assert.False(rate.HasWorkBudget);

        var refreshedAt = DateTimeOffset.UtcNow;
        rate.RefreshBase(28);

        Assert.Equal(27, rate.EffectiveRpm);
        Assert.True(rate.HasWorkBudget);
        rate.MaybeRecover(refreshedAt.AddMinutes(4));
        Assert.Equal(27, rate.EffectiveRpm);
        rate.MaybeRecover(refreshedAt.AddMinutes(6));
        Assert.Equal(28, rate.EffectiveRpm);
    }

    [Fact]
    public async Task ShutdownStopsAcceptingWork()
    {
        using var fixture = new IngestionFixture();
        var service = new IngestionBackgroundService(
            fixture.Processor,
            fixture.Signal,
            fixture.Options,
            NullLogger<IngestionBackgroundService>.Instance);
        await service.StartAsync(CancellationToken.None);
        Assert.True(fixture.Signal.IsAcceptingWork.Value);
        await service.StopAsync(CancellationToken.None);
        Assert.False(fixture.Signal.IsAcceptingWork.Value);
    }

    private static LifecycleDecision ActiveDecision() => new(
        TrackingState.Active,
        1,
        2,
        DateTimeOffset.UtcNow.AddMinutes(2),
        0);

    private static ProjectSummary FixtureSummary(SourceId source, long id) => new()
    {
        Source = source,
        ProjectId = id,
        Title = $"synthetic {id}",
        Url = $"https://invalid.example/{source.ToString()}/{id}",
        ClientName = "synthetic owner",
        Description = "synthetic summary",
        ProposalCount = 0,
        EnrichmentStatus = EnrichmentStatus.Pending,
    };

    private static ProjectDetails FixtureDetails(
        SourceId source,
        long id,
        string description,
        int proposalCount = 1) => new()
        {
            Source = source,
            ProjectId = id,
            Title = $"synthetic {id}",
            Url = $"https://invalid.example/{source.ToString()}/{id}",
            Description = description,
            ProjectStatus = "synthetic-open",
            ProposalCount = proposalCount,
            Owner = new Owner { Source = source, OwnerId = 42, Name = "synthetic owner" },
            EnrichmentStatus = EnrichmentStatus.Enriched,
            EnrichedAt = DateTimeOffset.UtcNow,
        };

    private sealed class FakeAuditService : IAdminAuditService
    {
        public Exception? AttemptFailure { get; set; }
        public Exception? SuccessFailure { get; set; }

        public Task RecordAsync(string action, string target, string outcome, string? errorCode = null, object? payload = null, CancellationToken cancellationToken = default)
        {
            if (string.Equals(outcome, "attempt", StringComparison.Ordinal) && AttemptFailure is not null)
            {
                throw AttemptFailure;
            }

            if (string.Equals(outcome, "success", StringComparison.Ordinal) && SuccessFailure is not null)
            {
                throw SuccessFailure;
            }

            return Task.CompletedTask;
        }

        public Task RecordSystemAsync(string action, string target, string outcome, string? errorCode = null, object? payload = null, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private static async Task ExecuteManualJobsAsync(
        IngestionFixture fixture,
        PipelineCoordinator coordinator,
        string source)
    {
        var executions = fixture.Jobs.Created.Select((job, index) =>
        {
            var logicalRunKey = job.Args.OfType<string>().Single(value =>
                value.StartsWith("pipeline:manual:", StringComparison.Ordinal));
            return coordinator.ExecutePipelineAsync(
                logicalRunKey,
                source,
                fixture.Jobs.CreatedIds[index],
                CancellationToken.None);
        }).ToArray();
        await Task.WhenAll(executions);
    }

    private sealed class IngestionFixture : IDisposable
    {
        private readonly string _directory;

        public IngestionFixture(Func<Task>? readinessInitialization = null)
        {
            _directory = Path.Combine(Path.GetTempPath(), "mostaqlk-admin-ingestion", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
            var databasePath = Path.Combine(_directory, "admin_live.db");
            Factory = new SqliteConnectionFactory(databasePath);
            Registry = new SourceRegistry([MostaqlSource.Instance, NafezlySource.Instance]);
            Store = new AdminIngestionStore(Factory, Registry);
            Store.InitializeSources(Registry.All.Select(descriptor => descriptor.Id));
            Settings = new MemorySettingsRepository();
            foreach (var descriptor in Registry.All)
            {
                Settings.Set(descriptor.Id, SettingsKeys.MaxRequestsPerMinute, 28);
            }

            Enablement = new PlatformEnablement(Settings, Registry);
            Readiness = new SourceReadiness();
            Readiness.Initialize(readinessInitialization ?? (() => Task.CompletedTask));
            var jars = new CookieJarProvider(Registry.All);
            Cookies = new CookieStoreProvider(Registry.All, new EmptySecretRepository(), jars);
            Options = new AdminOptions { HangfireWorkerCount = 2 };
            Runtimes = new SourceRuntimeCollection(
                Registry,
                Options,
                Settings,
                _ => new SourceRateController(28, paceRequests: false));
            Signal = new IngestionWorkSignal();
            Discovery = new FakeDiscovery(NafezlySource.Instance.Id);
            MostaqlDiscovery = new FakeDiscovery(MostaqlSource.Instance.Id);
            Enrichment = new FakeEnrichment(NafezlySource.Instance.Id);
            MostaqlEnrichment = new FakeEnrichment(MostaqlSource.Instance.Id);
            Discoveries = [MostaqlDiscovery, Discovery];
            Enrichments = [MostaqlEnrichment, Enrichment];
            Access = new SourceAccessPolicy(
                Registry,
                Cookies,
                Readiness,
                Store,
                NullLogger<SourceAccessPolicy>.Instance);
            Processor = new IngestionProcessor(
                Store,
                Registry,
                Enrichments,
                Settings,
                Enablement,
                Runtimes,
                Access,
                Signal,
                NullLogger<IngestionProcessor>.Instance,
                heartbeatInterval: TimeSpan.FromMilliseconds(25));
            Jobs = new FakeBackgroundJobClient();
            Audit = new FakeAuditService();
            Coordinator = CreateCoordinator();
        }

        public SqliteConnectionFactory Factory { get; }
        public SourceRegistry Registry { get; }
        public AdminIngestionStore Store { get; }
        public MemorySettingsRepository Settings { get; }
        public PlatformEnablement Enablement { get; }
        public SourceReadiness Readiness { get; }
        public CookieStoreProvider Cookies { get; }
        public AdminOptions Options { get; }
        public SourceRuntimeCollection Runtimes { get; }
        public IngestionWorkSignal Signal { get; }
        public FakeDiscovery Discovery { get; }
        public FakeDiscovery MostaqlDiscovery { get; }
        public FakeEnrichment Enrichment { get; }
        public FakeEnrichment MostaqlEnrichment { get; }
        public FakeDiscovery[] Discoveries { get; }
        public FakeEnrichment[] Enrichments { get; }
        public SourceAccessPolicy Access { get; }
        public IngestionProcessor Processor { get; }
        public FakeBackgroundJobClient Jobs { get; }
        public FakeAuditService Audit { get; }
        public PipelineCoordinator Coordinator { get; }

        public PipelineCoordinator CreateCoordinator() => new(
            Store,
            Registry,
            new ProjectRepository(Factory, Registry),
            Discoveries,
            Settings,
            Enablement,
            Runtimes,
            Access,
            Signal,
            Jobs,
            Audit,
            NullLogger<PipelineCoordinator>.Instance);

        public async Task EnqueueAsync(SourceId source, long id)
        {
            var summary = FixtureSummary(source, id);
            await Store.SaveDiscoveryBatchAsync(
                source,
                [summary],
                new HashSet<SourceProjectId> { new(source, id) },
                "anonymous",
                CancellationToken.None);
        }

        public async Task ExecuteNonQueryAsync(string sql, params (string Name, object Value)[] parameters)
        {
            using var connection = Factory.CreateConnection();
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            foreach (var (name, value) in parameters)
            {
                command.Parameters.AddWithValue(name, value);
            }

            await command.ExecuteNonQueryAsync();
        }

        public async Task<string?> ReadStringAsync(string sql, params (string Name, object Value)[] parameters)
        {
            using var connection = Factory.CreateConnection();
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            foreach (var (name, value) in parameters)
            {
                command.Parameters.AddWithValue(name, value);
            }

            var result = await command.ExecuteScalarAsync();
            return result is null or DBNull ? null : Convert.ToString(result);
        }

        public async Task<long> ReadInt64Async(string sql, params (string Name, object Value)[] parameters)
        {
            using var connection = Factory.CreateConnection();
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            foreach (var (name, value) in parameters)
            {
                command.Parameters.AddWithValue(name, value);
            }

            return Convert.ToInt64(await command.ExecuteScalarAsync());
        }

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try
            {
                Directory.Delete(_directory, recursive: true);
            }
            catch (IOException)
            {
                // A transient SQLite handle may outlive the test on Windows; the unique temp
                // directory contains no user data and the OS will reclaim it.
            }
        }
    }

    private sealed class MemorySettingsRepository : ISettingsRepository
    {
        private readonly object _gate = new();
        private readonly Dictionary<string, object> _global = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Dictionary<string, object>> _sources = new(StringComparer.Ordinal);

        public T Get<T>(SourceId source, string key, T fallback)
        {
            lock (_gate)
            {
                if (_sources.TryGetValue(source.ToString(), out var values) && values.TryGetValue(key, out var value))
                {
                    return (T)value;
                }

                return _global.TryGetValue(key, out var legacy) ? (T)legacy : fallback;
            }
        }

        public void Set<T>(SourceId source, string key, T value)
        {
            lock (_gate)
            {
                if (!_sources.TryGetValue(source.ToString(), out var values))
                {
                    values = new Dictionary<string, object>(StringComparer.Ordinal);
                    _sources[source.ToString()] = values;
                }

                values[key] = value!;
            }
        }

        public bool Contains(SourceId source, string key)
        {
            lock (_gate)
            {
                return (_sources.TryGetValue(source.ToString(), out var values) && values.ContainsKey(key))
                    || _global.ContainsKey(key);
            }
        }

        public T GetGlobal<T>(string key, T fallback)
        {
            lock (_gate)
            {
                return _global.TryGetValue(key, out var value) ? (T)value : fallback;
            }
        }

        public void SetGlobal<T>(string key, T value)
        {
            lock (_gate)
            {
                _global[key] = value!;
            }
        }

        public bool ContainsGlobal(string key)
        {
            lock (_gate)
            {
                return _global.ContainsKey(key);
            }
        }
    }

    private sealed class EmptySecretRepository : ISecretRepository
    {
        public Task<Result<string?>> GetAsync(string key, CancellationToken cancellationToken = default) =>
            Task.FromResult(Result<string?>.Ok(null));

        public Task<Result<bool>> SetAsync(string key, string value, CancellationToken cancellationToken = default) =>
            Task.FromResult(Result<bool>.Ok(true));

        public Task<Result<bool>> DeleteAsync(string key, CancellationToken cancellationToken = default) =>
            Task.FromResult(Result<bool>.Ok(true));

        public Task<Result<DateTime?>> GetUpdatedAtAsync(string key, CancellationToken cancellationToken = default) =>
            Task.FromResult(Result<DateTime?>.Ok(null));
    }

    private sealed class FakeDiscovery(SourceId source) : ISourceDiscovery
    {
        private int _callCount;
        public SourceId Source { get; } = source;
        public int CallCount => Volatile.Read(ref _callCount);
        public Func<CancellationToken, Task<Result<IReadOnlyList<ProjectSummary>>>> Handler { get; set; } =
            _ => Task.FromResult(Result<IReadOnlyList<ProjectSummary>>.Ok([]));

        public Task<Result<IReadOnlyList<ProjectSummary>>> DiscoverAsync(
            string? queryParams,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _callCount);
            return Handler(cancellationToken);
        }
    }

    private sealed class FakeEnrichment(SourceId source) : ISourceEnrichment
    {
        private int _callCount;
        public SourceId Source { get; } = source;
        public int CallCount => Volatile.Read(ref _callCount);
        public Func<SourceProjectId, CancellationToken, Task<Result<ProjectDetails>>> Handler { get; set; } =
            (key, _) => Task.FromResult(Result<ProjectDetails>.Ok(
                FixtureDetails(key.Source, key.ProjectId, "synthetic detail")));

        public Task<Result<ProjectDetails>> EnrichAsync(
            SourceProjectId projectId,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _callCount);
            return Handler(projectId, cancellationToken);
        }
    }

    private sealed class FakeBackgroundJobClient : IBackgroundJobClient
    {
        public List<Job> Created { get; } = [];
        public List<string> CreatedIds { get; } = [];
        public Exception? AfterCreateFailure { get; set; }

        public string Create(Job job, IState state)
        {
            var jobId = $"job-{Created.Count + 1}";
            Created.Add(job);
            CreatedIds.Add(jobId);
            if (AfterCreateFailure is not null)
            {
                throw AfterCreateFailure;
            }

            return jobId;
        }

        public bool ChangeState(string jobId, IState state, string expectedState) => true;
    }
}
