using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using MostaqlK.Admin.Components;
using MostaqlK.Admin.Configuration;
using MostaqlK.Admin.Ingestion;
using MostaqlK.Admin.Security;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Models;
using MostaqlK.Sources.Mostaql;
using MostaqlK.TestSupport.Fakes;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MudBlazor;
using MudBlazor.Services;

namespace MostaqlK.Admin.Tests;

public sealed class RuntimeSettingsTests
{
    [Fact]
    public void Saved_blob_configures_startup_workers_and_every_runtime_consumer()
    {
        var repository = new MemorySettingsRepository();
        repository.SetGlobal(AdminRuntimeSettings.StorageSettingKey, new AdminRuntimeSettings
        {
            SteadyMaxRpm = 7,
            WorkerCount = 3,
            MinSpacingMs = 2500,
            BackoffMinutes = 3,
            P1FloorSeconds = 90,
            P2HotMinutes = 5,
            ActiveCutoffDays = 10,
            AutoCloseCheckDays = 20,
            PostCloseAuditDays = 40,
            JitterPercent = 0,
        });
        repository.Set(SourceId.Mostaql, SettingsKeys.MaxRequestsPerMinute, 28);
        var state = new AdminRuntimeSettingsState(repository);
        var registry = new SourceRegistry([MostaqlSource.Instance]);

        using var runtimes = new SourceRuntimeCollection(
            registry,
            new AdminOptions { DataRoot = Path.Combine(Path.GetTempPath(), "mostaqlk-options-" + Guid.NewGuid().ToString("N")), HangfireWorkerCount = 2 },
            repository,
            runtimeSettings: state);
        var runtime = runtimes.For(SourceId.Mostaql);

        Assert.Equal(3, runtimes.ConfiguredWorkers.Value);
        Assert.False(runtimes.WorkerRestartRequired.Value);
        Assert.Equal(7, runtime.Rate.EffectiveRpm.Value);
        Assert.Equal(TimeSpan.FromMilliseconds(2500), runtime.Rate.MinimumSpacing);
        Assert.Equal(TimeSpan.FromSeconds(90), runtime.Rate.DiscoveryFloor);
        Assert.Equal(TimeSpan.FromMinutes(3), runtime.Rate.Backoff);
        Assert.Equal(0, runtime.Rate.JitterFraction.Value);
        Assert.Equal(TimeSpan.FromMinutes(3), runtime.Scheduler.RateLimitFreezeDuration);
        Assert.Equal(5, runtime.Settings.P2HotMinutes);
        Assert.Equal(10, runtime.Settings.ActiveCutoffDays);
        Assert.Equal(20, runtime.Settings.AutoCloseCheckDays);
        Assert.Equal(40, runtime.Settings.PostCloseAuditDays);
    }

    [Fact]
    public void Saving_settings_republishes_rate_and_lifecycle_state_but_keeps_started_worker_count()
    {
        var repository = new MemorySettingsRepository();
        repository.SetGlobal(AdminRuntimeSettings.StorageSettingKey, new AdminRuntimeSettings
        {
            SteadyMaxRpm = 8,
            WorkerCount = 3,
        });
        repository.Set(SourceId.Mostaql, SettingsKeys.MaxRequestsPerMinute, 28);
        var state = new AdminRuntimeSettingsState(repository);
        using var runtimes = new SourceRuntimeCollection(
            new SourceRegistry([MostaqlSource.Instance]),
            new AdminOptions { DataRoot = Path.Combine(Path.GetTempPath(), "mostaqlk-options-" + Guid.NewGuid().ToString("N")), HangfireWorkerCount = 2 },
            repository,
            runtimeSettings: state);
        var runtime = runtimes.For(SourceId.Mostaql);

        var updated = state.Current.Clone();
        updated.SteadyMaxRpm = 4;
        updated.WorkerCount = 1;
        updated.MinSpacingMs = 3000;
        updated.BackoffMinutes = 2;
        updated.JitterPercent = 20;
        state.Save(updated);

        Assert.Equal(3, runtimes.ConfiguredWorkers.Value);
        Assert.Equal(1, runtimes.SavedWorkerCount.Value);
        Assert.True(runtimes.WorkerRestartRequired.Value);
        Assert.Equal(4, runtime.Rate.EffectiveRpm.Value);
        Assert.Equal(TimeSpan.FromMilliseconds(3000), runtime.Rate.MinimumSpacing);
        Assert.Equal(TimeSpan.FromMinutes(2), runtime.Rate.Backoff);
        Assert.Equal(0.20, runtime.Rate.JitterFraction.Value);
        Assert.Equal(TimeSpan.FromMinutes(2), runtime.Scheduler.RateLimitFreezeDuration);
        Assert.Equal(1, runtime.Settings.WorkerCount);
    }

