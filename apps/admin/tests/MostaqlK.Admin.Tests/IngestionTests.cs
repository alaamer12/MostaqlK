using System.Globalization;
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
using MostaqlK.TestSupport;
using MostaqlK.TestSupport.Fakes;
using MostaqlK.TestSupport.Generators;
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
        await fixture.EnqueueAsync(nafezly, SiteProjectId.From(PlainLong.From(7)));
        await fixture.EnqueueAsync(mostaql, SiteProjectId.From(PlainLong.From(7)));

        var first = await fixture.Store.ClaimNextAsync(nafezly, WorkLane.Discovery, CancellationToken.None);
        var otherSource = await fixture.Store.ClaimNextAsync(mostaql, WorkLane.Discovery, CancellationToken.None);
        Assert.NotNull(first);
        Assert.NotNull(otherSource);
        Assert.Equal(nafezly, first.Source);
        Assert.Equal(mostaql, otherSource.Source);

        await fixture.ExecuteNonQueryAsync(
            "UPDATE admin_work_items SET lease_until_utc = @until WHERE id = @id;",
            ("@until", DateTimeOffset.UtcNow.AddMinutes(-1).ToString("O")),
            ("@id", first.WorkItemId.Primitive.Value));
        var recovered = await fixture.Store.ClaimNextAsync(nafezly, WorkLane.Discovery, CancellationToken.None);
        Assert.NotNull(recovered);
        Assert.NotEqual(first.FencingToken, recovered.FencingToken);

        var details = FixtureDetails(nafezly, 7, "first");
        var decision = ActiveDecision();
        var stale = await fixture.Store.CommitAsync(first, details, decision, AuthMode.Anonymous, CancellationToken.None);
        Assert.True(stale.Fenced.Value);
        Assert.Equal("synthetic summary", await fixture.ReadStringAsync(
            "SELECT description FROM projects WHERE source_id = @source AND site_project_id = @id;",
            ("@source", nafezly.ToString()),
            ("@id", 7)));

        var committed = await fixture.Store.CommitAsync(recovered, details, decision, AuthMode.Anonymous, CancellationToken.None);
        Assert.True(committed.Committed.Value);
        Assert.Equal("first", await fixture.ReadStringAsync(
            "SELECT description FROM projects WHERE source_id = @source AND site_project_id = @id;",
            ("@source", nafezly.ToString()),
            ("@id", 7)));
        Assert.Equal(1L, await fixture.ReadInt64Async(
            "SELECT COUNT(*) FROM owners WHERE source_id = @source AND owner_id = @ownerId;",
            ("@source", nafezly.ToString()),
            ("@ownerId", fixture.Registry.ToInternalProjectId(new SourceProjectId(nafezly, SiteProjectId.From(PlainLong.From(42)))).Primitive.Value)));
    }

    [Fact]
    public async Task DiscoveryPreservesEnrichedDescriptionsAndDeduplicatesUnchangedSnapshots()
    {
        using var fixture = new IngestionFixture();
        var source = NafezlySource.Instance.Id;
        await fixture.EnqueueAsync(source, SiteProjectId.From(PlainLong.From(61)));
        fixture.Enrichment.Handler = (key, _) => Task.FromResult(
            Result<ProjectDetails>.Ok(FixtureDetails(key.Source, key.ProjectId, "full detail description")));
        Assert.Equal(1, (await fixture.Processor.ProcessOneAsync(CancellationToken.None)).Value);
        Assert.Equal(2L, await fixture.ReadInt64Async("SELECT COUNT(*) FROM project_snapshots;"));

        await fixture.Store.SaveDiscoveryBatchAsync(
            source,
            [FixtureSummary(source, 61)],
            new HashSet<SourceProjectId>(),
            AuthMode.Anonymous,
            CancellationToken.None);
        await fixture.Store.SaveDiscoveryBatchAsync(
            source,
            [FixtureSummary(source, 61)],
            new HashSet<SourceProjectId>(),
            AuthMode.Anonymous,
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
        await fixture.EnqueueAsync(source, SiteProjectId.From(PlainLong.From(11)));
        fixture.Enrichment.Handler = (_, _) => Task.FromResult(
            Result<ProjectDetails>.Err(new DomainError(
                NonEmptyString.From(PlainString.From("TEST-001")),
                NonEmptyString.From(PlainString.From("synthetic failure")),
                NonEmptyString.From(PlainString.From("synthetic failure")))));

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

            Assert.Equal(1, (await fixture.Processor.ProcessOneAsync(CancellationToken.None)).Value);
        }

        Assert.Equal(AdminIngestionStore.MaxAttempts, fixture.Enrichment.CallCount.Value);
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
        await fixture.EnqueueAsync(source, SiteProjectId.From(PlainLong.From(12)));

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

            var lease = await fixture.Store.ClaimNextAsync(source, WorkLane.Discovery, CancellationToken.None);
            Assert.NotNull(lease);
            Assert.Equal(AdminIngestionStore.MaxAttempts, lease.Attempt.Value);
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
            Assert.Equal(reason.Code.Value, await fixture.ReadStringAsync(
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
        await fixture.EnqueueAsync(source, SiteProjectId.From(PlainLong.From(13)));
        await fixture.ExecuteNonQueryAsync(
            """
            UPDATE admin_work_items SET attempt_count = @attempts
            WHERE source_id = @source AND site_project_id = @id;
            """,
            ("@attempts", AdminIngestionStore.MaxAttempts - 1),
            ("@source", source.ToString()),
            ("@id", 13));

        var lease = await fixture.Store.ClaimNextAsync(source, WorkLane.Discovery, CancellationToken.None);
        Assert.NotNull(lease);
        var execution = await fixture.Store.StartWorkExecutionAsync(lease, CancellationToken.None);
        Assert.NotNull(execution);
        Assert.Equal(AdminIngestionStore.MaxAttempts, execution.Attempt.Value);
        Assert.Null(await fixture.Store.StartWorkExecutionAsync(lease, CancellationToken.None));
        Assert.Equal(AdminIngestionStore.MaxAttempts, await fixture.ReadInt64Async(
            "SELECT attempt_count FROM admin_work_items WHERE source_id = @source AND site_project_id = @id;",
            ("@source", source.ToString()),
            ("@id", 13)));

        await fixture.Store.MarkFailureAsync(
            execution,
            new DomainError(
                NonEmptyString.From(PlainString.From("TEST-001")),
                NonEmptyString.From(PlainString.From("synthetic failure")),
                NonEmptyString.From(PlainString.From("synthetic failure"))),
            terminal: PlainBool.False,
            missing: PlainBool.False,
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
        var lanes = new HashSet<WorkLane> { WorkLane.Discovery, WorkLane.Warm, WorkLane.Cold };
        var selected = new List<WorkLane>();
        for (var index = 0; index < 11; index++)
        {
            var lane = scheduler.SelectLane(lanes, UtcTimestamp.Now());
            Assert.NotNull(lane);
            selected.Add(lane.Value);
        }

        Assert.Equal(6, selected.Count(lane => lane == WorkLane.Discovery));
        Assert.Equal(3, selected.Count(lane => lane == WorkLane.Warm));
        Assert.Equal(2, selected.Count(lane => lane == WorkLane.Cold));

        var hotAndCold = new DwrrScheduler();
        var sparseLanes = new HashSet<WorkLane> { WorkLane.Discovery, WorkLane.Cold };
        var sparse = new List<WorkLane>();
        for (var index = 0; index < 8; index++)
        {
            var lane = hotAndCold.SelectLane(sparseLanes, UtcTimestamp.Now());
            Assert.NotNull(lane);
            sparse.Add(lane.Value);
        }

        Assert.Contains(WorkLane.Cold, sparse);
        hotAndCold.FreezeColdLane(TimeSpan.FromMinutes(10));
        for (var index = 0; index < 6; index++)
        {
            Assert.Equal(WorkLane.Discovery, hotAndCold.SelectLane(sparseLanes, UtcTimestamp.Now()));
        }
    }

    [Fact]
    public async Task DisabledSourceMakesNoDiscoveryOrEnrichmentCalls()
    {
        using var fixture = new IngestionFixture();
        var source = NafezlySource.Instance.Id;
        Assert.True(fixture.Enablement.TrySetEnabled(source, PlainBool.False).Applied.Value);
        await fixture.EnqueueAsync(source, SiteProjectId.From(PlainLong.From(21)));

        Assert.Equal(0, (await fixture.Processor.ProcessOneAsync(CancellationToken.None)).Value);
        await fixture.Coordinator.ExecutePipelineAsync(OperationId.From(PlainString.From("pipeline:disabled-test")), source, null, CancellationToken.None);
        Assert.Equal(0, fixture.Discovery.CallCount.Value);
        Assert.Equal(0, fixture.Enrichment.CallCount.Value);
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

        await fixture.Coordinator.ExecutePipelineAsync(OperationId.From(PlainString.From("pipeline:busy-test")), source, null, CancellationToken.None);

        Assert.Equal(0, fixture.Discovery.CallCount.Value);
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
            AuthMode.Anonymous,
            CancellationToken.None);

        Assert.Equal(10, (await fixture.Processor.ProcessBatchAsync(PositiveInt.From(PlainInt.From(10)), CancellationToken.None)).Value);
        Assert.Equal(10, fixture.Enrichment.CallCount.Value);
        Assert.Equal(65, await fixture.ReadInt64Async(
            "SELECT COUNT(*) FROM admin_work_items WHERE source_id = @source AND status IN ('pending', 'retryable', 'processing');",
            ("@source", source.ToString())));
    }

    [Fact]
    public async Task RunNowIsIdempotentAndStatusIsTruthful()
    {
        using var fixture = new IngestionFixture();
        var source = NafezlySource.Instance.Id;
        await fixture.EnqueueAsync(source, SiteProjectId.From(PlainLong.From(31)));

        var firstRequest = fixture.Coordinator.RunNowAsync(source, CancellationToken.None);
        var secondRequest = fixture.Coordinator.RunNowAsync(source, CancellationToken.None);
        var responses = await Task.WhenAll(firstRequest, secondRequest);
        var first = responses[0];
        var second = responses[1];
        Assert.True(first.IsOk.Value);
        Assert.True(second.IsOk.Value);
        Assert.Equal(first.Value.OperationId, second.Value.OperationId);
        Assert.Single(fixture.Jobs.Created);
        Assert.Equal(nameof(MostaqlK.Admin.Jobs.PipelineJobs.PipelineDispatcher), fixture.Jobs.Created[0].Method.Name);
        Assert.Contains(first.Value.OperationId.Primitive.Value, fixture.Jobs.Created[0].Args.OfType<string>(), StringComparer.Ordinal);

        var status = await fixture.Coordinator.GetStatusAsync(CancellationToken.None);
        Assert.True(status.IsOk.Value);
        Assert.True(status.Value.IsRunning.Value);
        Assert.Equal(2, status.Value.ConfiguredWorkers.Value);
        Assert.Equal(1, status.Value.QueueDepth.Value);
        Assert.Equal(status.Value.Sources.Sum(item => item.RequestsPerMinute.Value), status.Value.RequestsPerMinute.Value);
        Assert.All(status.Value.Sources, item => Assert.InRange(item.RequestsPerMinute.Value, 1.0, 28.0));
        Assert.Contains(status.Value.Sources, item => item.Source == source && item.Enabled.Value);

        Assert.True((await fixture.Coordinator.SetRunningAsync(PlainBool.False, CancellationToken.None)).IsOk.Value);
        Assert.False(fixture.Settings.GetGlobal(SettingsKeys.IsPollingActive, true));
        Assert.False(fixture.Signal.IsAcceptingWork.Value);
        var paused = await fixture.Coordinator.GetStatusAsync(CancellationToken.None);
        Assert.False(paused.Value.IsRunning.Value);

        Assert.True((await fixture.Coordinator.SetRunningAsync(PlainBool.True, CancellationToken.None)).IsOk.Value);
        Assert.True(fixture.Signal.IsAcceptingWork.Value);
    }

    [Theory]
    [InlineData("succeeded")]
    [InlineData("failed")]
    public async Task RunNowAfterFinishedRunInSameMinuteCreatesNewInvocation(string finishedStatus) // boundary: xUnit MemberData supplies raw literals
    {
        using var fixture = new IngestionFixture();
        var source = NafezlySource.Instance.Id;

        var first = await fixture.Coordinator.RunNowAsync(source, CancellationToken.None);
        Assert.True(first.IsOk.Value);
        await fixture.ExecuteNonQueryAsync(
            """
            UPDATE job_runs
            SET status = @status, finished_at_utc = @finished
            WHERE logical_run_key = @key;
            """,
            ("@status", finishedStatus),
            ("@finished", DateTimeOffset.UtcNow.ToString("O")),
            ("@key", first.Value.OperationId.Primitive.Value));

        var second = await fixture.Coordinator.RunNowAsync(source, CancellationToken.None);
        Assert.True(second.IsOk.Value);
        Assert.NotEqual(first.Value.OperationId, second.Value.OperationId);
        Assert.Equal(2, fixture.Jobs.Created.Count);
        Assert.Contains(second.Value.OperationId.Primitive.Value, fixture.Jobs.Created[1].Args.OfType<string>(), StringComparer.Ordinal);
    }

    [Fact]
    public async Task StartupRecoveryRepairsRunInsertedBeforeEnqueueAndExecutesOnce()
    {
        using var fixture = new IngestionFixture();
        var source = NafezlySource.Instance.Id;
        var orphan = await fixture.Store.CreateManualRunAsync(NonEmptyString.From(PlainString.From("pipeline")), source, CancellationToken.None);
        Assert.Null(orphan.HangfireJobId);

        var restarted = fixture.CreateCoordinator();
        Assert.True((await restarted.RecoverManualRunsAsync(CancellationToken.None)).Value);
        var retry = await restarted.RunNowAsync(source, CancellationToken.None);

        Assert.True(retry.IsOk.Value);
        Assert.Equal(orphan.LogicalRunKey, retry.Value.OperationId);
        Assert.Single(fixture.Jobs.Created);
        await ExecuteManualJobsAsync(fixture, restarted, source);
        Assert.Equal(1, fixture.Discovery.CallCount.Value);
        Assert.Equal("succeeded", await fixture.ReadStringAsync(
            "SELECT status FROM job_runs WHERE logical_run_key = @key;",
            ("@key", orphan.LogicalRunKey.Primitive.Value)));
    }

    [Fact]
    public async Task HostedStartupReconcilesOrphanBeforeServingRequests()
    {
        using var fixture = new IngestionFixture();
        var source = NafezlySource.Instance.Id;
        var orphan = await fixture.Store.CreateManualRunAsync(NonEmptyString.From(PlainString.From("pipeline")), source, CancellationToken.None);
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
            fixture.Coordinator.RunNowAsync(source, CancellationToken.None));
        var runKey = await fixture.ReadStringAsync(
            "SELECT logical_run_key FROM job_runs ORDER BY created_at_utc DESC LIMIT 1;");
        Assert.NotNull(runKey);
        var runKeyId = OperationId.From(PlainString.From(runKey));
        var orphan = await fixture.Store.GetRunAsync(runKeyId, CancellationToken.None);
        Assert.NotNull(orphan);
        Assert.Equal(JobRunStatus.Queued, orphan.Status);
        Assert.Null(orphan.HangfireJobId);
        Assert.Single(fixture.Jobs.Created);

        fixture.Jobs.AfterCreateFailure = null;
        var restarted = fixture.CreateCoordinator();
        var retry = await restarted.RunNowAsync(source, CancellationToken.None);

        Assert.True(retry.IsOk.Value);
        Assert.Equal(runKeyId, retry.Value.OperationId);
        Assert.Equal(2, fixture.Jobs.Created.Count);
        await ExecuteManualJobsAsync(fixture, restarted, source);
        Assert.Equal(1, fixture.Discovery.CallCount.Value);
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
            fixture.Coordinator.RunNowAsync(source, CancellationToken.None));
        var runKey = await fixture.ReadStringAsync(
            "SELECT logical_run_key FROM job_runs ORDER BY created_at_utc DESC LIMIT 1;");
        Assert.NotNull(runKey);
        var runKeyId = OperationId.From(PlainString.From(runKey));
        var bound = await fixture.Store.GetRunAsync(runKeyId, CancellationToken.None);
        Assert.NotNull(bound);
        Assert.Equal(JobRunStatus.Queued, bound.Status);
        Assert.NotNull(bound.HangfireJobId);
        Assert.Single(fixture.Jobs.Created);

        fixture.Audit.SuccessFailure = null;
        var restarted = fixture.CreateCoordinator();
        var retry = await restarted.RunNowAsync(source, CancellationToken.None);

        Assert.True(retry.IsOk.Value);
        Assert.Equal(runKeyId, retry.Value.OperationId);
        Assert.Single(fixture.Jobs.Created);
        await ExecuteManualJobsAsync(fixture, restarted, source);
        Assert.Equal(1, fixture.Discovery.CallCount.Value);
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
        Assert.True((await fixture.Coordinator.SetSourceEnabledAsync(nafezly, PlainBool.False, CancellationToken.None)).IsOk.Value);
        Assert.False(fixture.Enablement.IsEnabled(nafezly).Value);
        Assert.Contains(nafezly.ToString(), fixture.Settings.GetGlobal(SettingsKeys.DisabledPlatforms, string.Empty).Split(','), StringComparer.Ordinal);
        var disabledStatus = await fixture.Coordinator.GetStatusAsync(CancellationToken.None);
        Assert.Equal(28, disabledStatus.Value.RequestsPerMinute.Value);

        var refused = await fixture.Coordinator.SetSourceEnabledAsync(mostaql, PlainBool.False, CancellationToken.None);
        Assert.True(refused.IsError.Value);
        Assert.Equal(IngestionErrors.LastEnabledSource().Code.Value, refused.Error.Code.Value);
        Assert.True(fixture.Enablement.IsEnabled(mostaql).Value);

        Assert.True((await fixture.Coordinator.SetSourceEnabledAsync(nafezly, PlainBool.True, CancellationToken.None)).IsOk.Value);
        Assert.True(fixture.Enablement.IsEnabled(nafezly).Value);
    }

    [Fact]
    public async Task CancellationReleasesLeaseForRecovery()
    {
        using var fixture = new IngestionFixture();
        var source = NafezlySource.Instance.Id;
        await fixture.EnqueueAsync(source, SiteProjectId.From(PlainLong.From(41)));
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
        await fixture.EnqueueAsync(source, SiteProjectId.From(PlainLong.From(42)));
        fixture.Enrichment.Handler = async (key, _) =>
        {
            var before = await fixture.ReadStringAsync(
                "SELECT lease_until_utc FROM admin_work_items WHERE source_id = @source AND site_project_id = @id;",
                ("@source", key.Source.ToString()),
                ("@id", key.ProjectId));
            // The processor renews the work lease on a heartbeat while enrichment runs;
            // poll the stored deadline instead of guessing at a fixed delay.
            await Polling.PollUntilAsync(
                async () => !string.Equals(
                    await fixture.ReadStringAsync(
                        "SELECT lease_until_utc FROM admin_work_items WHERE source_id = @source AND site_project_id = @id;",
                        ("@source", key.Source.ToString()),
                        ("@id", key.ProjectId)),
                    before,
                    StringComparison.Ordinal),
                TimeSpan.FromSeconds(5),
                TimeSpan.FromMilliseconds(20));
            var after = await fixture.ReadStringAsync(
                "SELECT lease_until_utc FROM admin_work_items WHERE source_id = @source AND site_project_id = @id;",
                ("@source", key.Source.ToString()),
                ("@id", key.ProjectId));
            Assert.True(DateTimeOffset.Parse(after!, CultureInfo.InvariantCulture)
                > DateTimeOffset.Parse(before!, CultureInfo.InvariantCulture));
            return Result<ProjectDetails>.Ok(FixtureDetails(key.Source, key.ProjectId, "heartbeat"));
        };

        Assert.Equal(1, (await fixture.Processor.ProcessOneAsync(CancellationToken.None)).Value);
    }

    [Fact]
    public async Task EnrichmentRefreshesFtsAfterReplacingSkills()
    {
        using var fixture = new IngestionFixture();
        var source = NafezlySource.Instance.Id;
        await fixture.EnqueueAsync(source, SiteProjectId.From(PlainLong.From(43)));
        fixture.Enrichment.Handler = (key, _) =>
        {
            var details = FixtureDetails(key.Source, key.ProjectId, "fts");
            details.Skills.Add(new ProjectSkill { Name = SkillName.From(PlainString.From("new-skill")) });
            return Task.FromResult(Result<ProjectDetails>.Ok(details));
        };

        Assert.Equal(1, (await fixture.Processor.ProcessOneAsync(CancellationToken.None)).Value);
        var skills = await fixture.ReadStringAsync(
            "SELECT skills FROM projects_fts WHERE project_id = @id;",
            ("@id", fixture.Registry.ToInternalProjectId(new SourceProjectId(source, SiteProjectId.From(PlainLong.From(43)))).Primitive.Value));
        Assert.Contains("new-skill", skills);
    }

    [Fact]
    public async Task TransportFailureContaining404InUrlDoesNotMarkProjectMissing()
    {
        using var fixture = new IngestionFixture();
        var source = NafezlySource.Instance.Id;
        await fixture.EnqueueAsync(source, SiteProjectId.From(PlainLong.From(12)));
        fixture.Enrichment.Handler = (_, _) => Task.FromResult(
            Result<ProjectDetails>.Err(new DomainError(
                NonEmptyString.From(PlainString.From("HTTP-001")),
                NonEmptyString.From(PlainString.From($"HTTP request to '{InertUrlGenerator.DetailPage(404)}' failed: connection reset.")),
                NonEmptyString.From(PlainString.From("Synthetic transport failure.")))));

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

            Assert.Equal(1, (await fixture.Processor.ProcessOneAsync(CancellationToken.None)).Value);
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
        await fixture.EnqueueAsync(source, SiteProjectId.From(PlainLong.From(51)));
        fixture.Enrichment.Handler = (key, _) => Task.FromResult(
            Result<ProjectDetails>.Ok(FixtureDetails(key.Source, key.ProjectId, "first", proposalCount: 1)));
        Assert.Equal(1, (await fixture.Processor.ProcessOneAsync(CancellationToken.None)).Value);
        Assert.Equal(2L, await fixture.ReadInt64Async("SELECT COUNT(*) FROM project_snapshots;"));

        await fixture.ExecuteNonQueryAsync(
            "UPDATE admin_project_state SET next_recheck_at_utc = @now WHERE source_id = @source AND site_project_id = @id;",
            ("@now", DateTimeOffset.UtcNow.AddMinutes(-1).ToString("O")),
            ("@source", source.ToString()),
            ("@id", 51));
        fixture.Enrichment.Handler = (key, _) => Task.FromResult(
            Result<ProjectDetails>.Ok(FixtureDetails(key.Source, key.ProjectId, "second", proposalCount: 2)));

        await fixture.Coordinator.ExecuteLifecycleAsync(OperationId.From(PlainString.From("lifecycle:test")), source, null, CancellationToken.None);
        Assert.Equal(1L, await fixture.ReadInt64Async(
            "SELECT COUNT(*) FROM admin_work_items WHERE source_id = @source AND kind = 'lifecycle' AND status = 'pending';",
            ("@source", source.ToString())));
        Assert.Equal(1, (await fixture.Processor.ProcessOneAsync(CancellationToken.None)).Value);
        Assert.Equal(3L, await fixture.ReadInt64Async("SELECT COUNT(*) FROM project_snapshots;"));
        Assert.True(await fixture.ReadInt64Async("SELECT COUNT(*) FROM lifecycle_events;") >= 2);
    }

    [Fact]
    public async Task ReopenResetsDeletionStateAndFailedLifecycleWork()
    {
        using var fixture = new IngestionFixture();
        var source = NafezlySource.Instance.Id;
        await fixture.EnqueueAsync(source, SiteProjectId.From(PlainLong.From(52)));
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
            AuthMode.Anonymous,
            CancellationToken.None);

        Assert.Equal(1, reopened.Reopened.Value);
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
        var lifecycleLease = await fixture.Store.ClaimNextAsync(source, WorkLane.Discovery, CancellationToken.None);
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
        await fixture.EnqueueAsync(source, SiteProjectId.From(PlainLong.From(14)));

        var processing = fixture.Processor.ProcessOneAsync(CancellationToken.None);
        await readinessStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True((await fixture.Coordinator.SetRunningAsync(PlainBool.False, CancellationToken.None)).IsOk.Value);
        readinessGate.SetResult();

        Assert.Equal(1, (await processing.WaitAsync(TimeSpan.FromSeconds(5))).Value);
        Assert.Equal(0, fixture.Enrichment.CallCount.Value);
        Assert.Equal(0, await fixture.ReadInt64Async(
            "SELECT attempt_count FROM admin_work_items WHERE source_id = @source AND site_project_id = @id;",
            ("@source", source.ToString()),
            ("@id", 14)));
        Assert.Equal("retryable", await fixture.ReadStringAsync(
            "SELECT status FROM admin_work_items WHERE source_id = @source AND site_project_id = @id;",
            ("@source", source.ToString()),
            ("@id", 14)));
        Assert.Equal(IngestionErrors.Paused().Code.Value, await fixture.ReadStringAsync(
            "SELECT last_error_code FROM admin_work_items WHERE source_id = @source AND site_project_id = @id;",
            ("@source", source.ToString()),
            ("@id", 14)));
    }

    [Fact]
    public async Task ReadinessGatePrecedesNetwork()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gateRequested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var fixture = new IngestionFixture(() =>
        {
            gateRequested.SetResult();
            return gate.Task;
        });
        var source = NafezlySource.Instance.Id;
        await fixture.EnqueueAsync(source, SiteProjectId.From(PlainLong.From(61)));

        var processing = fixture.Processor.ProcessOneAsync(CancellationToken.None);
        // Once the readiness initializer has been invoked its returned gate task is
        // what every network path awaits, so the processor is provably parked before
        // any enrichment call — no settle delay needed.
        await gateRequested.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(0, fixture.Enrichment.CallCount.Value);
        Assert.False(processing.IsCompleted);
        gate.SetResult();
        Assert.Equal(1, (await processing.WaitAsync(TimeSpan.FromSeconds(5))).Value);
        Assert.Equal(1, fixture.Enrichment.CallCount.Value);
    }

    [Fact]
    public async Task AnonymousModeIsPersistedAndSessionlessEnrichmentStillRuns()
    {
        // Mostaql detail pages serve every public field without a session (verified
        // live); only gated content such as attachments needs the cookie. A missing
        // session selects anonymous mode - it must not block enrichment. A stored
        // session still upgrades the fetch when one exists.
        using var fixture = new IngestionFixture();
        var source = MostaqlSource.Instance.Id;
        fixture.MostaqlDiscovery.Handler = _ => Task.FromResult(
            Result<IReadOnlyList<ProjectSummary>>.Ok([FixtureSummary(source, 71)]));

        await fixture.Coordinator.ExecutePipelineAsync(OperationId.From(PlainString.From("pipeline:anonymous-test")), source, null, CancellationToken.None);
        Assert.Equal(1, fixture.MostaqlDiscovery.CallCount.Value);
        Assert.Equal("anonymous", await fixture.ReadStringAsync(
            "SELECT auth_mode FROM admin_source_state WHERE source_id = @source;",
            ("@source", source.ToString())));

        Assert.Equal(1, (await fixture.Processor.ProcessOneAsync(CancellationToken.None)).Value);
        Assert.Equal(1, fixture.MostaqlEnrichment.CallCount.Value);
        Assert.NotEqual(
            IngestionErrors.SessionRequired(source).Code.Value,
            await fixture.ReadStringAsync(
                "SELECT last_error_code FROM admin_work_items WHERE source_id = @source AND site_project_id = @id;",
                ("@source", source.ToString()),
                ("@id", 71)),
            StringComparer.Ordinal);
    }

    [Fact]
    public async Task IncompleteDetailsAreStoredAsTerminalFailureNotSuccess()
    {
        using var fixture = new IngestionFixture();
        var source = NafezlySource.Instance.Id;
        await fixture.EnqueueAsync(source, SiteProjectId.From(PlainLong.From(81)));
        fixture.Enrichment.Handler = (key, _) =>
        {
            var details = FixtureDetails(key.Source, key.ProjectId, "partial");
            details.EnrichmentStatus = EnrichmentStatus.Failed;
            details.EnrichedAt = null;
            return Task.FromResult(Result<ProjectDetails>.Ok(details));
        };

        Assert.Equal(1, (await fixture.Processor.ProcessOneAsync(CancellationToken.None)).Value);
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
        var conservative = new SourceRateController(RateLimitRpm.From(PlainInt.From(2)));
        Assert.Equal(2, conservative.EffectiveRpm.Value);
        conservative.OnRateLimited();
        // ADR-0024 RC-8: multi-RPM sources retain NonZeroWorkRpmFloor (0.5) on top of reserved discovery (1.0).
        Assert.Equal(1.5, conservative.EffectiveRpm.Value);
        Assert.True(conservative.HasWorkBudget.Value);

        var now = DateTimeOffset.UtcNow;
        conservative.OnSuccess(UtcTimestamp.From(UtcInstant.From(now)));
        conservative.MaybeRecover(UtcTimestamp.From(UtcInstant.From(now.AddMinutes(6))));
        Assert.Equal(2, conservative.EffectiveRpm.Value);
        Assert.True(conservative.HasWorkBudget.Value);

        var higher = new SourceRateController(RateLimitRpm.From(PlainInt.From(28)));
        higher.OnRateLimited();
        Assert.InRange(higher.EffectiveRpm.Value, 14.0, 15.0);
    }

    [Fact]
    public void RefreshBaseRaisesWorkBudgetFromTwoToTwentyEight()
    {
        var rate = new SourceRateController(RateLimitRpm.From(PlainInt.From(2)));

        rate.RefreshBase(RateLimitRpm.From(PlainInt.From(28)));

        Assert.Equal(28, rate.EffectiveRpm.Value);
        Assert.True(rate.HasWorkBudget.Value);
    }

    [Fact]
    public void RefreshBasePreservesFrozenPenaltyAndStartsCleanRecovery()
    {
        var rate = new SourceRateController(RateLimitRpm.From(PlainInt.From(2)));
        rate.OnRateLimited();
        // ADR-0024 RC-8: multi-RPM sources retain NonZeroWorkRpmFloor (0.5) on top of reserved discovery (1.0).
        Assert.Equal(1.5, rate.EffectiveRpm.Value);
        Assert.True(rate.HasWorkBudget.Value);

        var refreshedAt = DateTimeOffset.UtcNow;
        rate.RefreshBase(RateLimitRpm.From(PlainInt.From(28)));

        // Preserves the 0.5 penalty from the 2 RPM floor (28 - 0.5 = 27.5) until clean recovery completes.
        Assert.Equal(27.5, rate.EffectiveRpm.Value);
        Assert.True(rate.HasWorkBudget.Value);
        rate.MaybeRecover(UtcTimestamp.From(UtcInstant.From(refreshedAt.AddMinutes(4))));
        Assert.Equal(27.5, rate.EffectiveRpm.Value);
        rate.MaybeRecover(UtcTimestamp.From(UtcInstant.From(refreshedAt.AddMinutes(6))));
        Assert.Equal(28, rate.EffectiveRpm.Value);
    }

    [Fact]
    public async Task AdminIngestionStore_PruneRetentionAsync_RemovesExpiredRowsAndPreservesActive()
    {
        using var fixture = new IngestionFixture();
        var source = NafezlySource.Instance.Id;
        var settledId = SiteProjectId.From(PlainLong.From(9001));
        var activeId = SiteProjectId.From(PlainLong.From(9002));
        await fixture.EnqueueAsync(source, settledId);
        await fixture.EnqueueAsync(source, activeId);

        var now = new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);
        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(now);
        var old15d = UtcInstant.From(now.AddDays(-15)).ToIsoString();
        var old35d = UtcInstant.From(now.AddDays(-35)).ToIsoString();
        var fresh = UtcInstant.From(now.AddDays(-2)).ToIsoString();

        using (var conn = fixture.Factory.CreateConnection())
        {
            void Exec(string sql, params (string Name, object Value)[] args)
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = sql;
                foreach (var (name, val) in args)
                {
                    cmd.Parameters.AddWithValue(name, val);
                }

                cmd.ExecuteNonQuery();
            }

            Exec("INSERT INTO telemetry_events (source_id, event_type, occurred_at, severity, payload_json) VALUES (@s, 't', @t, 'info', '{}');", ("@s", source.ToString()), ("@t", old15d));
            Exec("INSERT INTO telemetry_events (source_id, event_type, occurred_at, severity, payload_json) VALUES (@s, 't', @t, 'info', '{}');", ("@s", source.ToString()), ("@t", fresh));

            Exec("INSERT INTO job_runs (logical_run_key, kind, source_id, status, created_at_utc, finished_at_utc) VALUES ('old-run', 'pipeline', @s, 'completed', @t, @t);", ("@s", source.ToString()), ("@t", old35d));
            Exec("INSERT INTO job_runs (logical_run_key, kind, source_id, status, created_at_utc, finished_at_utc) VALUES ('fresh-run', 'pipeline', @s, 'completed', @t, @t);", ("@s", source.ToString()), ("@t", fresh));

            Exec("INSERT INTO ingestion_outbox (event_id, source_id, event_type, aggregate_key, payload_json, created_at, processed_at) VALUES ('old-out', @s, 'ev', 'k', '{}', @t, @t);", ("@s", source.ToString()), ("@t", old15d));
            Exec("INSERT INTO ingestion_outbox (event_id, source_id, event_type, aggregate_key, payload_json, created_at, processed_at) VALUES ('pending-out', @s, 'ev', 'k', '{}', @t, NULL);", ("@s", source.ToString()), ("@t", old35d));

            Exec("UPDATE admin_project_state SET tracking_state = 'Settled' WHERE source_id = @s AND site_project_id = @id;", ("@s", source.ToString()), ("@id", settledId.Primitive.Value));
            Exec("UPDATE admin_work_items SET status = 'completed', completed_at_utc = @t WHERE source_id = @s AND site_project_id IN (@id1, @id2);", ("@t", old35d), ("@s", source.ToString()), ("@id1", settledId.Primitive.Value), ("@id2", activeId.Primitive.Value));
        }

        var pruned = await fixture.Store.PruneRetentionAsync(clock, CancellationToken.None);

        // Exactly 4 expired rows deleted: 1 telemetry, 1 job_run, 1 processed outbox, 1 settled completed work_item.
        Assert.Equal(4, pruned.Value);
        using (var verifyConn = fixture.Factory.CreateConnection())
        {
            long Count(string sql)
            {
                using var cmd = verifyConn.CreateCommand();
                cmd.CommandText = sql;
                return Convert.ToInt64(cmd.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
            }

            Assert.Equal(1L, Count("SELECT COUNT(*) FROM telemetry_events;"));
            Assert.Equal(1L, Count("SELECT COUNT(*) FROM job_runs;"));
            Assert.Equal(0L, Count("SELECT COUNT(*) FROM ingestion_outbox WHERE event_id = 'old-out';"));
            Assert.Equal(1L, Count("SELECT COUNT(*) FROM ingestion_outbox WHERE event_id = 'pending-out';"));
            Assert.Equal(1L, Count("SELECT COUNT(*) FROM admin_work_items;"));
        }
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
        WorkLane.Discovery,
        NonNegativeDouble.From(PlainDouble.From(2)),
        UtcTimestamp.From(UtcInstant.From(DateTimeOffset.UtcNow.AddMinutes(2))),
        NonNegativeInt.Zero);

