using MostaqlK.Admin.Persistence;
using MostaqlK.Core.Access;
using MostaqlK.Infrastructure.Database.Schema;
using MostaqlK.TestSupport;
using MostaqlK.TestSupport.Fakes;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Tests;

/// <summary>
/// Contract suite proving the in-memory
/// <see cref="InMemoryEntitlementAuthority"/> fake and the production
/// <see cref="SqliteEntitlementRepository"/> agree on every read the access
/// vessel consumes: plan resolution, feature grants, config bounds, quota
/// windows, and the Tier-50 requirement lookup. Both implementations run the
/// same seeded scenario through the same assertions — divergence is a
/// contract defect, not a test artifact.
/// </summary>
public sealed class EntitlementAuthorityContractTests
{
    private const string Feature = "test.gated.feature";
    private const string UngatedFeature = "test.ungated.feature";
    private const string Metric = "metric.fetches";
    private const string RpmKey = "settings_max_requests_per_minute";

    private static readonly BucketSubjectKey Subject =
        BucketSubjectKey.From(PlainString.From("contract-subject"));

    private static readonly FeatureId GatedFeature =
        FeatureId.From(PlainString.From(Feature));

    [Fact]
    public async Task UnknownSubject_ResolvesFreePlan_WithEmptyGrants() =>
        await RunAsync(async harness =>
        {
            var snapshot = harness.Entitlement.GetSnapshot(Subject);

            Assert.True(snapshot.IsOk.Value);
            Assert.Equal("free", snapshot.Value.Plan.ToString());
            Assert.Empty(snapshot.Value.FeatureGrants);
            Assert.Equal(Subject, snapshot.Value.Subject);
        });

    [Fact]
    public async Task ActiveSubscription_ResolvesPlan_GrantsAndBounds() =>
        await RunAsync(async harness =>
        {
            await harness.SeedAsync();

            var snapshot = harness.Entitlement.GetSnapshot(Subject);

            Assert.True(snapshot.IsOk.Value);
            Assert.Equal("pro", snapshot.Value.Plan.ToString());
            Assert.Contains(GatedFeature, snapshot.Value.FeatureGrants);
            var rpm = snapshot.Value.ConfigBounds[SettingKey.From(PlainString.From(RpmKey))];
            Assert.Equal(4, rpm.Max!.Value.Value);
        });

    [Fact]
    public async Task ExpiredSubscription_FallsBackToFree() =>
        await RunAsync(async harness =>
        {
            await harness.SeedAsync(expired: true);

            var snapshot = harness.Entitlement.GetSnapshot(Subject);

            Assert.True(snapshot.IsOk.Value);
            Assert.Equal("free", snapshot.Value.Plan.ToString());
            Assert.DoesNotContain(GatedFeature, snapshot.Value.FeatureGrants);
        });

    [Fact]
    public async Task RequirementFor_AnchorsLowestRankIncludedPlan() =>
        await RunAsync(async harness =>
        {
            await harness.SeedRequirementAsync();

            var requirement = harness.Policy.RequirementFor(GatedFeature);

            Assert.NotNull(requirement);
            // 'pro' (rank 10) beats 'enterprise' (rank 20) as the upgrade target.
            Assert.Equal("pro", requirement.RequiredPlan.ToString());
            Assert.Equal(UpgradePresentationMode.InteractivePreview, requirement.Presentation);
            Assert.Equal("upgrade_pro", requirement.UpgradeActionKey.ToString());
        });

    [Fact]
    public async Task UngatedFeature_HasNoRequirement() =>
        await RunAsync(async harness =>
        {
            await harness.SeedRequirementAsync();

            Assert.Null(harness.Policy.RequirementFor(
                FeatureId.From(PlainString.From(UngatedFeature))));
        });

    [Fact]
    public async Task QuotaSnapshot_CarriesLimitsUsageAndWindow() =>
        await RunAsync(async harness =>
        {
            await harness.SeedAsync();
            await harness.SeedUsageAsync(used: 7);

            var quota = harness.Quota.GetSnapshot(Subject);

            Assert.True(quota.IsOk.Value);
            var metric = QuotaMetricId.From(PlainString.From(Metric));
            Assert.Equal(50, quota.Value.Limit(metric).Value);
            Assert.Equal(7, quota.Value.Used(metric).Value);
            // 'none' window kind → cumulative 'all' window: epoch start, year-9999 reset.
            Assert.Equal(
                UtcTimestamp.From(UtcInstant.From(DateTimeOffset.UnixEpoch)),
                quota.Value.WindowStartUtc);
            Assert.Contains("9999", quota.Value.ResetAtUtc.ToString(), StringComparison.Ordinal);
        });

    /// <summary>Runs <paramref name="assertions"/> against BOTH authorities — the contract is the pair agreeing.</summary>
    private static async Task RunAsync(Func<Harness, Task> assertions)
    {
        await using (var memory = await Harness.CreateMemoryAsync())
        {
            await assertions(memory);
        }

        await using (var sqlite = await Harness.CreateSqliteAsync())
        {
            await assertions(sqlite);
        }
    }