    [Fact]
    public void P1_floor_reallocates_budget_without_exceeding_the_steady_cap()
    {
        var repository = new MemorySettingsRepository();
        repository.SetGlobal(AdminRuntimeSettings.StorageSettingKey, new AdminRuntimeSettings
        {
            SteadyMaxRpm = 28,
            P1FloorSeconds = 10,
        });
        repository.Set(SourceId.Mostaql, SettingsKeys.MaxRequestsPerMinute, 28);
        using var runtimes = new SourceRuntimeCollection(
            new SourceRegistry([MostaqlSource.Instance]),
            new AdminOptions { DataRoot = Path.Combine(Path.GetTempPath(), "mostaqlk-options-" + Guid.NewGuid().ToString("N")), HangfireWorkerCount = 2 },
            repository);

        Assert.Equal(28, runtimes.For(SourceId.Mostaql).Rate.EffectiveRpm.Value);
        Assert.True(runtimes.For(SourceId.Mostaql).Rate.HasWorkBudget.Value);
    }

    [Fact]
    public void Missing_blob_keeps_the_existing_startup_worker_fallback()
    {
        var repository = new MemorySettingsRepository();
        using var runtimes = new SourceRuntimeCollection(
            new SourceRegistry([MostaqlSource.Instance]),
            new AdminOptions { DataRoot = Path.Combine(Path.GetTempPath(), "mostaqlk-options-" + Guid.NewGuid().ToString("N")), HangfireWorkerCount = 2 },
            repository);

        Assert.Equal(2, runtimes.ConfiguredWorkers.Value);
        Assert.Equal(2, runtimes.SavedWorkerCount.Value);
        Assert.False(runtimes.WorkerRestartRequired.Value);
    }

    [Fact]
    public void Lifecycle_policy_consumes_p2_cutoff_auto_close_audit_checkpoint_and_jitter()
    {
        var now = DateTimeOffset.UtcNow;
        var nowUtc = UtcTimestamp.From(UtcInstant.From(now));
        var descriptor = MostaqlSource.Instance;
        var settings = new AdminRuntimeSettings
        {
            P2HotMinutes = 7,
            ActiveCutoffDays = 5,
            AutoCloseCheckDays = 20,
            PostCloseAuditDays = 40,
            JitterPercent = 0,
        };
        var open = Observed(descriptor, "synthetic-open");
        var completed = Observed(descriptor, descriptor.Profile.CompletedStatusText.Value);

        var hot = LifecyclePolicy.Compute(
            descriptor,
            Lease(descriptor, now, now),
            open,
            nowUtc,
            NonNegativeInt.Zero,
            settings);
        var dormant = LifecyclePolicy.Compute(
            descriptor,
            Lease(descriptor, now, now.AddDays(-6)),
            open,
            nowUtc,
            NonNegativeInt.Zero,
            settings);
        var delayedClose = LifecyclePolicy.Compute(
            descriptor,
            Lease(descriptor, now, now.AddDays(-21)),
            open,
            nowUtc,
            NonNegativeInt.Zero,
            settings);
        var audit = LifecyclePolicy.Compute(
            descriptor,
            Lease(descriptor, now, now.AddDays(-1)),
            completed,
            nowUtc,
            NonNegativeInt.Zero,
            settings);
        var watcher = LifecyclePolicy.Compute(
            descriptor,
            Lease(descriptor, now, now.AddDays(-30)),
            completed,
            nowUtc,
            NonNegativeInt.Zero,
            settings);
        var settled = LifecyclePolicy.Compute(
            descriptor,
            Lease(descriptor, now, now.AddDays(-61)),
            completed,
            nowUtc,
            NonNegativeInt.Zero,
            settings);

        Assert.Equal(TrackingState.Active, hot.State);
        Assert.Equal(7, hot.IntervalMinutes.Value, 6);
        Assert.Equal(TrackingState.DormantTail, dormant.State);
        Assert.Equal(TrackingState.Settled, delayedClose.State);
        Assert.Equal(NonEmptyString.From(PlainString.From("Expired_DelayedClose")), delayedClose.CloseReason);
        Assert.Equal(TrackingState.PostCloseAudit, audit.State);
        Assert.Equal(UtcTimestamp.From(UtcInstant.From(now.AddDays(19))), audit.NextCheckAtUtc);
        Assert.Equal(TrackingState.CompletionWatcher, watcher.State);
        Assert.Equal(UtcTimestamp.From(UtcInstant.From(now.AddDays(10))), watcher.NextCheckAtUtc);
        Assert.Equal(TrackingState.Settled, settled.State);
        Assert.Equal(NonEmptyString.From(PlainString.From("Completed")), settled.CloseReason);
    }

