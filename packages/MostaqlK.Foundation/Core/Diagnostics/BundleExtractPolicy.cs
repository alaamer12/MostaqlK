using MostaqlK.Core.Platform;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Diagnostics;

/// <summary>
/// Rules for .NET single-file extraction. The apphost unpacks native assets before
/// managed <c>Main</c> runs, so a portable exe started from Explorer always lands in
/// <c>%TEMP%\.net\...</c> unless the <em>launcher</em> already had
/// <c>DOTNET_BUNDLE_EXTRACT_BASE_DIR</c>. These helpers decide when that happened
/// and whether this process must re-exec itself with the persistent directory.
/// </summary>
public static class BundleExtractPolicy
{
    public static readonly NonEmptyString RelocateArg = NonEmptyString.From(PlainString.From("--bundle-extract-relocated"));
    public static readonly NonEmptyString ExtractBaseEnvVar = NonEmptyString.From(PlainString.From("DOTNET_BUNDLE_EXTRACT_BASE_DIR"));

    public static PlainBool IsVolatileExtractDirectory(PlainString extractDirectory, PlainString tempDirectory)
    {
        if (extractDirectory.IsNullOrWhiteSpace || tempDirectory.IsNullOrWhiteSpace)
        {
            return PlainBool.False;
        }

        var extract = Path.GetFullPath(extractDirectory.Value);
        var temp = Path.GetFullPath(tempDirectory.Value);
        if (!temp.EndsWith(Path.DirectorySeparatorChar) && !temp.EndsWith(Path.AltDirectorySeparatorChar))
        {
            temp += Path.DirectorySeparatorChar;
        }

        if (!extract.StartsWith(temp, StringComparison.OrdinalIgnoreCase))
        {
            return PlainBool.False;
        }

        var relative = extract[temp.Length..];
        return PlainBool.From(
            relative.StartsWith(".net", StringComparison.OrdinalIgnoreCase)
            || relative.StartsWith(Path.Combine(".net"), StringComparison.OrdinalIgnoreCase));
    }

    public static PlainBool ShouldRelaunch(
        PlainString extractDirectory,
        PlainString tempDirectory,
        PlainString persistentExtractBase,
        PlainBool alreadyRelocated)
    {
        if (alreadyRelocated.Value)
        {
            return PlainBool.False;
        }

        if (persistentExtractBase.IsNullOrWhiteSpace)
        {
            return PlainBool.False;
        }

        if (!IsVolatileExtractDirectory(extractDirectory, tempDirectory).Value)
        {
            return PlainBool.False;
        }

        var extract = Path.GetFullPath(extractDirectory.Value);
        var persistent = Path.GetFullPath(persistentExtractBase.Value);
        return PlainBool.From(!extract.StartsWith(persistent, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// True when this process landed in another channel's bundle cache. The single-file apphost
    /// extracts before managed code runs, using the inherited user-scope
    /// <c>DOTNET_BUNDLE_EXTRACT_BASE_DIR</c> that both channels share, so switching channels once
    /// leaves the current launch running out of the other channel's folder. Relaunching with this
    /// channel's persistent directory is the only way to move the process out.
    /// </summary>
    public static PlainBool ShouldRelaunchFromForeignChannelRoot(
        PlainString extractDirectory,
        PlainString persistentExtractBase,
        PlainString localAppDataDirectory,
        PlainBool alreadyRelocated)
    {
        if (alreadyRelocated.Value)
        {
            return PlainBool.False;
        }

        if (extractDirectory.IsNullOrWhiteSpace ||
            persistentExtractBase.IsNullOrWhiteSpace ||
            localAppDataDirectory.IsNullOrWhiteSpace)
        {
            return PlainBool.False;
        }

        var extract = Path.GetFullPath(extractDirectory.Value);
        var persistent = Path.GetFullPath(persistentExtractBase.Value);
        if (extract.StartsWith(persistent, StringComparison.OrdinalIgnoreCase))
        {
            return PlainBool.False;
        }

        var localAppData = Path.GetFullPath(localAppDataDirectory.Value);
        if (!extract.StartsWith(localAppData, StringComparison.OrdinalIgnoreCase))
        {
            return PlainBool.False;
        }

        var relative = extract[localAppData.Length..]
            .TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var firstSegment = relative.Split(
            new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, 2)[0];

        return PlainBool.From(
            firstSegment.StartsWith(ChannelIdentity.BaseAppName, StringComparison.OrdinalIgnoreCase)
            && relative.Contains("bundle-cache", StringComparison.OrdinalIgnoreCase));
    }

    public static PlainBool HasRelocateArg(IReadOnlyList<PlainString> args)
    {
        for (var i = 0; i < args.Count; i++)
        {
            if (args[i].EqualsOrdinalIgnoreCase(RelocateArg))
            {
                return PlainBool.True;
            }
        }

        return PlainBool.False;
    }

    public static PlainString[] ArgsWithoutRelocate(IReadOnlyList<PlainString> args)
    {
        var result = new List<PlainString>(args.Count);
        for (var i = 0; i < args.Count; i++)
        {
            if (!args[i].EqualsOrdinalIgnoreCase(RelocateArg))
            {
                result.Add(args[i]);
            }
        }

        return result.ToArray();
    }
}
