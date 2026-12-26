using MostaqlK.Core;
using MostaqlK.Core.Environment;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Runtime.Features.Flags;
using MostaqlK.TestSupport.Fakes;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Engine.Tests;

/// <summary>
/// Ring 3 offline-resilience tests for <see cref="LocalFlagSnapshotCache"/>:
/// fresh snapshots persist atomically and are served on inner failure within
/// TTL + grace; stale-past-grace and corrupt files fail closed to the inner
/// error; corrupt files are preserved byte-for-byte for forensics.
/// </summary>
public sealed class LocalFlagSnapshotCacheTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mostaqlk-ffcache-" + Guid.NewGuid().ToString("N"));

    private FilePathBrand CachePath =>
        FilePathBrand.From(PlainString.From(Path.Combine(_dir, "flags.snapshot.json")));

    private static FlagEvaluationContext Ctx() =>
        new(FeatureSurface.MauiDesktop, ReleaseChannel.Stable, EnvironmentMode.Production);

    private static FlagSnapshot Snapshot(UtcTimestamp fetchedAt, int ttlSeconds = 300) =>
        new(
            new Dictionary<FeatureFlagKey, PlainBool>
            {
                [FeatureFlagKey.From(PlainString.From("test.cache.flag"))] = PlainBool.True,
            },
            PlainString.From("\"etag-1\""),
            fetchedAt,
            PositiveInt.From(PlainInt.From(ttlSeconds)));

    [Fact]
    public async Task FreshSnapshot_PersistedToDisk_AndServedOnInnerFailure()
    {
        var inner = new SwitchableFlagSource { Payload = Snapshot(UtcTimestamp.Now()) };
        var cache = new LocalFlagSnapshotCache(inner, CachePath);

        var fresh = await cache.GetSnapshotAsync(Ctx());
        Assert.True(fresh.IsOk.Value);
        Assert.True(File.Exists(CachePath.Primitive.Value), "fresh snapshot was not persisted");

        inner.Fail = true;
        var cached = await cache.GetSnapshotAsync(Ctx());
        Assert.True(cached.IsOk.Value);
        Assert.Equal(PlainBool.True, cached.Value.Flags[FeatureFlagKey.From(PlainString.From("test.cache.flag"))]);
    }

    [Fact]
    public async Task InnerFailure_StaleWithinGrace_StillServed()
    {
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        var stale = Snapshot(UtcTimestamp.From(UtcInstant.From(clock.GetUtcNow().AddMinutes(-10))), ttlSeconds: 300);
        var inner = new SwitchableFlagSource { Payload = stale, Fail = true };
        var cache = new LocalFlagSnapshotCache(inner, CachePath, clock, staleGrace: TimeSpan.FromHours(1));

        // Persist the stale snapshot via a successful first read, then fail the inner source.
        inner.Fail = false;
        Assert.True((await cache.GetSnapshotAsync(Ctx())).IsOk.Value);
        inner.Payload = stale;
        inner.Fail = true;
        clock.Advance(TimeSpan.FromMinutes(10));

        var result = await cache.GetSnapshotAsync(Ctx());
        Assert.True(result.IsOk.Value, "stale-within-grace snapshot should be served");
    }

    [Fact]
    public async Task InnerFailure_PastGrace_ReturnsInnerError()
    {
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        var ancient = Snapshot(UtcTimestamp.From(UtcInstant.From(clock.GetUtcNow().AddDays(-3))), ttlSeconds: 300);
        var inner = new SwitchableFlagSource { Payload = ancient };
        var cache = new LocalFlagSnapshotCache(inner, CachePath, clock, staleGrace: TimeSpan.FromHours(1));

        Assert.True((await cache.GetSnapshotAsync(Ctx())).IsOk.Value); // persists the ancient snapshot
        inner.Fail = true;
        clock.Advance(TimeSpan.FromDays(3));

        var result = await cache.GetSnapshotAsync(Ctx());
        Assert.False(result.IsOk.Value);
    }

    [Fact]
    public async Task CorruptCacheFile_PreservedForForensics_AndFailsClosed()
    {
        Directory.CreateDirectory(_dir);
        const string corrupt = "{ not json !!!";
        await File.WriteAllTextAsync(CachePath.Primitive.Value, corrupt);

        var inner = new SwitchableFlagSource { Fail = true };
        var cache = new LocalFlagSnapshotCache(inner, CachePath);

        var result = await cache.GetSnapshotAsync(Ctx());
        Assert.False(result.IsOk.Value);
        Assert.Equal(corrupt, await File.ReadAllTextAsync(CachePath.Primitive.Value));
    }

    [Fact]
    public async Task MissingCacheFile_InnerFailure_ReturnsError()
    {
        var inner = new SwitchableFlagSource { Fail = true };
        var cache = new LocalFlagSnapshotCache(inner, CachePath);

        var result = await cache.GetSnapshotAsync(Ctx());
        Assert.False(result.IsOk.Value);
    }

    [ErrorOutcome(ErrorOutcome.Ignored, Label = "best-effort temp directory cleanup in test teardown")]
    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_dir))
            {
                Directory.Delete(_dir, recursive: true);
            }
        }
        catch (IOException)
        {
        }
    }

    /// <summary>Minimal switchable inner source: returns <see cref="Payload"/> or an error.</summary>
    private sealed class SwitchableFlagSource : IFeatureFlagSource
    {
        public FlagSnapshot? Payload { get; set; }
        public bool Fail { get; set; }

        [ErrorOutcome(ErrorOutcome.Handled, Label = "test double scripts an authority-offline error; the cache under test owns the failure path")]
        public ValueTask<Result<FlagSnapshot>> GetSnapshotAsync(
            FlagEvaluationContext context,
            CancellationToken cancellationToken = default)
        {
            if (Fail || Payload is null)
            {
                return ValueTask.FromResult(Result<FlagSnapshot>.Err(
                    FeatureFlagErrors.RemoteFetchFailed(PlainString.From("inner offline"))));
            }

            return ValueTask.FromResult(Result<FlagSnapshot>.Ok(Payload));
        }
    }
}
