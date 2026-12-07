using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace MostaqlK.Infrastructure.Database.Schema;

/// <summary>
/// Loads SQL migration scripts embedded inside a module's assembly and computes deterministic
/// SHA-256 checksums so SQL files remain the single source of truth without C# string copies.
/// </summary>
public static class EmbeddedSqlLoader
{
    public static string LoadText(Assembly assembly, string resourceSuffix)
    {
        if (string.IsNullOrWhiteSpace(resourceSuffix))
        {
            throw new ArgumentException("Resource suffix must not be blank.", nameof(resourceSuffix));
        }

        string? match = assembly
            .GetManifestResourceNames()
            .FirstOrDefault(name => name.EndsWith(resourceSuffix, StringComparison.OrdinalIgnoreCase));

        if (match is null)
        {
            throw new InvalidOperationException(
                $"Embedded SQL resource ending with '{resourceSuffix}' was not found in assembly '{assembly.GetName().Name}'.");
        }

        using Stream stream = assembly.GetManifestResourceStream(match)
            ?? throw new InvalidOperationException($"Failed to open embedded SQL stream '{match}'.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    public static SchemaMigration LoadMigration(
        Assembly assembly,
        int version,
        string name,
        string resourceSuffix)
    {
        string sql = LoadText(assembly, resourceSuffix);
        return new SchemaMigration(version, name, sql, ComputeChecksum(sql));
    }

    public static string ComputeChecksum(string sql)
    {
        string normalized = sql.Replace("\r\n", "\n", StringComparison.Ordinal);
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        return Convert.ToHexStringLower(hash);
    }
}