    [Fact]
    public void Reopened_project_uses_reopen_anchor_even_when_first_observed_is_old()
    {
        var now = DateTimeOffset.UtcNow;
        var descriptor = MostaqlSource.Instance;
        var previous = Lease(descriptor, now, now.AddDays(-90)) with
        {
            ReopenedAtUtc = UtcTimestamp.From(UtcInstant.From(now.AddHours(-1))),
        };

        var decision = LifecyclePolicy.Compute(
            descriptor,
            previous,
            Observed(descriptor, "synthetic-open"),
            UtcTimestamp.From(UtcInstant.From(now)),
            NonNegativeInt.Zero,
            new AdminRuntimeSettings { JitterPercent = 0 });

        Assert.Equal(TrackingState.Active, decision.State);
        Assert.Null(decision.CloseReason);
    }

    [Fact]
    public void LifecyclePolicy_ElasticStretch_And_BudgetScaling_PreventUnboundedBacklog()
    {
        var descriptor = MostaqlSource.Instance;
        var now = DateTimeOffset.UtcNow;
        var settings = new AdminRuntimeSettings { P2HotMinutes = 2, JitterPercent = 0 };
        var lease = Lease(descriptor, now, now);

        var lowBudgetIdle = LifecyclePolicy.Compute(
            descriptor,
            lease,
            Observed(descriptor, "synthetic-open"),
            UtcTimestamp.From(UtcInstant.From(now)),
            NonNegativeInt.Zero,
            settings,
            effectiveWorkRpm: NonNegativeDouble.From(PlainDouble.From(5.0)));

        var lowBudgetHeavy = LifecyclePolicy.Compute(
            descriptor,
            lease,
            Observed(descriptor, "synthetic-open"),
            UtcTimestamp.From(UtcInstant.From(now)),
            NonNegativeInt.From(PlainInt.From(500)),
            settings,
            effectiveWorkRpm: NonNegativeDouble.From(PlainDouble.From(5.0)));

        var highBudgetIdle = LifecyclePolicy.Compute(
            descriptor,
            lease,
            Observed(descriptor, "synthetic-open"),
            UtcTimestamp.From(UtcInstant.From(now)),
            NonNegativeInt.Zero,
            settings,
            effectiveWorkRpm: NonNegativeDouble.From(PlainDouble.From(27.0)));

        // Tight 5 RPM budget scales Hot baseline from 2m -> 5m; heavy backlog stretches 6x to 30m.
        Assert.Equal(5.0, lowBudgetIdle.IntervalMinutes.Value, precision: 3);
        Assert.Equal(30.0, lowBudgetHeavy.IntervalMinutes.Value, precision: 3);
        Assert.Equal(2.0, highBudgetIdle.IntervalMinutes.Value, precision: 3);
        Assert.InRange(lowBudgetHeavy.IntervalMinutes.Value, 5.0, LifecyclePolicy.MaxIntervalMinutes);
    }

    [Fact]
    public void Dwrr_honors_explicit_freeze_duration()
    {
        var scheduler = new DwrrScheduler(rateLimitFreezeDuration: TimeSpan.FromMinutes(3));

        // ADR-0024: FreezeColdLane(duration) honors the caller-supplied duration instead of ignoring it.
        scheduler.FreezeColdLane(TimeSpan.FromMinutes(3));

        Assert.True(scheduler.IsColdFrozen(UtcTimestamp.From(UtcInstant.From(DateTimeOffset.UtcNow.AddMinutes(2)))).Value);
        Assert.False(scheduler.IsColdFrozen(UtcTimestamp.From(UtcInstant.From(DateTimeOffset.UtcNow.AddMinutes(4)))).Value);

        scheduler.FreezeColdLane(TimeSpan.FromMinutes(10));

        Assert.True(scheduler.IsColdFrozen(UtcTimestamp.From(UtcInstant.From(DateTimeOffset.UtcNow.AddMinutes(8)))).Value);
        Assert.False(scheduler.IsColdFrozen(UtcTimestamp.From(UtcInstant.From(DateTimeOffset.UtcNow.AddMinutes(11)))).Value);
    }

