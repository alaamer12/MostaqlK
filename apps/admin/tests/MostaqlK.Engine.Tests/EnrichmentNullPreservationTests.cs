using Microsoft.Data.Sqlite;
using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Models;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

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

            Assert.Equal("$100.00 - $250.00", details.Budget?.Value);
            Assert.Equal(30, details.DeliveryDays?.Primitive.Value);
            Assert.Equal("Open", details.ProjectStatus?.Value);
            Assert.Equal("fixed", details.ProjectType?.Value);
            Assert.Equal("monthly", details.RenewalPeriod?.Value);
            Assert.Equal("Executor Name", details.ExecutorName?.Value);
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
            updated.Budget = NonEmptyString.From(PlainString.From("$500.00"));
            updated.ProjectStatus = NonEmptyString.From(PlainString.From("Completed"));
            updated.DeliveryDays = null;
            Assert.True((await repository.UpsertDetailsAsync(updated)).IsOk.Value);

            var refreshed = await repository.GetDetailsAsync(Key);
            Assert.True(refreshed.IsOk.Value);
            var after = Assert.IsType<ProjectDetails>(refreshed.Value);
            Assert.Equal("$500.00", after.Budget?.Value);
            Assert.Equal("Completed", after.ProjectStatus?.Value);
            Assert.Equal(30, after.DeliveryDays?.Primitive.Value);
        });
    }

    private static ProjectDetails FullDetails(EnrichmentStatus enrichment) => new()
    {
        Source = SourceId.Mostaql,
        ProjectId = SiteProjectId,
        Title = ProjectTitle.From(PlainString.From("Synthetic project")),
        Url = ProjectUrl.From(PlainString.From("https://mostaql.com/project/2001")),
        Description = PlainString.From("Real description"),
        Budget = NonEmptyString.From(PlainString.From("$100.00 - $250.00")),
        ProjectType = NonEmptyString.From(PlainString.From("fixed")),
        RenewalPeriod = NonEmptyString.From(PlainString.From("monthly")),
        DeliveryDays = DurationDays.From(PlainInt.From(30)),
        ProjectStatus = NonEmptyString.From(PlainString.From("Open")),
        ExecutorName = NonEmptyString.From(PlainString.From("Executor Name")),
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
        Url = ProjectUrl.From(PlainString.From("https://mostaql.com/project/2001")),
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
