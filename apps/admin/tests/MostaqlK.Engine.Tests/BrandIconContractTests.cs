using System.IO;
using MostaqlK.Core.Sources;
using MostaqlK.Sources.Mostaql;
using ParserTests;

namespace MostaqlK.Engine.Tests;

/// <summary>
/// Runs the build-time brand contract from the test suite as well, so the guard that used to scan a
/// folder the Engine extraction emptied is now itself under test: the checks pass on the real tree,
/// and they demonstrably FAIL when the tree grows a site literal or moves a folder out from under them.
/// </summary>
public sealed class BrandIconContractTests : IDisposable
{
    [Fact]
    public void Brand_contract_holds_on_the_repository()
    {
        var root = RepoRoot();

        Assert.Empty(Failures(check => BrandIconContract.Verify(check, root)));
        Assert.Empty(Failures(check => BrandIconContract.VerifyNoHardcodedToastImages(check, root)));
    }

    [Fact]
    public void Literal_scan_fails_when_shared_code_names_a_modules_art()
    {
        var root = CopyScannedTree();
        var poisoned = Path.Combine(root, BrandIconContract.NotificationCodeDirs[0]);
        File.WriteAllText(
            Path.Combine(poisoned, "PoisonedBrandArt.cs"),
            $"internal static class PoisonedBrandArt {{ const string Icon = \"{MostaqlSource.Instance.RailIconImageName}\"; }}");

        var failures = Failures(check => BrandIconContract.VerifyNoHardcodedToastImages(check, root));

        Assert.Contains(failures, failure => failure.Contains("names a module's icon as a literal", StringComparison.Ordinal));

        // The offender is named, and the coverage claims still passed: the failure is the literal,
        // not an empty scan.
        Assert.Contains(failures, failure => failure.Contains(MostaqlSource.Instance.RailIconImageName.Value, StringComparison.Ordinal));
        Assert.DoesNotContain(failures, failure => failure.Contains("still covers every folder", StringComparison.Ordinal));
        Assert.DoesNotContain(failures, failure => failure.Contains("reaches the shared engine", StringComparison.Ordinal));
    }

    [Fact]
    public void Literal_scan_fails_when_a_declared_folder_stops_existing()
    {
        // The bug this replaces: the Engine extraction moved the branding code, a
        // .Where(Directory.Exists) swallowed the dead path, and the scan went green on nothing.
        var root = CopyScannedTree(excludeLast: true);

        var failures = Failures(check => BrandIconContract.VerifyNoHardcodedToastImages(check, root));

        Assert.Contains(failures, failure => failure.Contains("still covers every folder it declares", StringComparison.Ordinal));
    }

    private static IEnumerable<string> Failures(Action<Action<string, bool, string?>> verify)
    {
        var failures = new List<string>();
        verify((name, passed, detail) =>
        {
            if (!passed)
            {
                failures.Add($"{name} :: {detail}");
            }
        });

        return failures;
    }

    private static string RepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "apps", "maui", "MostaqlK.csproj")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException($"MostaqlK.csproj not found above {AppContext.BaseDirectory}");
    }

    /// <summary>A scratch repository root holding exactly the folders the scan declares.</summary>
    private string CopyScannedTree(bool excludeLast = false)
    {
        var source = RepoRoot();
        var target = Path.Combine(Path.GetTempPath(), "mostaqlk-brandguard-" + Guid.NewGuid().ToString("N"));
        _scratchRoots.Add(target);

        foreach (var (directory, index) in BrandIconContract.NotificationCodeDirs.Select((value, i) => (value, i)))
        {
            if (excludeLast && index == BrandIconContract.NotificationCodeDirs.Length - 1)
            {
                continue;
            }

            var from = Path.Combine(source, directory);
            var to = Path.Combine(target, directory);
            Directory.CreateDirectory(to);
            foreach (var pattern in BrandIconContract.NotificationCodePatterns)
            {
                foreach (var file in Directory.EnumerateFiles(from, pattern, SearchOption.AllDirectories))
                {
                    var destination = Path.Combine(to, Path.GetRelativePath(from, file));
                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    File.Copy(file, destination);
                }
            }
        }

        return target;
    }

    private readonly List<string> _scratchRoots = [];

    public void Dispose()
    {
        foreach (var root in _scratchRoots)
        {
            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch (IOException)
            {
                // A scratch copy left behind is noise, not a failure of the contract.
            }
        }
    }
}
