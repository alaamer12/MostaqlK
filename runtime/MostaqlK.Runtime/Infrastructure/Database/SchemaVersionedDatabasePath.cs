using System.Globalization;
using Microsoft.Data.Sqlite;

namespace MostaqlK.Infrastructure.Database;

/// <summary>
/// Resolves the on-disk path of the application's primary SQLite database using
/// schema-versioned file names (<c>mostaqlk.sv{N}.db</c>).
/// </summary>
/// <remarks>
/// <para>
/// Different builds can carry incompatible schema versions while sharing the same app-data
/// directory. A single <c>mostaqlk.db</c> forced every downgrade/upgrade to quarantine or
/// destroy the other build's data. Versioned names give each schema its own file, so builds
/// can never touch each other's database.
/// </para>
/// <para>
/// Adoption rule: when the expected file is missing, the best compatible existing file is
/// renamed into place - an exact-version legacy <c>mostaqlk.db</c> first, otherwise the
/// highest <c>sv{M}.db</c> with <c>M &lt; expected</c> (the build's migration machinery then
/// upgrades it on open). Files stamped with a HIGHER schema version are never touched - they
/// belong to a newer build and keep their own file.
/// </para>
/// </remarks>
public static class SchemaVersionedDatabasePath
{
    private const string LegacyFileName = "mostaqlk.db";
    private const string VersionedPrefix = "mostaqlk.sv";

    /// <summary>
    /// Returns the path this build should use, adopting (renaming) a compatible existing
    /// database file when the expected one does not exist yet.
    /// </summary>
    public static string Resolve(string dataDirectory, int expectedSchemaVersion)
    {
        var primary = Path.Combine(dataDirectory, $"{VersionedPrefix}{expectedSchemaVersion}.db");
        if (File.Exists(primary))
        {
            return primary;
        }

        var adoptable = FindAdoptable(dataDirectory, expectedSchemaVersion);
        if (adoptable is not null)
        {
            TryMoveWithSidecars(adoptable, primary);
        }

        return primary;
    }

    private static string? FindAdoptable(string dataDirectory, int expectedSchemaVersion)
    {
        if (!Directory.Exists(dataDirectory))
        {
            return null;
        }

        string? exactMatch = null;
        string? bestLower = null;
        var bestLowerVersion = -1;

        foreach (var file in Directory.EnumerateFiles(dataDirectory, "mostaqlk*.db"))
        {
            var name = Path.GetFileName(file);
            int version;
            if (name.StartsWith(VersionedPrefix, StringComparison.Ordinal)
                && name.EndsWith(".db", StringComparison.Ordinal)
                && int.TryParse(name[VersionedPrefix.Length..^3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            {
                version = parsed;
            }
            else if (string.Equals(name, LegacyFileName, StringComparison.Ordinal))
            {
                version = PeekSchemaVersion(file);
                if (version < 0)
                {
                    continue; // unreadable - leave it alone
                }
            }
            else
            {
                continue; // quarantined/incompatible files are never adopted
            }

            if (version == expectedSchemaVersion)
            {
                exactMatch ??= file;
            }
            else if (version > 0 && version < expectedSchemaVersion && version > bestLowerVersion)
            {
                bestLower = file;
                bestLowerVersion = version;
            }
            // version > expectedSchemaVersion: belongs to a newer build - never adopt.
        }

        return exactMatch ?? bestLower;
    }

    /// <summary>
    /// Reads <c>PRAGMA user_version</c> from a candidate file without disturbing the pool.
    /// Returns -1 when the file cannot be read.
    /// </summary>
    private static int PeekSchemaVersion(string dbPath)
    {
        SqliteConnection? connection = null;
        try
        {
            connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = dbPath }.ToString());
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA user_version;";
            return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
        }
        catch
        {
            return -1;
        }
        finally
        {
            if (connection is not null)
            {
                connection.Dispose();
                SqliteConnection.ClearPool(connection);
            }
        }
    }

    private static void TryMoveWithSidecars(string source, string target)
    {
        try
        {
            foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
            {
                var src = source + suffix;
                if (File.Exists(src))
                {
                    File.Move(src, target + suffix, overwrite: false);
                }
            }
        }
        catch
        {
            // Best-effort: if the file is locked, leave it - a fresh database will be created
            // and adoption is retried on the next launch.
        }
    }
}