    [Fact]
    public async Task Rate_controller_enforces_configured_minimum_spacing_between_work_sends()
    {
        var settings = new AdminRuntimeSettings
        {
            MinSpacingMs = 2000,
            P1FloorSeconds = 10,
            JitterPercent = 0,
        };
        var rate = new SourceRateController(RateLimitRpm.From(PlainInt.From(28)), settings: settings);

        await rate.WaitAsync(SourceRequestKind.Work);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            rate.WaitAsync(SourceRequestKind.Work, cancellation.Token));
    }

    [Fact]
    public void Lifecycle_jitter_is_bounded_by_the_configured_percentage()
    {
        var now = DateTimeOffset.UtcNow;
        var descriptor = MostaqlSource.Instance;
        var settings = new AdminRuntimeSettings
        {
            P2HotMinutes = 10,
            JitterPercent = 50,
        };

        var decision = LifecyclePolicy.Compute(
            descriptor,
            Lease(descriptor, now, now),
            Observed(descriptor, "synthetic-open"),
            UtcTimestamp.From(UtcInstant.From(now)),
            NonNegativeInt.Zero,
            settings);

        Assert.InRange(decision.IntervalMinutes.Value, 10.0, 15.0);
    }

    [Fact]
    public void Rate_limit_backoff_uses_the_configured_cooldown()
    {
        var settings = new AdminRuntimeSettings { BackoffMinutes = 2 };
        var rate = new SourceRateController(RateLimitRpm.From(PlainInt.From(28)), settings: settings);
        var before = DateTimeOffset.UtcNow;

        rate.OnRateLimited();

        var after = DateTimeOffset.UtcNow;
        Assert.True(rate.IsBackingOff.Value);
        Assert.Equal(TimeSpan.FromMinutes(2), rate.Backoff);
        Assert.NotNull(rate.RateLimitedUntilUtc);
        Assert.InRange(rate.RateLimitedUntilUtc.Value.Primitive.Value, before.AddMinutes(2), after.AddMinutes(2));
    }

    [Fact]
    public void Invalid_saved_spacing_fails_closed_instead_of_running_an_unsafe_policy()
    {
        var repository = new MemorySettingsRepository();
        repository.SetGlobal(AdminRuntimeSettings.StorageSettingKey, new AdminRuntimeSettings { MinSpacingMs = 500 });

        var error = Assert.Throws<InvalidOperationException>(() => new AdminRuntimeSettingsState(repository));

        Assert.Contains("1,500", error.Message);
    }

    [Fact]
    public async Task Settings_editor_save_publishes_typed_state_and_explains_worker_restart()
    {
        var repository = new MemorySettingsRepository();
        var state = new AdminRuntimeSettingsState(repository);
        await using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddMudServices();
        context.Services.AddSingleton<ISettingsRepository>(repository);
        context.Services.AddSingleton(state);
        context.Services.AddSingleton<IAdminAuditService, RecordingAuditService>();
        context.Render<MudThemeProvider>();
        var cut = context.Render<SettingsEditor>();

        var rpm = cut.FindAll("div.filter-field")[0].QuerySelector("input")!;
        await rpm.InputAsync("6");
        await cut.WaitForAssertionAsync(() =>
            Assert.False(cut.Find("button[type='submit']").HasAttribute("disabled")));
        cut.Find("button[type='submit']").Click();
        await cut.WaitForAssertionAsync(() => Assert.Equal(6, state.Current.SteadyMaxRpm));

        var workers = cut.FindAll("div.filter-field")[1].QuerySelector("input")!;
        await workers.InputAsync("3");
        await cut.WaitForAssertionAsync(() =>
            Assert.False(cut.Find("button[type='submit']").HasAttribute("disabled")));
        cut.Find("button[type='submit']").Click();
        await cut.WaitForAssertionAsync(() =>
        {
            Assert.Equal(3, state.Current.WorkerCount);
            Assert.Contains("restart", cut.Markup, StringComparison.OrdinalIgnoreCase);
        });
    }

    private static ProjectDetails Observed(ISourceDescriptor descriptor, string status) => new()
    {
        Source = descriptor.Id,
        ProjectId = MostaqlK.Types.Brands.SiteProjectId.From(MostaqlK.Types.Primitives.PlainLong.From(123)),
        ProjectStatus = MostaqlK.Types.Brands.ProjectStatusText.From(MostaqlK.Types.Primitives.PlainString.From(status)),
        ProposalCount = MostaqlK.Types.Brands.ProposalCount.From(MostaqlK.Types.Primitives.PlainInt.From(3)),
    };

    private static WorkLease Lease(
        ISourceDescriptor descriptor,
        DateTimeOffset now,
        DateTimeOffset firstObserved) => new(
        WorkItemId.From(PlainLong.From(1)),
        descriptor.Id,
        SiteProjectId.From(PlainLong.From(123)),
        IngestionWorkKind.Lifecycle,
        DwrrScheduler.ColdLane,
        NonNegativeInt.From(PlainInt.From(1)),
        FencingToken.From(PlainString.From("token")),
        UtcTimestamp.From(UtcInstant.From(now)),
        UtcTimestamp.From(UtcInstant.From(firstObserved)),
        null,
        null,
        ProposalCount.From(PlainInt.From(0)),
        TrackingState.Active,
        NonNegativeInt.Zero,
        NonNegativeInt.Zero);

}
