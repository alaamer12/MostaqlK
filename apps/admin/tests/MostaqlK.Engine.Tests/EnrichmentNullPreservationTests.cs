using Microsoft.Data.Sqlite;
using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Models;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.TestSupport.Generators;

namespace MostaqlK.Engine.Tests;

/// <summary>
/// The details upsert must never let a degraded re-parse erase known-good fields: NULL budget,
/// delivery days, status, type, executor, owner link and empty client name/description all keep
/// the stored value, while genuine new values still overwrite. Regression cover for the
/// null-clobber path found in the field-nullability traceback.
/// </summary>
public sealed class EnrichmentNullPreservationTests
{
    private static readonly SiteProjectId SiteProjectId = SiteProjectId.From(PlainLong.From(2001));
    private static readonly SourceProjectId Key = new(SourceId.Mostaql, SiteProjectId);

    [Fact]
    public async Task Degraded_reenrichment_preserves_known_fields_and_still_accepts_new_values()
    {
        await WithRepositoryAsync(async (repository, dbPath) =>
        {
            var enriched = FullDetails(enrichment: EnrichmentStatus.Enriched);
            Assert.True((await repository.UpsertDetailsAsync(enriched)).IsOk.Value);

            // Second crawl: parser produced a title but every contractual field resolved null.
            var degraded = MinimalDetails(enrichment: EnrichmentStatus.Failed);
            Assert.True((await repository.UpsertDetailsAsync(degraded)).IsOk.Value);

            var stored = await repository.GetDetailsAsync(Key);
            Assert.True(stored.IsOk.Value);
            var details = Assert.IsType<ProjectDetails>(stored.Value);

            Assert.Equal("$100.00 - $250.00", details.Budget?.Primitive.Value);
            Assert.Equal(30, details.DeliveryDays?.Primitive.Value);
            Assert.Equal("Open", details.ProjectStatus?.Primitive.Value);
            Assert.Equal("fixed", details.ProjectType?.Primitive.Value);
            Assert.Equal("monthly", details.RenewalPeriod?.Primitive.Value);
            Assert.Equal("Executor Name", details.ExecutorName?.Primitive.Value);
            Assert.Equal(EnrichmentStatus.Failed, details.EnrichmentStatus);
            Assert.NotNull(details.EnrichedAt);

            // client_name/description live on the projects row but surface through the owners
            // join in GetDetailsAsync — assert the columns directly.
            await using (var connection = new SqliteConnection($"Data Source={dbPath};Mode=ReadOnly"))
            {
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText =
                    "SELECT client_name, description FROM projects WHERE source_id='mostaql' AND site_project_id=2001;";
                await using var reader = await command.ExecuteReaderAsync();
                Assert.True(await reader.ReadAsync());
                Assert.Equal("Client Name", reader.GetString(0));
                Assert.Equal("Real description", reader.GetString(1));
            }

            // Third crawl: genuine new values still overwrite — COALESCE preserves, it does not freeze.
            var updated = FullDetails(enrichment: EnrichmentStatus.Enriched);
            updated.Budget = BudgetText.From(PlainString.From("$500.00"));
            updated.ProjectStatus = ProjectStatusText.From(PlainString.From("Completed"));
            updated.DeliveryDays = null;
            Assert.True((await repository.UpsertDetailsAsync(updated)).IsOk.Value);

            var refreshed = await repository.GetDetailsAsync(Key);
            Assert.True(refreshed.IsOk.Value);
            var after = Assert.IsType<ProjectDetails>(refreshed.Value);
            Assert.Equal("$500.00", after.Budget?.Primitive.Value);
            Assert.Equal("Completed", after.ProjectStatus?.Primitive.Value);
            Assert.Equal(30, after.DeliveryDays?.Primitive.Value);
        });
    }