    /// <summary>Per-implementation harness: seeds identically through each authority's own write surface.</summary>
    private sealed class Harness : IAsyncDisposable
    {
        private readonly InMemoryEntitlementAuthority? _memory;
        private readonly TestDatabase? _db;
        private readonly SqliteEntitlementRepository? _sqlite;

        private Harness(
            InMemoryEntitlementAuthority? memory,
            TestDatabase? db,
            SqliteEntitlementRepository? sqlite)
        {
            _memory = memory;
            _db = db;
            _sqlite = sqlite;
        }

        public IEntitlementSnapshotSource Entitlement =>
            (IEntitlementSnapshotSource?)_memory ?? _sqlite!;

        public IQuotaSnapshotSource Quota =>
            (IQuotaSnapshotSource?)_memory ?? _sqlite!;

        public IEntitlementPolicy Policy =>
            (IEntitlementPolicy?)_memory ?? _sqlite!;

        public static Task<Harness> CreateMemoryAsync() =>
            Task.FromResult(new Harness(new InMemoryEntitlementAuthority(), null, null));

        public static async Task<Harness> CreateSqliteAsync()
        {
            var db = TestDatabase.Create(
            [
                new CoreSchemaModule(),
                new AdminEntitlementSchemaModule(),
            ]);
            var sqlite = new SqliteEntitlementRepository(db.Factory);
            // Warm the schema so the first snapshot read never races migration.
            await sqlite.ListPlansAsync().ConfigureAwait(false);
            return new Harness(null, db, sqlite);
        }

        /// <summary>Seeds the pro-plan scenario: subscription→pro, feature grant, RPM bound, quota limit.</summary>
        public async Task SeedAsync(bool expired = false)
        {
            if (_memory is not null)
            {
                _memory.SeedEntitlement("pro", Feature, isIncluded: true,
                    presentationMode: "interactive_preview", actionKey: "upgrade_pro");
                _memory.SeedPlanBound("pro", RpmKey, min: null, max: 4);
                _memory.SeedQuotaLimit("pro", Metric, 50, "none");
                _memory.SeedSubscription(
                    Subject.ToString(), "pro", "active",
                    expired ? DateTimeOffset.UtcNow.AddDays(-1) : null);
                return;
            }

            await _sqlite!.UpsertFeatureEntitlementAsync(
                "pro", Feature, true, "interactive_preview", "upgrade_pro", null, CancellationToken.None);
            await _sqlite.UpsertPlanBoundAsync(
                "pro", RpmKey, null, null, null, 4, "upgrade_pro", null, CancellationToken.None);
            await _sqlite.UpsertQuotaLimitAsync(
                "pro", Metric, 50, "none", "upgrade_quota", CancellationToken.None);
            await _sqlite.UpsertSubscriptionAsync(
                Subject.ToString(), "pro", "active",
                expired ? DateTimeOffset.UtcNow.AddDays(-1).ToString("O") : null,
                null, null, null, CancellationToken.None);
        }

        /// <summary>Seeds requirement rows on both paid plans (pro + enterprise) for the anchor test.</summary>
        public async Task SeedRequirementAsync()
        {
            if (_memory is not null)
            {
                _memory.SeedEntitlement("pro", Feature, true, "interactive_preview", "upgrade_pro");
                _memory.SeedEntitlement("enterprise", Feature, true, "hard_redirect", "upgrade_ent");
                return;
            }

            Assert.NotNull(_sqlite);
            await _sqlite.UpsertFeatureEntitlementAsync(
                "pro", Feature, true, "interactive_preview", "upgrade_pro", null, CancellationToken.None);
            await _sqlite.UpsertFeatureEntitlementAsync(
                "enterprise", Feature, true, "hard_redirect", "upgrade_ent", null, CancellationToken.None);
        }

        /// <summary>Seeds 7 used units for the 'all' window (window_kind 'none').</summary>
        public async Task SeedUsageAsync(long used)
        {
            if (_memory is not null)
            {
                _memory.SeedUsage(Subject.ToString(), Metric, "all", used);
                return;
            }

            await using var connection = _db!.Factory.CreateConnection();
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT OR REPLACE INTO subject_quota_usage
                    (subject_id, metric_id, window_key, used_count, reset_at_utc, updated_at_utc)
                VALUES ($subject, $metric, 'all', $used, NULL, $now);
                """;
            command.Parameters.AddWithValue("$subject", Subject.ToString());
            command.Parameters.AddWithValue("$metric", Metric);
            command.Parameters.AddWithValue("$used", used);
            command.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
            await command.ExecuteNonQueryAsync();
        }

        public async ValueTask DisposeAsync()
        {
            _db?.Dispose();
            await ValueTask.CompletedTask;
        }
    }
}
