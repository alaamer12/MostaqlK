using System.Text.Json;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Engine.Tests;

/// <summary>
/// Ring-1 golden-vector test: pins <see cref="StickyBucketHash"/> to the shared
/// <c>tests/fixtures/ff-sticky-bucket-vectors.json</c> consumed identically by the
/// TypeScript implementation (<c>apps/web/src/lib/flags/stickyBucketHash.ts</c>).
/// Any formula drift fails here and in the web suite simultaneously.
/// </summary>
public sealed class StickyBucketHashTests
{
    [Fact]
    public void ComputePermille_matches_shared_golden_vectors()
    {
        var vectors = LoadVectors();
        Assert.True(vectors.Count >= 10, "golden vector fixture must carry at least 10 cases");

        foreach (var vector in vectors)
        {
            var flagKey = FeatureFlagKey.From(PlainString.From(vector.FlagKey));
            var subject = BucketSubjectKey.From(PlainString.From(vector.Subject));
            Assert.Equal(vector.Permille, StickyBucketHash.ComputePermille(flagKey, subject).Value);
        }
    }

    [Fact]
    public void IsInRollout_is_monotonic_and_bounded()
    {
        var flagKey = FeatureFlagKey.From(PlainString.From("ops.sources.module.enabled"));
        var subject = BucketSubjectKey.From(PlainString.From("install-0001"));
        var permille = StickyBucketHash.ComputePermille(flagKey, subject).Value;

        Assert.False(StickyBucketHash.IsInRollout(flagKey, subject, NonNegativeInt.From(PlainInt.From(permille))).Value);
        Assert.True(StickyBucketHash.IsInRollout(flagKey, subject, NonNegativeInt.From(PlainInt.From(permille + 1))).Value);
        Assert.True(StickyBucketHash.IsInRollout(flagKey, subject, StickyBucketHash.BucketCount).Value);
        Assert.False(StickyBucketHash.IsInRollout(flagKey, subject, NonNegativeInt.Zero).Value);
    }

    [Fact]
    public void ComputePermille_rejects_uninitialized_brands()
    {
        var flagKey = FeatureFlagKey.From(PlainString.From("ops.sources.module.enabled"));
        var subject = BucketSubjectKey.From(PlainString.From("install-0001"));

        Assert.Throws<ArgumentException>(() => StickyBucketHash.ComputePermille(default, subject));
        Assert.Throws<ArgumentException>(() => StickyBucketHash.ComputePermille(flagKey, default));
    }

    private sealed record VectorFile(string Algorithm, string Material, List<VectorCase> Vectors);

    private sealed record VectorCase(string FlagKey, string Subject, int Permille);

    private static List<VectorCase> LoadVectors()
    {
        var path = Path.Combine(FindRepoRoot(), "tests", "fixtures", "ff-sticky-bucket-vectors.json");
        var json = File.ReadAllText(path);
        var file = JsonSerializer.Deserialize<VectorFile>(json, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        });
        Assert.NotNull(file);
        Assert.Equal("sha256-first8-be-mod-10000", file.Algorithm);
        Assert.Equal("{flagKey}|{subject}", file.Material);
        return file.Vectors;
    }

    private static string FindRepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "MostaqlK.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException($"MostaqlK.slnx not found above {AppContext.BaseDirectory}");
    }
}
