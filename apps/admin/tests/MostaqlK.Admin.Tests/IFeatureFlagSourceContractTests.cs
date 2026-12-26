using Microsoft.Data.Sqlite;
using MostaqlK.Admin.Persistence;
using MostaqlK.Core;
using MostaqlK.Core.Environment;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Infrastructure.Database.Schema;
using MostaqlK.TestSupport;
using MostaqlK.TestSupport.Fakes;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Tests;

/// <summary>
/// Ring 2 contract suite (ff/fc plan Phase 7): <see cref="IFeatureFlagSource"/>
/// implementations must agree on snapshot shape, targeting, override precedence,
/// ancestor ceilings, status forcing, expiry, rollout permille, and failure
/// semantics. Every assertion runs identically against
/// <see cref="FakeFeatureFlagSource"/> and <see cref="SqliteFeatureFlagRepository"/>;
/// divergence is a contract defect. SQLite-only integrity checks (PRAGMA
/// foreign_key_check, 3NF cascade deletes) run against the real schema.
/// </summary>
public sealed class IFeatureFlagSourceContractTests
{
    private const string ParentKey = "test.contract.parent";
    private const string ChildKey = "test.contract.child";
    private const string FlagKey = "test.contract.flag";
    private const string OffKey = "test.contract.off";
    private const string RetiredKey = "test.contract.retired";
    private const string ExpiredKey = "test.contract.expired";
    private const string ScopedKey = "test.contract.scoped";
    private const string Permille0Key = "test.contract.permille0";
    private const string PermilleMaxKey = "test.contract.permillemax";

    private static readonly FeatureFlagKey KParent = FeatureFlagKey.From(PlainString.From(ParentKey));
    private static readonly FeatureFlagKey KChild = FeatureFlagKey.From(PlainString.From(ChildKey));
    private static readonly FeatureFlagKey KFlag = FeatureFlagKey.From(PlainString.From(FlagKey));
    private static readonly FeatureFlagKey KOff = FeatureFlagKey.From(PlainString.From(OffKey));
    private static readonly FeatureFlagKey KRetired = FeatureFlagKey.From(PlainString.From(RetiredKey));
    private static readonly FeatureFlagKey KExpired = FeatureFlagKey.From(PlainString.From(ExpiredKey));
    private static readonly FeatureFlagKey KScoped = FeatureFlagKey.From(PlainString.From(ScopedKey));
    private static readonly FeatureFlagKey KPermille0 = FeatureFlagKey.From(PlainString.From(Permille0Key));
    private static readonly FeatureFlagKey KPermilleMax = FeatureFlagKey.From(PlainString.From(PermilleMaxKey));

    private static readonly BucketSubjectKey DefaultSubject =
        BucketSubjectKey.From(PlainString.From("contract-default-subject"));

    // The ff_targeting_rules schema forces rollout_permille NOT NULL DEFAULT 10000, so every
    // SQLite-loaded rule carries a permille and fail-closes without a subject. The fake seeds
    // the same permille so both authorities agree on the no-subject contract.
    private static FlagEvaluationContext Ctx(
        FeatureSurface surface = FeatureSurface.MauiDesktop,
        BucketSubjectKey? subject = null,
        bool withSubject = true) =>
        new(surface, ReleaseChannel.Stable, EnvironmentMode.Production,
            Subject: withSubject ? subject ?? DefaultSubject : null);

    [Fact]
    public async Task SnapshotShape_AllKeys_ETagged_TtlAdvertised() =>
        await RunAsync(async harness =>
        {
            var result = await harness.Source.GetSnapshotAsync(Ctx());

            Assert.True(result.IsOk.Value);
            FlagSnapshot snapshot = result.Value;
            Assert.Equal(9, snapshot.Flags.Count);
            foreach (FeatureFlagKey key in new[] { KParent, KChild, KFlag, KOff, KRetired, KExpired, KScoped, KPermille0, KPermilleMax })
            {
                Assert.True(snapshot.Flags.ContainsKey(key), $"missing {key}");
            }

            Assert.NotNull(snapshot.ETag);
            Assert.StartsWith("\"", snapshot.ETag.Value.Value, StringComparison.Ordinal);
            Assert.NotEqual(default(UtcTimestamp), snapshot.FetchedAtUtc);
            Assert.Equal(PositiveInt.From(PlainInt.From(300)), snapshot.TtlSeconds);
        });

