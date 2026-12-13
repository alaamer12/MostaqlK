using Microsoft.Data.Sqlite;
using MostaqlK.Core.Primitives;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.TestSupport.Seeding;

/// <summary>
/// Declarative description of one <c>admin_project_state</c> row. Only the
/// columns tests actually vary are exposed; the rest fall back to schema
/// defaults (<c>tracking_state = 'Active'</c>, <c>lane = 1</c>,
/// <c>scheduled_interval_min = 2</c>, counters = 0).
/// </summary>
/// <param name="Source">Owning source (<c>source_id</c>).</param>
/// <param name="SiteProjectId">Site-side project id (<c>site_project_id</c>).</param>
/// <param name="FirstObservedAtUtc">First observation timestamp (<c>first_observed_at_utc</c>).</param>
public sealed record ProjectStateSeed(
    SourceId Source,
    long SiteProjectId,
    DateTimeOffset FirstObservedAtUtc)
{
    /// <summary>Current listing status (<c>current_status</c>); null leaves the column unset.</summary>
    public string? CurrentStatus { get; init; }

    /// <summary>Current proposal count (<c>current_proposal_count</c>); null omits the column (default 0).</summary>
    public int? CurrentProposalCount { get; init; }

    /// <summary>Queue lane (<c>lane</c>); null omits the column (default 1).</summary>
    public int? Lane { get; init; }

    /// <summary>Last observation timestamp (<c>last_observed_at_utc</c>); null omits the column.</summary>
    public DateTimeOffset? LastObservedAtUtc { get; init; }
}

/// <summary>
/// Seeds <c>admin_project_state</c> rows directly through
/// <see cref="SqliteConnectionFactory"/>. Opens a pooled connection per call —
/// nothing to dispose. The table FKs to
/// <c>projects(source_id, site_project_id)</c>, so a projects row must already
/// exist for the key.
/// </summary>
public sealed class ProjectStateSeeder(SqliteConnectionFactory factory)
{
    /// <summary>Inserts a single project-state seed.</summary>
    public async Task SeedAsync(ProjectStateSeed seed, CancellationToken ct = default)
    {
        using var connection = factory.CreateConnection();
        await InsertAsync(connection, seed, ct);
    }

    /// <summary>Inserts each seed in order.</summary>
    public async Task SeedManyAsync(IEnumerable<ProjectStateSeed> seeds, CancellationToken ct = default)
    {
        using var connection = factory.CreateConnection();
        foreach (var seed in seeds)
        {
            await InsertAsync(connection, seed, ct);
        }
    }

    private static async Task InsertAsync(
        SqliteConnection connection,
        ProjectStateSeed seed,
        CancellationToken ct)
    {
        var columns = new List<string>
        {
            "source_id", "site_project_id", "first_observed_at_utc",
        };
        var parameters = new List<string>
        {
            "@source", "@siteProject", "@firstObserved",
        };
        if (seed.CurrentStatus is not null)
        {
            columns.Add("current_status");
            parameters.Add("@status");
        }

        if (seed.CurrentProposalCount is { } proposalCount)
        {
            columns.Add("current_proposal_count");
            parameters.Add("@proposals");
        }

        if (seed.Lane is { } lane)
        {
            columns.Add("lane");
            parameters.Add("@lane");
        }

        if (seed.LastObservedAtUtc is { } lastObserved)
        {
            columns.Add("last_observed_at_utc");
            parameters.Add("@lastObserved");
        }

        using var command = connection.CreateCommand();
        command.CommandText =
            $"INSERT INTO admin_project_state ({string.Join(", ", columns)})" +
            $" VALUES ({string.Join(", ", parameters)});";
        command.Parameters.AddWithValue("@source", seed.Source.ToString());
        command.Parameters.AddWithValue("@siteProject", seed.SiteProjectId);
        command.Parameters.AddWithValue("@firstObserved", FormatUtc(seed.FirstObservedAtUtc));
        if (seed.CurrentStatus is not null)
        {
            command.Parameters.AddWithValue("@status", seed.CurrentStatus);
        }

        if (seed.CurrentProposalCount is { } proposals)
        {
            command.Parameters.AddWithValue("@proposals", proposals);
        }

        if (seed.Lane is { } laneValue)
        {
            command.Parameters.AddWithValue("@lane", laneValue);
        }

        if (seed.LastObservedAtUtc is { } lastObservedValue)
        {
            command.Parameters.AddWithValue("@lastObserved", FormatUtc(lastObservedValue));
        }

        await command.ExecuteNonQueryAsync(ct);
    }

    private static string FormatUtc(DateTimeOffset value) =>
        CanonicalTimestamp.FormatUtc(UtcInstant.From(value));
}
