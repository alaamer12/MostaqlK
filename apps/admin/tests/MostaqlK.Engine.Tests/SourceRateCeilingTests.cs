using MostaqlK.Core.Sources;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Sources.Nafezly;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Engine.Tests;

/// <summary>
/// A source's requests-per-minute ceiling is module data, so no operator setting can drive a site past
/// what that site's own module documents as safe. Mostaql declares an explicit 60 RPM ceiling
/// (ADR-0021 bounds work replaced the former unbounded <c>int.MaxValue</c> declaration).
/// </summary>
public sealed class SourceRateCeilingTests
{
    // The ceiling is a default interface member, so it is read through the contract, exactly as every
    // consumer in shared code reads it.
    private static readonly ISourceDescriptor Mostaql = MostaqlSource.Instance;
    private static readonly ISourceDescriptor Nafezly = NafezlySource.Instance;

    [Fact]
    public void Mostaql_ceiling_is_the_explicit_60rpm_module_declaration()
    {
        Assert.Equal(60, Mostaql.MaxRequestsPerMinute.Primitive.Value);
        Assert.Equal(28, Mostaql.ClampRequestsPerMinute(RateLimitRpm.From(PlainInt.From(28))).Primitive.Value);
        Assert.Equal(60, Mostaql.ClampRequestsPerMinute(RateLimitRpm.From(PlainInt.From(120))).Primitive.Value);
        Assert.Equal(2, Mostaql.ClampRequestsPerMinute(RateLimitRpm.From(PlainInt.From(2))).Primitive.Value);
    }

    [Fact]
    public void Nafezly_ceiling_matches_the_rate_its_module_documents_as_safe()
    {
        Assert.Equal(6, Nafezly.MaxRequestsPerMinute.Primitive.Value);
        Assert.Equal(6, Nafezly.DefaultRequestsPerMinute.Primitive.Value);
        Assert.Equal(6, Nafezly.ClampRequestsPerMinute(RateLimitRpm.From(PlainInt.From(28))).Primitive.Value);
    }

    [Fact]
    public void A_setting_at_or_below_the_ceiling_is_never_raised_by_the_clamp()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => RateLimitRpm.From(PlainInt.From(0)));
        Assert.Throws<ArgumentOutOfRangeException>(() => RateLimitRpm.From(PlainInt.From(-5)));
        Assert.Equal(1, Nafezly.ClampRequestsPerMinute(RateLimitRpm.From(PlainInt.From(1))).Primitive.Value);
        Assert.Equal(4, Nafezly.ClampRequestsPerMinute(RateLimitRpm.From(PlainInt.From(4))).Primitive.Value);
    }
}
