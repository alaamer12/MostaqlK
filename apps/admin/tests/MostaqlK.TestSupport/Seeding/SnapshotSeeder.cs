using Microsoft.Data.Sqlite;
using MostaqlK.Core.Primitives;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.TestSupport.Seeding;

/// <summary>
/// Declarative description of one <c>project_snapshots</c> row. Optional fact
/// columns (<see cref="Status"/>, <see cref="ProposalCount"/>,
/// <see cref="BudgetRaw"/>, <see cref="DescriptionHash"/>) are omitted from the
/// INSERT when null, matching the reduced column lists persistence tests rely on;
/// schema defaults (<c>proposal_count = 0</c>) apply exactly as a hand-written
/// INSERT without those columns would.
/// </summary>
/// <param name="Source">Owning source (<c>source_id</c>).</param>
/// <param name="SiteProjectId">Site-side project id (<c>site_project_id</c>).</param>
/// <param name="ProjectId">Internal project row id (<c>project_id</c>).</param>
/// <param name="ObservedAtUtc">Observation timestamp (<c>observed_at_utc</c>).</param>
/// <param name="ContentHash">Content hash participating in the snapshot uniqueness key.</param>
/// <param name="FencingToken">Fencing token stamped on the row (<c>fencing_token</c>).</param>
public sealed record SnapshotSeed(
    SourceId Source,
    long SiteProjectId,
    long ProjectId,
    DateTimeOffset ObservedAtUtc,
    string ContentHash,
    string FencingToken)
{
    /// <summary>Listing status snapshot (<c>status</c>); null leaves the column unset.</summary>
    public string? Status { get; init; }

    /// <summary>Observed proposal count (<c>proposal_count</c>); null omits the column (default 0).</summary>
    public int? ProposalCount { get; init; }

    /// <summary>Raw budget text (<c>budget_raw</c>); null omits the column.</summary>
    public string? BudgetRaw { get; init; }

    /// <summary>Description hash (<c>description_hash</c>); null omits the column.</summary>
    public string? DescriptionHash { get; init; }

    /// <summary>Enrichment status (<c>enrichment_status</c>); defaults to <c>"Enriched"</c>.</summary>
    public string EnrichmentStatus { get; init; } = "Enriched";

    /// <summary>Auth mode (<c>auth_mode</c>); defaults to <c>"anonymous"</c>.</summary>
    public string AuthMode { get; init; } = "anonymous";

    /// <summary>
    /// When true the seeder emits <c>INSERT OR IGNORE</c> (silently skips rows that
    /// collide on <c>UNIQUE (source_id, site_project_id, observed_at_utc, content_hash)</c>);
    /// when false a plain <c>INSERT</c> runs and constraint violations throw.
    /// </summary>
    public bool IgnoreConflicts { get; init; }
}

/// <summary>
/// Seeds <c>project_snapshots</c> rows directly through
/// <see cref="SqliteConnectionFactory"/>. Opens a pooled connection per call —
/// nothing to dispose.
/// </summary>
public sealed class SnapshotSeeder(SqliteConnectionFactory factory)
{
    /// <summary>Inserts a single snapshot seed.</summary>
    public async Task SeedAsync(SnapshotSeed seed, CancellationToken ct = default)
    {
        using var connection = factory.CreateConnection();
        await InsertAsync(connection, seed, ct);
    }

    /// <summary>Inserts each seed in order.</summary>
    public async Task SeedManyAsync(IEnumerable<SnapshotSeed> seeds, CancellationToken ct = default)
    {
        using var connection = factory.CreateConnection();
        foreach (var seed in seeds)
        {
            await InsertAsync(connection, seed, ct);
        }
    }

    private static async Task InsertAsync(
        SqliteConnection connection,
        SnapshotSeed seed,
        CancellationToken ct)
    {
        var columns = new List<string>
        {
            "source_id", "site_project_id", "project_id", "observed_at_utc",
        };
        var parameters = new List<string>
        {
            "@source", "@siteProject", "@project", "@observed",
        };
        if (seed.Status is not null)
        {
            columns.Add("status");
            parameters.Add("@status");
        }

        if (seed.ProposalCount is { } proposalCount)
        {
            columns.Add("proposal_count");
            parameters.Add("@proposals");
        }

        if (seed.BudgetRaw is not null)
        {
            columns.Add("budget_raw");
            parameters.Add("@budgetRaw");
        }

        if (seed.DescriptionHash is not null)
        {
            columns.Add("description_hash");
            parameters.Add("@descriptionHash");
        }

        columns.AddRange(["content_hash", "enrichment_status", "auth_mode", "fencing_token"]);
        parameters.AddRange(["@contentHash", "@enrichmentStatus", "@authMode", "@fencingToken"]);

        using var command = connection.CreateCommand();
        command.CommandText =
            $"{(seed.IgnoreConflicts ? "INSERT OR IGNORE" : "INSERT")} INTO project_snapshots" +
            $" ({string.Join(", ", columns)}) VALUES ({string.Join(", ", parameters)});";
        command.Parameters.AddWithValue("@source", seed.Source.ToString());
        command.Parameters.AddWithValue("@siteProject", seed.SiteProjectId);
        command.Parameters.AddWithValue("@project", seed.ProjectId);
        command.Parameters.AddWithValue("@observed", FormatUtc(seed.ObservedAtUtc));
        if (seed.Status is not null)
        {
            command.Parameters.AddWithValue("@status", seed.Status);
        }

        if (seed.ProposalCount is { } proposals)
        {
            command.Parameters.AddWithValue("@proposals", proposals);
        }

        if (seed.BudgetRaw is not null)
        {
            command.Parameters.AddWithValue("@budgetRaw", seed.BudgetRaw);
        }

        if (seed.DescriptionHash is not null)
        {
            command.Parameters.AddWithValue("@descriptionHash", seed.DescriptionHash);
        }

        command.Parameters.AddWithValue("@contentHash", seed.ContentHash);
        command.Parameters.AddWithValue("@enrichmentStatus", seed.EnrichmentStatus);
        command.Parameters.AddWithValue("@authMode", seed.AuthMode);
        command.Parameters.AddWithValue("@fencingToken", seed.FencingToken);
        await command.ExecuteNonQueryAsync(ct);
    }

    private static string FormatUtc(DateTimeOffset value) =>
        CanonicalTimestamp.FormatUtc(UtcInstant.From(value));
}