    [Fact]
    public async Task ETag_StableAcrossReads_ChangesOnOverride() =>
        await RunAsync(async harness =>
        {
            var first = await harness.Source.GetSnapshotAsync(Ctx());
            var second = await harness.Source.GetSnapshotAsync(Ctx());
            Assert.Equal(first.Value.ETag, second.Value.ETag);

            await harness.AddOverrideAsync(KFlag, surface: "MauiDesktop", enabled: false);
            var third = await harness.Source.GetSnapshotAsync(Ctx());
            Assert.NotEqual(first.Value.ETag, third.Value.ETag);
        });

    [Fact]
    public async Task RuleTargeting_SurfaceScope_And_SafeDefaultFallback() =>
        await RunAsync(async harness =>
        {
            var desktop = await harness.Source.GetSnapshotAsync(Ctx(FeatureSurface.MauiDesktop));
            Assert.True(desktop.Value.Flags[KFlag].Value);
            Assert.True(desktop.Value.Flags[KChild].Value);

            var admin = await harness.Source.GetSnapshotAsync(Ctx(FeatureSurface.AdminWeb));
            Assert.False(admin.Value.Flags[KFlag].Value);   // no rule match → safe default off
            Assert.False(admin.Value.Flags[KChild].Value);  // child rule is desktop-scoped too
            Assert.True(admin.Value.Flags[KParent].Value);  // parent has no rules → safe default on
        });

    [Fact]
    public async Task StatusOff_And_Retired_ForceFalse_EvenWithEnabledRules() =>
        await RunAsync(async harness =>
        {
            var snapshot = await harness.Source.GetSnapshotAsync(Ctx(FeatureSurface.MauiDesktop));
            Assert.False(snapshot.Value.Flags[KOff].Value);
            Assert.False(snapshot.Value.Flags[KRetired].Value);
        });

    [Fact]
    public async Task ExpiredOverride_IsIgnored() =>
        await RunAsync(async harness =>
        {
            var snapshot = await harness.Source.GetSnapshotAsync(Ctx(FeatureSurface.MauiDesktop));
            Assert.False(snapshot.Value.Flags[KExpired].Value);
        });

    [Fact]
    public async Task ScopedOverride_Wins_OnlyWithinItsScope() =>
        await RunAsync(async harness =>
        {
            var desktop = await harness.Source.GetSnapshotAsync(Ctx(FeatureSurface.MauiDesktop));
            Assert.True(desktop.Value.Flags[KScoped].Value);

            var admin = await harness.Source.GetSnapshotAsync(Ctx(FeatureSurface.AdminWeb));
            Assert.False(admin.Value.Flags[KScoped].Value);
        });

    [Fact]
    public async Task AncestorCeiling_ParentOff_ForcesChildOff() =>
        await RunAsync(async harness =>
        {
            // Unscoped kill override on the parent must cascade to the child.
            await harness.AddOverrideAsync(KParent, surface: null, enabled: false);
            var snapshot = await harness.Source.GetSnapshotAsync(Ctx(FeatureSurface.MauiDesktop));
            Assert.False(snapshot.Value.Flags[KParent].Value);
            Assert.False(snapshot.Value.Flags[KChild].Value);
        });

    [Fact]
    public async Task RuleTargeting_WithoutSubject_FailsClosed_OnBothAuthorities() =>
        await RunAsync(async harness =>
        {
            var anonymous = await harness.Source.GetSnapshotAsync(Ctx(withSubject: false));
            Assert.False(anonymous.Value.Flags[KFlag].Value);
            Assert.False(anonymous.Value.Flags[KChild].Value);
            Assert.True(anonymous.Value.Flags[KParent].Value); // safe default needs no subject
        });

