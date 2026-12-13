using MostaqlK.Infrastructure.Database;

namespace MostaqlK.TestSupport.Seeding;

/// <summary>
/// Declarative description of one <c>project_skills</c> row
/// (<c>url</c> stays NULL, matching every existing seed site).
/// </summary>
/// <param name="ProjectId">Internal project row id (<c>project_id</c>).</param>
/// <param name="Name">Skill name (<c>name</c>).</param>
public sealed record ProjectSkillSeed(long ProjectId, string Name);

/// <summary>
/// Declarative description of one <c>assets</c> row.
/// </summary>
/// <param name="ProjectId">Internal project row id (<c>project_id</c>).</param>
/// <param name="FileName">Asset file name (<c>file_name</c>).</param>
/// <param name="Url">Asset URL (<c>url</c>).</param>
/// <param name="SizeBytes">Size in bytes (<c>size_bytes</c>).</param>
/// <param name="Extension">File extension without dot (<c>extension</c>).</param>
/// <param name="RequiresAuth">Whether the asset needs auth (<c>requires_auth</c>); defaults to false.</param>
public sealed record AssetSeed(
    long ProjectId,
    string FileName,
    string Url,
    long SizeBytes,
    string Extension)
{
    /// <summary>Auth requirement flag; stored as 0/1 in <c>requires_auth</c>.</summary>
    public bool RequiresAuth { get; init; }
}

/// <summary>
/// Seeds <c>project_skills</c> and <c>assets</c> child rows directly through
/// <see cref="SqliteConnectionFactory"/>. Opens a pooled connection per call —
/// nothing to dispose. Both tables FK to <c>projects(project_id)</c>, so the
/// project row must already exist.
/// </summary>
public sealed class ProjectRelationsSeeder(SqliteConnectionFactory factory)
{
    /// <summary>Inserts a single project-skill row.</summary>
    public async Task SeedSkillAsync(ProjectSkillSeed seed, CancellationToken ct = default)
    {
        using var connection = factory.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO project_skills (project_id, name) VALUES (@project, @name);";
        command.Parameters.AddWithValue("@project", seed.ProjectId);
        command.Parameters.AddWithValue("@name", seed.Name);
        await command.ExecuteNonQueryAsync(ct);
    }

    /// <summary>Inserts each project-skill seed in order.</summary>
    public async Task SeedSkillsAsync(IEnumerable<ProjectSkillSeed> seeds, CancellationToken ct = default)
    {
        foreach (var seed in seeds)
        {
            await SeedSkillAsync(seed, ct);
        }
    }

    /// <summary>Inserts a single asset row.</summary>
    public async Task SeedAssetAsync(AssetSeed seed, CancellationToken ct = default)
    {
        using var connection = factory.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO assets (project_id, file_name, url, size_bytes, extension, requires_auth)
            VALUES (@project, @fileName, @url, @size, @extension, @requiresAuth);
            """;
        command.Parameters.AddWithValue("@project", seed.ProjectId);
        command.Parameters.AddWithValue("@fileName", seed.FileName);
        command.Parameters.AddWithValue("@url", seed.Url);
        command.Parameters.AddWithValue("@size", seed.SizeBytes);
        command.Parameters.AddWithValue("@extension", seed.Extension);
        command.Parameters.AddWithValue("@requiresAuth", seed.RequiresAuth ? 1 : 0);
        await command.ExecuteNonQueryAsync(ct);
    }

    /// <summary>Inserts each asset seed in order.</summary>
    public async Task SeedAssetsAsync(IEnumerable<AssetSeed> seeds, CancellationToken ct = default)
    {
        foreach (var seed in seeds)
        {
            await SeedAssetAsync(seed, ct);
        }
    }
}