    /// <summary>
    /// The Enriched contract is enforced twice: the repository rejects a violating write with
    /// DB-005 before SQL runs, and the migration-0011 triggers abort it even when raw SQL
    /// bypasses the repository entirely.
    /// </summary>
    [Fact]
    public async Task Enriched_contract_is_enforced_at_repository_and_database_level()
    {
        await WithRepositoryAsync(async (repository, dbPath) =>
        {
            // Repository layer: every contractual omission is a typed error, not a silent NULL.
            var noBudget = FullDetails(enrichment: EnrichmentStatus.Enriched);
            noBudget.Budget = null;
            var budgetResult = await repository.UpsertDetailsAsync(noBudget);
            Assert.True(budgetResult.IsError.Value);
            Assert.Equal("DB-005", budgetResult.Error.Code.Value);

            var noDaysNoRenewal = FullDetails(enrichment: EnrichmentStatus.Enriched);
            noDaysNoRenewal.DeliveryDays = null;
            noDaysNoRenewal.RenewalPeriod = null;
            Assert.True((await repository.UpsertDetailsAsync(noDaysNoRenewal)).IsError.Value);

            var blankOwner = FullDetails(enrichment: EnrichmentStatus.Enriched);
            blankOwner.Owner.Name = PlainString.Empty;
            Assert.True((await repository.UpsertDetailsAsync(blankOwner)).IsError.Value);

            var noTimestamp = FullDetails(enrichment: EnrichmentStatus.Enriched);
            noTimestamp.EnrichedAt = null;
            Assert.True((await repository.UpsertDetailsAsync(noTimestamp)).IsError.Value);

            // Database layer: raw SQL bypassing the repository hits the trigger abort.
            await using (var connection = new SqliteConnection($"Data Source={dbPath}"))
            {
                await connection.OpenAsync();
                await using var insert = connection.CreateCommand();
                insert.CommandText = $$"""
                    INSERT INTO projects
                        (project_id, source_id, site_project_id, title, url, client_name,
                         publish_time_number, publish_time_text, proposal_count, proposal_count_text,
                         description, is_unread, enrichment_status, discovered_at, enriched_at)
                    VALUES
                        (99001, 'mostaql', 2999, 'bypass', '{{UrlFixtureGenerator.MostaqlCanonicalProjectUrl(2999, "x")}}', 'Client',
                         1, 'now', 0, '', 'd', 0, 'Enriched', '2026-01-01T00:00:00Z', '2026-01-01T00:00:00Z');
                    """;
                var ex = await Assert.ThrowsAsync<SqliteException>(() => insert.ExecuteNonQueryAsync());
                Assert.Contains("detail contract", ex.Message);
            }

            // Recurring-contract exemption holds at both layers: renewal_period satisfies
            // the delivery-days requirement.
            var recurring = FullDetails(enrichment: EnrichmentStatus.Enriched);
            recurring.DeliveryDays = null;
            recurring.RenewalPeriod = RenewalPeriodText.From(PlainString.From("monthly"));
            Assert.True((await repository.UpsertDetailsAsync(recurring)).IsOk.Value);
        });
    }

    private static ProjectDetails FullDetails(EnrichmentStatus enrichment) => new()
    {
        Source = SourceId.Mostaql,
        ProjectId = SiteProjectId,
        Title = ProjectTitle.From(PlainString.From("Synthetic project")),
        Url = ProjectUrl.From(PlainString.From(UrlFixtureGenerator.MostaqlCanonicalProjectUrl(2001, "x"))),
        Description = PlainString.From("Real description"),
        Budget = BudgetText.From(PlainString.From("$100.00 - $250.00")),
        ProjectType = ProjectTypeText.From(PlainString.From("fixed")),
        RenewalPeriod = RenewalPeriodText.From(PlainString.From("monthly")),
        DeliveryDays = DurationDays.From(PlainInt.From(30)),
        ProjectStatus = ProjectStatusText.From(PlainString.From("Open")),
        ExecutorName = PersonName.From(PlainString.From("Executor Name")),
        ProposalCount = ProposalCount.From(PlainInt.From(7)),
        Owner = new Owner
        {
            Source = SourceId.Mostaql,
            OwnerId = OwnerId.From(PlainLong.From(777)),
            Name = PlainString.From("Client Name"),
        },
        EnrichmentStatus = enrichment,
        DiscoveredAt = UtcTimestamp.Now(),
        EnrichedAt = enrichment == EnrichmentStatus.Enriched ? UtcTimestamp.Now() : null,
    };

    private static ProjectDetails MinimalDetails(EnrichmentStatus enrichment) => new()
    {
        Source = SourceId.Mostaql,
        ProjectId = SiteProjectId,
        Title = ProjectTitle.From(PlainString.From("Synthetic project")),
        Url = ProjectUrl.From(PlainString.From(UrlFixtureGenerator.MostaqlCanonicalProjectUrl(2001, "x"))),
        Description = PlainString.Empty,
        Owner = new Owner { Source = SourceId.Mostaql, Name = PlainString.Empty },
        EnrichmentStatus = enrichment,
        DiscoveredAt = UtcTimestamp.Now(),
        EnrichedAt = null,
    };

    private static async Task WithRepositoryAsync(Func<ProjectRepository, string, Task> test)
    {
        var directory = Path.Combine(Path.GetTempPath(), "mostaqlk-nullpreserve-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var databasePath = Path.Combine(directory, "test.db");
            var factory = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(databasePath)));
            using (factory.CreateConnection()) { }
            var repository = new ProjectRepository(factory, new SourceRegistry([MostaqlSource.Instance]));
            await test(repository, databasePath);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(directory, recursive: true);
        }
    }
}
