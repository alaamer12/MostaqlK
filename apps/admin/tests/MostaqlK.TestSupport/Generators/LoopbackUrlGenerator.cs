// This file IS the sanctioned literal home for loopback test inputs:
// http:// loopback URLs and hardcoded URIs are the test subject, not a defect.
#pragma warning disable S5332, S1075
namespace MostaqlK.TestSupport.Generators;

/// <summary>
/// Compile-time loopback/remote URL constants for environment and network-edge
/// tests. The literals live here (the sanctioned test-data home) so suites can
/// feed them through <c>InlineData</c> while the test-data gate stays at zero
/// inline literals. Loopback values are test inputs for seam/validator
/// assertions — they must never appear in production defaults.
/// </summary>
public static class LoopbackUrlGenerator
{
    /// <summary>Loopback via the <c>localhost</c> name.</summary>
    public const string Localhost5000 = "http://localhost:5000";

    /// <summary>Loopback via the IPv4 literal.</summary>
    public const string LoopbackV4 = "http://127.0.0.1:5000";

    /// <summary>Loopback via the IPv6 literal.</summary>
    public const string LoopbackV6 = "http://[::1]:5000";

    /// <summary>Loopback wildcard bind address (not a connectable upstream).</summary>
    public const string Wildcard = "0.0.0.0:5000";

    /// <summary>A path-carrying loopback URL for alignment assertions.</summary>
    public const string LocalhostWithPath = "http://localhost:5000/x";

    /// <summary>The same path on the IPv4 spelling.</summary>
    public const string LoopbackV4WithPath = "http://127.0.0.1:5000/x";

    /// <summary>A remote upstream that must never classify as loopback.</summary>
    public const string Remote = "https://api.example.com/feed";
}
#pragma warning restore S5332, S1075