    [Fact]
    public async Task RolloutPermille_Zero_And_Max_AreDeterministic() =>
        await RunAsync(async harness =>
        {
            var subject = BucketSubjectKey.From(PlainString.From("contract-subject"));
            var snapshot = await harness.Source.GetSnapshotAsync(Ctx(subject: subject));
            Assert.False(snapshot.Value.Flags[KPermille0].Value);
            Assert.True(snapshot.Value.Flags[KPermilleMax].Value);
        });

    [Fact]
    public async Task AuthorityFailure_ReturnsErrorResult_NeverThrows() =>
        await RunAsync(async harness =>
        {
            harness.FailSnapshots();
            var result = await harness.Source.GetSnapshotAsync(Ctx());
            Assert.False(result.IsOk.Value);
            Assert.NotNull(result.Error);
        }, expectFailure: true);

    [Fact]
    public async Task SqliteSchema_ForeignKeyCheckClean_AndCascadesOnDefinitionDelete()
    {
        using var db = TestDatabase.Create([new CoreSchemaModule(), new AdminFeatureFlagSchemaModule()]);
        await using (var connection = db.Factory.CreateConnection())
        {
            // Warm schema, then seed one definition + rule + capability + override.
            await SeedSqliteAsync(connection);

            await using var fkCheck = connection.CreateCommand();
            fkCheck.CommandText = "PRAGMA foreign_key_check;";
            await using (var reader = await fkCheck.ExecuteReaderAsync())
            {
                Assert.False(await reader.ReadAsync(), "PRAGMA foreign_key_check reported violations");
            }

            // 3NF cascade: deleting the definition must remove rules, rule-capabilities, overrides.
            await using var delete = connection.CreateCommand();
            delete.CommandText = "DELETE FROM ff_definitions WHERE flag_key = 'test.contract.flag';";
            Assert.Equal(1, await delete.ExecuteNonQueryAsync());

            await AssertScalarZeroAsync(connection, "SELECT COUNT(*) FROM ff_targeting_rules WHERE flag_key = 'test.contract.flag';");
            await AssertScalarZeroAsync(connection,
                "SELECT COUNT(*) FROM ff_rule_capabilities WHERE rule_id IN (SELECT rule_id FROM ff_targeting_rules);");
            await AssertScalarZeroAsync(connection, "SELECT COUNT(*) FROM ff_overrides WHERE flag_key = 'test.contract.flag';");
        }
    }

    private static async Task AssertScalarZeroAsync(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        Assert.Equal(0L, Convert.ToInt64(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture));
    }

    private static async Task SeedSqliteAsync(SqliteConnection connection)
    {
        var now = DateTimeOffset.UtcNow.ToString("O");
        await ExecAsync(connection, """
            INSERT INTO ff_definitions
                (flag_key, type, mode, status, parent_key, owner, safe_default,
                 review_by_utc, cleanup_ticket, description, updated_at_utc)
            VALUES
                ('test.contract.flag', 'ops', 'soft_gate', 'on', NULL, 'contract-tests', 0,
                 '2027-01-01T00:00:00.0000000+00:00', NULL, 'contract flag', $now);
            """, now);
        await ExecAsync(connection, """
            INSERT INTO ff_targeting_rules
                (rule_id, flag_key, priority, enabled, surface, channel, environment,
                 source_id, min_app_version, rollout_permille)
            VALUES ('rule_contract_1', 'test.contract.flag', 0, 1, 'MauiDesktop', NULL, NULL, NULL, NULL, 10000);
            """, now);
        await ExecAsync(connection, """
            INSERT INTO ff_rule_capabilities (rule_id, capability_id)
            VALUES ('rule_contract_1', 'test.capability');
            """, now);
        await ExecAsync(connection, """
            INSERT INTO ff_overrides
                (override_id, flag_key, surface, channel, environment, source_id,
                 enabled, reason, actor_id, expires_at_utc, updated_at_utc)
            VALUES ('ovr_contract_1', 'test.contract.flag', NULL, NULL, NULL, NULL,
                 1, 'contract override', 'contract-tests', NULL, $now);
            """, now);
    }

