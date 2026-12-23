using System.Net;

namespace MostaqlK.Core.Environment;

/// <summary>
/// Loopback/hostname rules shared by every surface: detection, URL checks,
/// and hostname alignment so <c>localhost</c> and <c>127.0.0.1</c> never
/// diverge across client navigation and API calls.
/// </summary>
public static class EnvironmentLoopback
{
    private static readonly HashSet<string> LoopbackHostNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "localhost",
        "localhost.localdomain",
        "ip6-localhost",
    };

    /// <summary>True when <paramref name="host"/> is a loopback literal or name.</summary>
    public static bool IsLoopbackHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return false;
        }

        var trimmed = host.Trim().Trim('[', ']');
        if (LoopbackHostNames.Contains(trimmed))
        {
            return true;
        }

        return IPAddress.TryParse(trimmed, out var address)
            && IPAddress.IsLoopback(address);
    }

    /// <summary>True when <paramref name="url"/> parses and its host is loopback.</summary>
    public static bool IsLoopbackUrl(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return false;
        }

        return IsLoopbackHost(uri.Host);
    }

    /// <summary>
    /// Aligns a URL's hostname to the loopback spelling used by the current
    /// surface so <c>localhost:3001</c> never silently becomes
    /// <c>127.0.0.1:5173</c> (or vice versa). Non-loopback URLs pass through.
    /// </summary>
    /// <param name="url">The URL to align.</param>
    /// <param name="prefer">Preferred loopback spelling ("localhost" or an IP literal).</param>
    public static string AlignLoopback(string url, string prefer = "localhost")
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !IsLoopbackHost(uri.Host))
        {
            return url;
        }

        var builder = new UriBuilder(uri) { Host = prefer };
        return builder.Uri.AbsoluteUri.TrimEnd('/');
    }
}
