using Hangfire;
using Hangfire.Storage.SQLite;
using Microsoft.Data.Sqlite;
using MostaqlK.Admin.Hangfire;
using MostaqlK.Admin.Ingestion;
using MostaqlK.Admin.Jobs;
using Xunit;

namespace MostaqlK.Admin.Tests;

[CollectionDefinition("Hangfire execution", DisableParallelization = true)]
public sealed class HangfireExecutionCollection;

[Collection("Hangfire execution")]
public sealed class HangfireExecutionTests
{
    [Fact]
    public async Task Durable_pipeline_job_executes_after_a_worker_restart()
    {
        using var fixture = new HangfireFixture();
        var dispatcher = new RecordingDispatcher();
        var job = new PipelineJobs(dispatcher);
        var client = new BackgroundJobClient(fixture.Storage);
        var jobId = client.Enqueue<PipelineJobs>(
            "pipeline",
            candidate => candidate.PipelineDispatcher(
                null!,
                "pipeline:manual:restart-recovery",
                "mostaql",
                CancellationToken.None));
        Assert.Equal("Enqueued", GetJobState(fixture.Storage, jobId));

        var previousActivator = JobActivator.Current;
        JobActivator.Current = new InstanceActivator(job);
        var server = new BackgroundJobServer(fixture.ServerOptions, fixture.Storage);
        try
        {
            await dispatcher.Executed.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally
        {
            server.Dispose();
            JobActivator.Current = previousActivator;
        }

        Assert.Equal("Succeeded", GetJobState(fixture.Storage, jobId));
        Assert.Equal(1, dispatcher.CallCount);
        Assert.Equal("pipeline:manual:restart-recovery", dispatcher.LogicalRunKey);
        Assert.Equal("mostaql", dispatcher.Source);
    }

    [Fact]
    public async Task Hangfire_retries_a_worker_failure_and_succeeds()
    {
        using var fixture = new HangfireFixture();
        var job = new RetryProbeJob();
        var client = new BackgroundJobClient(fixture.Storage);
        var jobId = client.Enqueue<RetryProbeJob>("maintenance", candidate => candidate.Run());

        var previousActivator = JobActivator.Current;
        JobActivator.Current = new InstanceActivator(job);
        var server = new BackgroundJobServer(fixture.ServerOptions, fixture.Storage);
        try
        {
            await job.Succeeded.Task.WaitAsync(TimeSpan.FromSeconds(20));
        }
        finally
        {
            server.Dispose();
            JobActivator.Current = previousActivator;
        }

        Assert.Equal("Succeeded", GetJobState(fixture.Storage, jobId));
        Assert.Equal(2, job.CallCount);
    }

    private static string GetJobState(JobStorage storage, string jobId)
    {
        using var connection = storage.GetConnection();
        var job = connection.GetJobData(jobId);
        Assert.NotNull(job);
        return job.State;
    }

    private sealed class InstanceActivator(object instance) : JobActivator
    {
        public override object ActivateJob(Type jobType) =>
            jobType == instance.GetType() ? instance : Activator.CreateInstance(jobType)!;
    }

    private sealed class RecordingDispatcher : IIngestionJobDispatcher
    {
        private int _callCount;
        public TaskCompletionSource Executed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int CallCount => Volatile.Read(ref _callCount);
        public string? LogicalRunKey { get; private set; }
        public string? Source { get; private set; }

        public Task ExecutePipelineAsync(
            string logicalRunKey,
            string? source,
            string? hangfireJobId,
            CancellationToken cancellationToken)
        {
            LogicalRunKey = logicalRunKey;
            Source = source;
            Interlocked.Increment(ref _callCount);
            Executed.TrySetResult();
            return Task.CompletedTask;
        }

        public Task ExecuteLifecycleAsync(
            string logicalRunKey,
            string? source,
            string? hangfireJobId,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    public sealed class RetryProbeJob
    {
        private int _callCount;
        public TaskCompletionSource Succeeded { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int CallCount => Volatile.Read(ref _callCount);

        [AutomaticRetry(Attempts = 1, DelaysInSeconds = [1])]
        [Queue("maintenance")]
        public Task Run()
        {
            if (Interlocked.Increment(ref _callCount) == 1)
            {
                throw new InvalidOperationException("Synthetic worker failure.");
            }

            Succeeded.TrySetResult();
            return Task.CompletedTask;
        }
    }

    private sealed class HangfireFixture : IDisposable
    {
        public HangfireFixture()
        {
            Root = Path.Combine(Path.GetTempPath(), "mostaqlk-hangfire-execution-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
            Storage = HangfireStorageFactory.CreateStorage(
                Path.Combine(Root, "hangfire.db"),
                new SQLiteStorageOptions { QueuePollInterval = TimeSpan.FromMilliseconds(50) });
            ServerOptions = new BackgroundJobServerOptions
            {
                WorkerCount = 1,
                Queues = ["pipeline", "analytics", "maintenance"],
                SchedulePollingInterval = TimeSpan.FromMilliseconds(50),
                HeartbeatInterval = TimeSpan.FromMilliseconds(50),
                ServerTimeout = TimeSpan.FromSeconds(5),
                ShutdownTimeout = TimeSpan.FromSeconds(5),
            };
        }

        public string Root { get; }
        public SQLiteStorage Storage { get; }
        public BackgroundJobServerOptions ServerOptions { get; }

        public void Dispose()
        {
            Storage.Dispose();
            SqliteConnection.ClearAllPools();
            try
            {
                Directory.Delete(Root, recursive: true);
            }
            catch (IOException)
            {
                // A failed native handle release must not mask the test's actual assertion.
            }
        }
    }
}
