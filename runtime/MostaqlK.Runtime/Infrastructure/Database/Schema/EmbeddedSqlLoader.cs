using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Database.Schema;

/// <summary>
/// Loads SQL migration scripts embedded inside a module's assembly and computes deterministic
/// SHA-256 checksums so SQL files remain the single source of truth without C# string copies.
/// </summary>
public static class EmbeddedSqlLoader
{
    public static NonEmptyString LoadText(Assembly assembly, NonEmptyString resourceSuffix)
    {
        string? match = assembly
            .GetManifestResourceNames()
            .FirstOrDefault(name => name.EndsWith(resourceSuffix.Value, StringComparison.OrdinalIgnoreCase));

        if (match is null)
        {
            throw new InvalidOperationException(
                $"Embedded SQL resource ending with '{resourceSuffix.Value}' was not found in assembly '{assembly.GetName().Name}'.");
        }

        using Stream stream = assembly.GetManifestResourceStream(match)
            ?? throw new InvalidOperationException($"Failed to open embedded SQL stream '{match}'.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return NonEmptyString.From(PlainString.From(reader.ReadToEnd()));
    }

    public static SchemaMigration LoadMigration(
        Assembly assembly,
        PositiveInt version,
        NonEmptyString name,
        NonEmptyString resourceSuffix)
    {
        NonEmptyString sql = LoadText(assembly, resourceSuffix);
        return new SchemaMigration(version, name, sql, ComputeChecksum(sql));
    }

    public static Sha256Hex ComputeChecksum(PlainString sql)
    {
        string normalized = sql.Value.Replace("\r\n", "\n", StringComparison.Ordinal);
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        return Sha256Hex.From(PlainString.From(Convert.ToHexStringLower(hash)));
    }
}
