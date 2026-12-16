using System.Text.Json;

namespace ParserTests;

/// <summary>
/// Loader for <c>docs/architecture/testing/test-ring-manifest.json</c> — the machine-readable
/// authority for the ring classification documented in
/// <c>docs/architecture/testing/testing-architecture.md</c>. Shared by the ring-architecture gates
/// (G1 <see cref="RingBudgetGate"/>, G3 <see cref="MockFreeCoreGate"/>).
/// </summary>
internal static class RingManifest
{
    /// <summary>Repo-relative path of the manifest, forward slashes.</summary>
    public const string RelativePath = "docs/architecture/testing/test-ring-manifest.json";

    /// <summary>All ring/class values the manifest may assign.</summary>
    public static readonly HashSet<string> Rings = new(StringComparer.Ordinal)
    {
        "R1", "R2", "R3", "R4", "GATES", "TOOL", "SUPPORT",
    };

    /// <summary>Rings that count against per-project budget bands (SUPPORT is tracked but uncounted).</summary>
    public static bool CountsTowardBands(string ring) => ring is not "SUPPORT";

    /// <summary>Deserialized manifest shape.</summary>
    public sealed class Manifest
    {
        public int Version { get; set; }
        public Dictionary<string, string> Files { get; set; } = new(StringComparer.Ordinal);
        public Dictionary<string, Dictionary<string, int[]>> Bands { get; set; } = new(StringComparer.Ordinal);
    }

    /// <summary>
    /// Loads and validates the manifest. Fails loudly: a missing or malformed
    /// manifest is a gate failure, never a silent pass.
    /// </summary>
    public static bool TryLoad(string root, out Manifest? manifest, out string error)
    {
        manifest = null;
        error = string.Empty;

        string path = Path.Combine(root, RelativePath.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(path))
        {
            error = $"manifest missing at {RelativePath}";
            return false;
        }

        Manifest? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<Manifest>(
                File.ReadAllText(path),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch (Exception ex)
        {
            error = $"manifest malformed: {ex.Message}";
            return false;
        }

        if (parsed is null || parsed.Version != 1 || parsed.Files.Count == 0)
        {
            error = "manifest malformed: expected version 1 with a non-empty files map";
            return false;
        }

        foreach ((string file, string ring) in parsed.Files)
        {
            if (!Rings.Contains(ring))
            {
                error = $"manifest malformed: {file} has unknown ring '{ring}'";
                return false;
            }
        }

        foreach ((string project, Dictionary<string, int[]> projectBands) in parsed.Bands)
        {
            foreach ((string ring, int[] band) in projectBands)
            {
                if (!Rings.Contains(ring) || band.Length != 2 || band[0] > band[1] || band[0] < 0)
                {
                    error = $"manifest malformed: band {project}/{ring} = [{string.Join(",", band)}]";
                    return false;
                }
            }
        }

        manifest = parsed;
        return true;
    }

    /// <summary>All manifest-classified files assigned to a ring, as repo-relative paths.</summary>
    public static IEnumerable<string> FilesInRing(Manifest manifest, string ring) =>
        manifest.Files.Where(pair => pair.Value == ring).Select(pair => pair.Key);
}