#pragma warning disable S3398 // Shared by the test methods and IngestionFixture; not fixture-private.
    private static ProjectSummary FixtureSummary(SourceId source, SiteProjectId id) =>
        FixtureSummary(source, id.Primitive.Value);
#pragma warning restore S3398

    private static ProjectSummary FixtureSummary(SourceId source, long id) => new()
    {
        Source = source,
        ProjectId = SiteProjectId.From(PlainLong.From(id)),
        Title = ProjectTitle.From(PlainString.From($"synthetic {id}")),
        Url = ProjectUrl.From(PlainString.From(InertUrlGenerator.Project(source, id))),
        ClientName = PlainString.From("synthetic owner"),
        Description = PlainString.From("synthetic summary"),
        ProposalCount = ProposalCount.From(PlainInt.From(0)),
        EnrichmentStatus = EnrichmentStatus.Pending,
    };

    private static ProjectDetails FixtureDetails(
        SourceId source,
        SiteProjectId id,
        string description,
        int proposalCount = 1) =>
        FixtureDetails(source, id.Primitive.Value, description, proposalCount);

    private static ProjectDetails FixtureDetails(
        SourceId source,
        long id,
        string description,
        int proposalCount = 1) => new()
        {
            Source = source,
            ProjectId = SiteProjectId.From(PlainLong.From(id)),
            Title = ProjectTitle.From(PlainString.From($"synthetic {id}")),
            Url = ProjectUrl.From(PlainString.From(InertUrlGenerator.Project(source, id))),
            Description = PlainString.From(description),
            ProjectStatus = ProjectStatusText.From(PlainString.From("synthetic-open")),
            Budget = BudgetText.From(PlainString.From("synthetic-budget")),
            DeliveryDays = DurationDays.From(PlainInt.From(7)),
            ProposalCount = ProposalCount.From(PlainInt.From(proposalCount)),
            Owner = new Owner
            {
                Source = source,
                OwnerId = OwnerId.From(PlainLong.From(42)),
                Name = PlainString.From("synthetic owner"),
            },
            EnrichmentStatus = EnrichmentStatus.Enriched,
            EnrichedAt = UtcTimestamp.Now(),
        };

    private static async Task ExecuteManualJobsAsync(
        IngestionFixture fixture,
        PipelineCoordinator coordinator,
        SourceId source)
    {
        var executions = fixture.Jobs.Created.Select((job, index) =>
        {
            var logicalRunKey = job.Args.OfType<string>().Single(value =>
                value.StartsWith("pipeline:manual:", StringComparison.Ordinal));
            return coordinator.ExecutePipelineAsync(
                OperationId.From(PlainString.From(logicalRunKey)),
                source,
                NonEmptyString.From(fixture.Jobs.CreatedIds[index]),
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
            Factory = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(databasePath)));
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
            Cookies = new CookieStoreProvider(Registry.All, new InMemorySecretRepository(), jars);
            Options = new AdminOptions { DataRoot = Path.Combine(Path.GetTempPath(), "mostaqlk-options-" + Guid.NewGuid().ToString("N")), HangfireWorkerCount = 2 };
            Runtimes = new SourceRuntimeCollection(
                Registry,
                Options,
                Settings,
                _ => new SourceRateController(RateLimitRpm.From(PlainInt.From(28)), paceRequests: PlainBool.False));
            Signal = new IngestionWorkSignal();
            Discovery = new FakeSourceDiscovery(NafezlySource.Instance.Id);
            MostaqlDiscovery = new FakeSourceDiscovery(MostaqlSource.Instance.Id);
            Enrichment = new FakeSourceEnrichment(NafezlySource.Instance.Id);
            MostaqlEnrichment = new FakeSourceEnrichment(MostaqlSource.Instance.Id);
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
            Audit = new RecordingAuditService();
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
        public FakeSourceDiscovery Discovery { get; }
        public FakeSourceDiscovery MostaqlDiscovery { get; }
        public FakeSourceEnrichment Enrichment { get; }
        public FakeSourceEnrichment MostaqlEnrichment { get; }
        public FakeSourceDiscovery[] Discoveries { get; }
        public FakeSourceEnrichment[] Enrichments { get; }
        public SourceAccessPolicy Access { get; }
        public IngestionProcessor Processor { get; }
        public FakeBackgroundJobClient Jobs { get; }
        public RecordingAuditService Audit { get; }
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

        public async Task EnqueueAsync(SourceId source, SiteProjectId id)
        {
            var summary = FixtureSummary(source, id);
            await Store.SaveDiscoveryBatchAsync(
                source,
                [summary],
                new HashSet<SourceProjectId> { new(source, id) },
                AuthMode.Anonymous,
                CancellationToken.None);
        }

        // boundary: ADO.NET/SQLite command boundary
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

        // boundary: ADO.NET/SQLite command boundary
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

        // boundary: ADO.NET/SQLite command boundary
        public async Task<long> ReadInt64Async(string sql, params (string Name, object Value)[] parameters)
        {
            using var connection = Factory.CreateConnection();
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            foreach (var (name, value) in parameters)
            {
                command.Parameters.AddWithValue(name, value);
            }

            return Convert.ToInt64(await command.ExecuteScalarAsync(), CultureInfo.InvariantCulture);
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

    private sealed class FakeBackgroundJobClient : IBackgroundJobClient
    {
        public List<Job> Created { get; } = [];
        public List<PlainString> CreatedIds { get; } = [];
        public Exception? AfterCreateFailure { get; set; }

        public string Create(Job job, IState state) // boundary: Hangfire IBackgroundJobClient signature
        {
            var jobId = $"job-{Created.Count + 1}";
            Created.Add(job);
            CreatedIds.Add(PlainString.From(jobId));
            if (AfterCreateFailure is not null)
            {
                throw AfterCreateFailure;
            }

            return jobId;
        }

        public bool ChangeState(string jobId, IState state, string expectedState) => true; // boundary: Hangfire IBackgroundJobClient signature
    }
}
