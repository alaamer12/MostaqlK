using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.FeatureFlags;

/// <summary>
/// Deterministic sticky-bucketing hash shared by every /ff implementation. The
/// same <c>(flagKey, subject)</c> pair must land in the same permille bucket in
/// C#, TypeScript (<c>apps/web/src/lib/flags/stickyBucketHash.ts</c>), and any
/// future provider — the golden vectors in
/// <c>tests/fixtures/ff-sticky-bucket-vectors.json</c> pin the formula.
/// </summary>
public static class StickyBucketHash
{
    /// <summary>Bucket space size — rollout permille compares against 0..9999.</summary>
    public static NonNegativeInt BucketCount { get; } = NonNegativeInt.From(PlainInt.From(10_000));

    /// <summary>
    /// Computes the subject's sticky bucket for <paramref name="flagKey"/> in
    /// <c>0..9999</c>: SHA-256 over the UTF-8 bytes of
    /// <c>"{flagKey}|{subject}"</c>, first 8 bytes read big-endian, modulo
    /// <see cref="BucketCount"/>.
    /// </summary>
    public static NonNegativeInt ComputePermille(FeatureFlagKey flagKey, BucketSubjectKey subject)
    {
        if (flagKey == default)
        {
            throw new ArgumentException("FeatureFlagKey must be initialized.", nameof(flagKey));
        }

        if (subject == default)
        {
            throw new ArgumentException("BucketSubjectKey must be initialized.", nameof(subject));
        }

        var material = string.Create(
            CultureInfo.InvariantCulture,
            $"{flagKey.AsPlain().Value}|{subject.AsPlain().Value}");
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(Encoding.UTF8.GetBytes(material), hash);
        ulong bits = BinaryPrimitives.ReadUInt64BigEndian(hash[..8]);
        return NonNegativeInt.From(PlainInt.From((int)(bits % (ulong)BucketCount.Value)));
    }

    /// <summary>True when the subject's bucket falls inside a <paramref name="permille"/> rollout.</summary>
    public static PlainBool IsInRollout(FeatureFlagKey flagKey, BucketSubjectKey subject, NonNegativeInt permille)
    {
        var bounded = Math.Min(permille.Value, BucketCount.Value);
        return PlainBool.From(ComputePermille(flagKey, subject).Value < bounded);
    }
}