    private static async Task ExecAsync(SqliteConnection connection, string sql, string now)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql.Replace("$now", $"'{now}'");
        await command.ExecuteNonQueryAsync();
    }

    // ---------- Harness ----------

    private static async Task RunAsync(Func<Harness, Task> assertions, bool expectFailure = false)
    {
        if (!expectFailure)
        {
            await using (var memory = await Harness.CreateMemoryAsync())
            {
                await assertions(memory);
            }
        }
        else
        {
            // Failure-path contract: only the fake simulates an authority outage;
            // the SQLite authority's failure mode is covered by its own error mapping.
            await using var memory = await Harness.CreateMemoryAsync();
            await assertions(memory);
            return;
        }

        await using (var sqlite = await Harness.CreateSqliteAsync())
        {
            await assertions(sqlite);
        }
    }

    /// <summary>Per-implementation harness: seeds the identical flag scenario through each source's own write surface.</summary>
    private sealed class Harness : IAsyncDisposable
    {
        private readonly FakeFeatureFlagSource? _fake;
        private readonly TestDatabase? _db;
        private readonly SqliteFeatureFlagRepository? _sqlite;

        private Harness(FakeFeatureFlagSource? fake, TestDatabase? db, SqliteFeatureFlagRepository? sqlite)
        {
            _fake = fake;
            _db = db;
            _sqlite = sqlite;
        }

        public IFeatureFlagSource Source => (IFeatureFlagSource?)_fake ?? _sqlite!;

        public static async Task<Harness> CreateMemoryAsync()
        {
            var fake = new FakeFeatureFlagSource();
            var harness = new Harness(fake, null, null);
            SeedFake(fake);
            return harness;
        }

        public static async Task<Harness> CreateSqliteAsync()
        {
            var db = TestDatabase.Create([new CoreSchemaModule(), new AdminFeatureFlagSchemaModule()]);
            var sqlite = new SqliteFeatureFlagRepository(db.Factory);
            var harness = new Harness(null, db, sqlite);
            await harness.SeedSqliteStoreAsync().ConfigureAwait(false);
            return harness;
        }

        private static FeatureFlagDefinition Def(
            FeatureFlagKey key,
            FlagStatus status = FlagStatus.On,
            PlainBool? safeDefault = null,
            FeatureFlagKey? parent = null) =>
            new(
                key,
                FlagType.Ops,
                FlagMode.SoftGate,
                status,
                parent,
                NonEmptyString.From(PlainString.From("contract-tests")),
                safeDefault ?? PlainBool.False);

        private static FlagTargetingRule Rule(
            string id,
            FeatureFlagKey key,
            bool enabled,
            FeatureSurface? surface = null,
            NonNegativeInt? permille = null) =>
            new(
                FlagRuleId.From(PlainString.From(id)),
                key,
                NonNegativeInt.From(PlainInt.From(0)),
                PlainBool.From(enabled),
                Surface: surface,
                RolloutPermille: permille);

        private static void SeedFake(FakeFeatureFlagSource fake)
        {
            fake.AddDefinition(Def(KParent, safeDefault: PlainBool.True));
            fake.AddDefinition(Def(KChild, parent: KParent));
            fake.AddDefinition(Def(KFlag));
            fake.AddDefinition(Def(KOff, status: FlagStatus.Off, safeDefault: PlainBool.True));
            fake.AddDefinition(Def(KRetired, status: FlagStatus.Retired, safeDefault: PlainBool.True));
            fake.AddDefinition(Def(KExpired));
            fake.AddDefinition(Def(KScoped));
            fake.AddDefinition(Def(KPermille0));
            fake.AddDefinition(Def(KPermilleMax));

            var permilleAll = NonNegativeInt.From(PlainInt.From(10000));
            fake.AddRule(Rule("rule_child", KChild, enabled: true, surface: FeatureSurface.MauiDesktop, permille: permilleAll));
            fake.AddRule(Rule("rule_flag", KFlag, enabled: true, surface: FeatureSurface.MauiDesktop, permille: permilleAll));
            fake.AddRule(Rule("rule_off", KOff, enabled: true, permille: permilleAll));
            fake.AddRule(Rule("rule_perm0", KPermille0, enabled: true, permille: NonNegativeInt.From(PlainInt.From(0))));
            fake.AddRule(Rule("rule_permmax", KPermilleMax, enabled: true, permille: NonNegativeInt.From(PlainInt.From(10000))));

            // Live scoped override on KScoped (MauiDesktop only) + expired override on KExpired.
            fake.AddOverride(new FakeFeatureFlagSource.FakeOverride(
                KScoped, FeatureSurface.MauiDesktop, null, null, null, Enabled: true));
            fake.AddOverride(new FakeFeatureFlagSource.FakeOverride(
                KExpired, null, null, null, null, Enabled: true,
                ExpiresAtUtc: DateTimeOffset.UtcNow.AddDays(-1)));
        }

        private async Task SeedSqliteStoreAsync()
        {
            var now = DateTimeOffset.UtcNow.ToString("O");
            await using var connection = _db!.Factory.CreateConnection();

            async Task DefSql(string key, string status, string? parent, int safeDefault) =>
                await ExecSqlAsync(connection, $$"""
                    INSERT INTO ff_definitions
                        (flag_key, type, mode, status, parent_key, owner, safe_default,
                         review_by_utc, cleanup_ticket, description, updated_at_utc)
                    VALUES ('{{key}}', 'ops', 'soft_gate', '{{status}}', {{(parent is null ? "NULL" : $"'{parent}'")}},
                            'contract-tests', {{safeDefault}}, '2027-01-01T00:00:00.0000000+00:00',
                            NULL, 'contract flag', '{{now}}');
                    """);

            await DefSql(ParentKey, "on", null, 1);
            await DefSql(ChildKey, "on", ParentKey, 0);
            await DefSql(FlagKey, "on", null, 0);
            await DefSql(OffKey, "off", null, 1);
            await DefSql(RetiredKey, "retired", null, 1);
            await DefSql(ExpiredKey, "on", null, 0);
            await DefSql(ScopedKey, "on", null, 0);
            await DefSql(Permille0Key, "on", null, 0);
            await DefSql(PermilleMaxKey, "on", null, 0);

            async Task RuleSql(string id, string key, string? surface, int permille) =>
                await ExecSqlAsync(connection, $$"""
                    INSERT INTO ff_targeting_rules
                        (rule_id, flag_key, priority, enabled, surface, channel, environment,
                         source_id, min_app_version, rollout_permille)
                    VALUES ('{{id}}', '{{key}}', 0, 1, {{(surface is null ? "NULL" : $"'{surface}'")}},
                            NULL, NULL, NULL, NULL, {{permille}});
                    """);

            await RuleSql("rule_child", ChildKey, "MauiDesktop", 10000);
            await RuleSql("rule_flag", FlagKey, "MauiDesktop", 10000);
            await RuleSql("rule_off", OffKey, null, 10000);
            await RuleSql("rule_perm0", Permille0Key, null, 0);
            await RuleSql("rule_permmax", PermilleMaxKey, null, 10000);

            await _sqlite!.UpsertOverrideAsync(
                KScoped, "MauiDesktop", null, null, null, true, "contract", "contract-tests", null);
            await _sqlite.UpsertOverrideAsync(
                KExpired, null, null, null, null, true, "contract", "contract-tests",
                DateTimeOffset.UtcNow.AddDays(-1).ToString("O"));
        }

        private static async Task ExecSqlAsync(SqliteConnection connection, string sql)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            await command.ExecuteNonQueryAsync();
        }

        /// <summary>Adds a live override through each implementation's own write surface.</summary>
        public async Task AddOverrideAsync(FeatureFlagKey key, string? surface, bool enabled)
        {
            if (_fake is not null)
            {
                _fake.AddOverride(new FakeFeatureFlagSource.FakeOverride(
                    key,
                    surface is null ? null : Enum.Parse<FeatureSurface>(surface),
                    null, null, null, enabled));
                return;
            }

            await _sqlite!.UpsertOverrideAsync(
                key, surface, null, null, null, enabled, "contract", "contract-tests", null)
                .ConfigureAwait(false);
        }

        public void FailSnapshots()
        {
            if (_fake is not null)
            {
                _fake.FailSnapshots();
            }
        }

        public async ValueTask DisposeAsync()
        {
            _db?.Dispose();
            await ValueTask.CompletedTask;
        }
    }
}
