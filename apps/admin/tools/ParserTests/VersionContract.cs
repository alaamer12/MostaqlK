using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace ParserTests;

/// <summary>
/// Enforces consistency across the separate <c>DesktopVersion</c> and <c>MobileVersion</c>
/// <c>PropertyGroup</c> tracks in <c>apps/maui/MostaqlK.csproj</c> and their matching
/// development tag headings in <c>apps/maui/CHANGELOG.md</c>.
/// </summary>
internal static class VersionContract
{
    private static readonly string[] Properties =
    [
        "ApplicationDisplayVersion",
        "ApplicationVersion",
        "Version",
        "InformationalVersion",
    ];

    public static void Verify(Action<string, bool, string?> check, string root) // boundary: gate report callback + repo-root path strings
    {
        var projectPath = Path.Combine(root, "apps", "maui", "MostaqlK.csproj");
        var projectXml = File.Exists(projectPath) ? File.ReadAllText(projectPath) : string.Empty;
        var changelog = Read(Path.Combine(root, "apps", "maui", "CHANGELOG.md"));

        XDocument? doc = null;
        if (projectXml.Length > 0)
        {
            doc = XDocument.Parse(projectXml);
        }

        var groups = doc?.Root?.Elements("PropertyGroup").ToList() ?? [];
        var desktopGroup = groups.FirstOrDefault(g => string.Equals(g.Attribute("Label")?.Value, "DesktopVersion", StringComparison.Ordinal));
        var mobileGroup = groups.FirstOrDefault(g => string.Equals(g.Attribute("Label")?.Value, "MobileVersion", StringComparison.Ordinal));

        var desktopDisplay = VerifyTrack(check, desktopGroup, "desktop", "dev", @"^###.*(?<!mobile-)\bdev(\d+)", changelog);
        var mobileDisplay = VerifyTrack(check, mobileGroup, "mobile", "mobile-dev", @"^###.*\bmobile-dev(\d+)", changelog);

        check("version: DesktopVersion and MobileVersion are tracked independently",
            desktopDisplay.Length > 0 && mobileDisplay.Length > 0 && desktopDisplay != mobileDisplay,
            $"desktop={desktopDisplay} mobile={mobileDisplay}");
    }

    private static string VerifyTrack(
        Action<string, bool, string?> check,
        XElement? group,
        string trackName,
        string changelogTagPrefix,
        string changelogPattern,
        string changelog)
    {
        check($"version[{trackName}]: labeled PropertyGroup exists with TFM condition",
            group is not null && !string.IsNullOrWhiteSpace(group.Attribute("Condition")?.Value),
            group is null ? "missing PropertyGroup" : group.Attribute("Condition")?.Value ?? "missing Condition");

        var values = new Dictionary<string, string>();
        foreach (var name in Properties)
        {
            values[name] = group?.Element(name)?.Value.Trim() ?? string.Empty;
        }

        var found = values.Values.Count(static v => !string.IsNullOrEmpty(v));
        check($"version[{trackName}]: all four version properties are present in MostaqlK.csproj",
            found == Properties.Length,
            $"{found} of {Properties.Length}: {string.Join(", ", Properties.Select(p => $"{p}={values[p]}"))}");

        var display = values["ApplicationDisplayVersion"];
        var informational = values["InformationalVersion"];
        check($"version[{trackName}]: InformationalVersion equals ApplicationDisplayVersion",
            informational.Length > 0 && informational == display,
            $"display={display} informational={informational}");

        var baseVersion = values["Version"];
        check($"version[{trackName}]: the base version is the display version's prefix",
            baseVersion.Length > 0 && display.StartsWith(baseVersion + ".", StringComparison.Ordinal),
            $"version={baseVersion} display={display}");

        check($"version[{trackName}]: the base version is clean SemVer",
            Regex.IsMatch(baseVersion, @"^\d+\.\d+\.\d+$"),
            baseVersion);

        check($"version[{trackName}]: ApplicationVersion is a plain positive integer",
            int.TryParse(values["ApplicationVersion"], out var buildCode) && buildCode > 0,
            values["ApplicationVersion"]);

        var tag = Regex.Match(display, @"^(\d+\.\d+\.\d+)\.dev(\d+)$");
        check($"version[{trackName}]: the display version carries MAJOR.MINOR.PATCH.dev{{n}}",
            tag.Success,
            display);

        var documented = 0;
        foreach (Match entry in Regex.Matches(changelog, changelogPattern, RegexOptions.Multiline))
        {
            documented = Math.Max(documented, int.Parse(entry.Groups[1].Value));
        }

        var expectedDev = tag.Success ? int.Parse(tag.Groups[2].Value) : -1;
        check($"version[{trackName}]: apps/maui/CHANGELOG.md documents current {changelogTagPrefix} tag",
            tag.Success && documented == expectedDev,
            $"csproj={changelogTagPrefix}{(tag.Success ? tag.Groups[2].Value : "?")} changelog={changelogTagPrefix}{documented}");

        return display;
    }

    private static string Read(string path) => File.Exists(path) ? File.ReadAllText(path) : string.Empty;
}
