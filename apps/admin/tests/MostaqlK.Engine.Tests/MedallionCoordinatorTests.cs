using Microsoft.Data.Sqlite;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Infrastructure.Database.Medallion;
using MostaqlK.Infrastructure.Database.Schema;
using MostaqlK.Models;
using MostaqlK.Sources.Elharefa;
using MostaqlK.Sources.Elharefa.Persistence;
using MostaqlK.TestSupport.Generators;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Engine.Tests;

/// <summary>
/// ADR-0023 medallion proofs: the coordinator commits Bronze + Silver in one
/// transaction, honest 'unset'/'auth_gated' shapes satisfy the v16 contract,
/// a Silver contract violation rolls the Bronze write back with it, and
/// <see cref="BronzeSilverCoordinator.ReprojectSourceAsync"/> rebuilds Silver
/// offline from Bronze alone.
/// </summary>
public sealed class MedallionCoordinatorTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(
        Path.GetTempPath(),
        "mostaqlk-medallion-tests-" + Guid.NewGuid().ToString("N"));

    private readonly SqliteConnectionFactory _factory;
    private readonly BronzeSilverCoordinator _coordinator;

    public MedallionCoordinatorTests()
    {
        Directory.CreateDirectory(_tempDir);
        var dbPath = Path.Combine(_tempDir, "medallion.db");
        _factory = new SqliteConnectionFactory(
            FilePathBrand.From(PlainString.From(dbPath)),
            ensureSchema: true,
            [new CoreSchemaModule(), new ElharefaBronzeSchemaModule()]);

        var registry = new SourceRegistry([ElharefaSource.Instance]);
        _coordinator = new BronzeSilverCoordinator(
            _factory,
            new ProjectRepository(_factory, registry),
            new OwnerRepository(_factory, registry),
            new ProjectBidderRepository(_factory),
            [new BronzeSilverCoordinator.SourceMedallionBinding(
                new ElharefaBronzeStore(), new ElharefaProjector())]);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_tempDir, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public async Task CommitDetails_WritesBronzeAndSilver_WithHonestShapes()
    {
        var result = await _coordinator.CommitDetailsAsync(Details(7));

        Assert.True(result.IsOk.Value, result.IsError.Value ? result.Error.ToString() : null);
        using var connection = _factory.CreateConnection();

        // Bronze carries the native facts incl. the 0/0 → 'unset' sentinel.
        Assert.Equal(1L, (long)Scalar(connection,
            "SELECT COUNT(*) FROM elharefa_projects WHERE site_project_id = 7001;"));
        Assert.Equal("unset", (string?)Scalar(connection,
            "SELECT budget_state FROM elharefa_projects WHERE site_project_id = 7001;"));

        // Silver carries the polymorphic shapes + sync stamp.
        Assert.Equal("unset", (string?)Scalar(connection,
            "SELECT budget_shape FROM projects WHERE source_id = 'elharefa' AND site_project_id = 7001;"));
        Assert.Equal("auth_gated", (string?)Scalar(connection,
            "SELECT client_identity_state FROM projects WHERE source_id = 'elharefa' AND site_project_id = 7001;"));
        Assert.Equal("bucket", (string?)Scalar(connection,
            "SELECT duration_shape FROM projects WHERE source_id = 'elharefa' AND site_project_id = 7001;"));
        Assert.NotEqual(DBNull.Value, Scalar(connection,
            "SELECT bronze_synced_at_utc FROM projects WHERE source_id = 'elharefa' AND site_project_id = 7001;"));
    }

    [Fact]
    public async Task CommitDetails_RollsBackBronze_WhenSilverContractFails()
    {
        // Enriched claim with no budget AND no honest 'unset' shape — the v16
        // contract must reject it, and the Bronze upsert must roll back too.
        var bad = Details(8);
        bad.BudgetShape = null;
        bad.Budget = null;
        bad.ClientIdentityState = ClientIdentityState.Named;
        bad.Owner = new Owner
        {
            Source = ElharefaSource.Instance.Id,
            OwnerId = OwnerId.From(PlainLong.From(4242)),
            Name = PlainString.From("Client"),
        };

        var result = await _coordinator.CommitDetailsAsync(bad);

        Assert.True(result.IsError.Value);
        using var connection = _factory.CreateConnection();
        Assert.Equal(0L, (long)Scalar(connection,
            "SELECT COUNT(*) FROM elharefa_projects WHERE site_project_id = 8001;"));
        Assert.Equal(0L, (long)Scalar(connection,
            "SELECT COUNT(*) FROM projects WHERE source_id = 'elharefa' AND site_project_id = 8001;"));
    }

    [Fact]
    public async Task ReprojectSourceAsync_RebuildsSilver_FromBronzeAlone()
    {
        Assert.True((await _coordinator.CommitDetailsAsync(Details(9))).IsOk.Value);

        using (var connection = _factory.CreateConnection())
        {
            // Simulate Silver loss: delete the projected row entirely — Bronze
            // is the only surviving copy, so re-projection must rebuild it.
            using var wipe = connection.CreateCommand();
            wipe.CommandText = "DELETE FROM projects WHERE source_id = 'elharefa' AND site_project_id = 9001;";
            wipe.ExecuteNonQuery();
        }

        var result = await _coordinator.ReprojectSourceAsync(ElharefaSource.Instance.Id);

        Assert.True(result.IsOk.Value);
        Assert.Equal(1, result.Value.Value);
        using var verify = _factory.CreateConnection();
        Assert.Equal("unset", (string?)Scalar(verify,
            "SELECT budget_shape FROM projects WHERE source_id = 'elharefa' AND site_project_id = 9001;"));
        Assert.Equal("auth_gated", (string?)Scalar(verify,
            "SELECT client_identity_state FROM projects WHERE source_id = 'elharefa' AND site_project_id = 9001;"));
        Assert.NotEqual(DBNull.Value, Scalar(verify,
            "SELECT bronze_synced_at_utc FROM projects WHERE source_id = 'elharefa' AND site_project_id = 9001;"));
    }

    [Fact]
    public async Task ReprojectSourceAsync_UnknownSource_Errors()
    {
        var result = await _coordinator.ReprojectSourceAsync(SourceId.From(PlainString.From("nope")));
        Assert.True(result.IsError.Value);
    }

    /// <summary>An Enriched elharefa detail whose budget is the API's honest 0/0 'unset' sentinel.</summary>
    private static ProjectDetails Details(int siteId) => new()
    {
        Source = ElharefaSource.Instance.Id,
        ProjectId = SiteProjectId.From(PlainLong.From(siteId * 1000L + 1)),
        Title = ProjectTitle.From(PlainString.From("unset-budget job")),
        Url = ProjectUrl.From(PlainString.From(InertUrlGenerator.Project(ElharefaSource.Instance.Id, siteId * 1000L + 1))),
        Description = PlainString.From("desc"),
        Budget = null,
        BudgetShape = BudgetShapeKind.Unset,
        DurationShape = DurationShapeKind.Bucket,
        ClientIdentityState = ClientIdentityState.AuthGated,
        ProjectStatus = ProjectStatusText.From(PlainString.From("Open")),
        PublishTimeText = PlainString.From("2026-12-24T21:21:00"),
        EnrichmentStatus = EnrichmentStatus.Enriched,
        DiscoveredAt = UtcTimestamp.Now(),
        EnrichedAt = UtcTimestamp.Now(),
        Owner = new Owner
        {
            Source = ElharefaSource.Instance.Id,
            Name = PlainString.Empty,
        },
    };

    private static object Scalar(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar() ?? DBNull.Value;
    }
}
