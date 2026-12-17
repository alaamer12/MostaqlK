using ParserTests;

namespace MostaqlK.Engine.Tests;

/// <summary>
/// Planted-violation contract tests for Wave 3 <c>ParserTests</c> architecture gates: proves each
/// gate passes on the real repository tree and deterministically fails when an unsealed violation
/// is planted in an isolated temporary tree.
/// </summary>
public sealed class ArchitectureGatesContractTests : IDisposable
{
    private readonly List<string> _scratchRoots = [];

    [Fact]
    public void Wave3_gates_pass_on_real_repository()
    {
        string root = FindRepoRoot();

        Assert.Empty(Failures(check => PreprocessorDirectiveGate.Verify(check, root)));
        Assert.Empty(Failures(check => RuntimePlatformCheckGate.Verify(check, root)));
        Assert.Empty(Failures(check => SingleAxisFilenameGate.Verify(check, root)));
        Assert.Empty(Failures(check => NativeSdkWallGate.Verify(check, root)));
        Assert.Empty(Failures(check => VendorImportWallGate.Verify(check, root)));
        Assert.Empty(Failures(check => MarkupWallGate.Verify(check, root)));
    }

    [Fact]
    public void Preprocessor_gate_fails_on_unlisted_platform_ifdef()
    {
        string tempRoot = SeedMinimalSourceTree(260);
        File.WriteAllText(
            Path.Combine(tempRoot, "packages", "MostaqlK.Maui.Shared", "PoisonedIfdef.cs"),
            "#if WINDOWS\ninternal static class PoisonedIfdef { }\n#endif\n");

        List<string> failures = Failures(check => PreprocessorDirectiveGate.Verify(check, tempRoot));
        Assert.Contains(failures, f => f.Contains("PoisonedIfdef.cs", StringComparison.Ordinal));
    }

    [Fact]
    public void Runtime_platform_gate_fails_on_device_info_check()
    {
        string tempRoot = SeedMinimalSourceTree(260);
        File.WriteAllText(
            Path.Combine(tempRoot, "packages", "MostaqlK.Maui.Shared", "PoisonedDeviceInfo.cs"),
            "internal static class PoisonedDeviceInfo { static string P => DeviceInfo.Platform.ToString(); }\n");

        List<string> failures = Failures(check => RuntimePlatformCheckGate.Verify(check, tempRoot));
        Assert.Contains(failures, f => f.Contains("PoisonedDeviceInfo.cs", StringComparison.Ordinal));
    }

    [Fact]
    public void Single_axis_and_native_sdk_gates_fail_on_multi_axis_and_unsealed_winui()
    {
        string tempRoot = SeedMinimalSourceTree(260);
        File.WriteAllText(
            Path.Combine(tempRoot, "packages", "MostaqlK.Maui.Shared", "Leaky.Canary.Windows.cs"),
            "internal static class Leaky { }\n");
        File.WriteAllText(
            Path.Combine(tempRoot, "packages", "MostaqlK.Maui.Shared", "LeakyWinUi.cs"),
            "using Microsoft.UI.Xaml;\ninternal static class LeakyWinUi { }\n");

        List<string> axisFailures = Failures(check => SingleAxisFilenameGate.Verify(check, tempRoot));
        Assert.Contains(axisFailures, f => f.Contains("Leaky.Canary.Windows.cs", StringComparison.Ordinal));

        List<string> sdkFailures = Failures(check => NativeSdkWallGate.Verify(check, tempRoot));
        Assert.Contains(sdkFailures, f => f.Contains("LeakyWinUi.cs", StringComparison.Ordinal));
    }

    [Fact]
    public void Vendor_and_markup_wall_gates_fail_on_unlisted_leaks()
    {
        string tempRoot = SeedMinimalSourceTree(60);
        File.WriteAllText(
            Path.Combine(tempRoot, "runtime", "MostaqlK.Runtime", "UnlistedHtmlLeak.cs"),
            "using HtmlAgilityPack;\ninternal static class UnlistedHtmlLeak { }\n");

        string mvvmFillerDir = Path.Combine(tempRoot, "packages", "MostaqlK.Maui.Shared", "Services");
        Directory.CreateDirectory(mvvmFillerDir);
        for (int i = 0; i < 160; i++)
        {
            File.WriteAllText(Path.Combine(mvvmFillerDir, $"Filler{i}.cs"), $"internal static class Filler{i} {{ }}\n");
        }

        string webFeatures = Path.Combine(tempRoot, "apps", "web", "src", "features", "probe");
        Directory.CreateDirectory(webFeatures);
        for (int i = 0; i < 20; i++)
        {
            File.WriteAllText(Path.Combine(webFeatures, $"f{i}.ts"), "export const ok = true;\n");
        }

        File.WriteAllText(Path.Combine(webFeatures, "leaky.ts"), "import PocketBase from 'pocketbase';\nexport const x = PocketBase;\n");

        string adminDir = Path.Combine(tempRoot, "apps", "admin", "src", "MostaqlK.Admin", "Pages");
        Directory.CreateDirectory(adminDir);
        for (int i = 0; i < 5; i++)
        {
            File.WriteAllText(Path.Combine(adminDir, $"Clean{i}.razor"), "<div>clean</div>\n");
        }

        File.WriteAllText(Path.Combine(adminDir, "LeakyMud.razor"), "<MudText>raw</MudText>\n");

        List<string> vendorFailures = Failures(check => VendorImportWallGate.Verify(check, tempRoot));
        Assert.Contains(vendorFailures, f => f.Contains("UnlistedHtmlLeak.cs", StringComparison.Ordinal));
        Assert.Contains(vendorFailures, f => f.Contains("leaky.ts", StringComparison.Ordinal));

        List<string> markupFailures = Failures(check => MarkupWallGate.Verify(check, tempRoot));
        Assert.Contains(markupFailures, f => f.Contains("LeakyMud.razor", StringComparison.Ordinal));
    }

    private string SeedMinimalSourceTree(int csCount)
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "mostaqlk-archgates-" + Guid.NewGuid().ToString("N"));
        _scratchRoots.Add(tempRoot);

        string sharedDir = Path.Combine(tempRoot, "packages", "MostaqlK.Maui.Shared");
        string runtimeDir = Path.Combine(tempRoot, "runtime", "MostaqlK.Runtime");
        Directory.CreateDirectory(sharedDir);
        Directory.CreateDirectory(runtimeDir);

        for (int i = 0; i < csCount; i++)
        {
            string targetDir = i % 2 == 0 ? sharedDir : runtimeDir;
            File.WriteAllText(Path.Combine(targetDir, $"Seed{i}.cs"), $"internal static class Seed{i} {{ }}\n");
        }

        return tempRoot;
    }

    private static List<string> Failures(Action<Action<string, bool, string?>> verify)
    {
        List<string> failures = [];
        verify((name, passed, detail) =>
        {
            if (!passed)
            {
                failures.Add($"{name} :: {detail}");
            }
        });
        return failures;
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "MostaqlK.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException($"MostaqlK.slnx not found above {AppContext.BaseDirectory}");
    }

    public void Dispose()
    {
        foreach (string root in _scratchRoots)
        {
            try
            {
                if (Directory.Exists(root))
                {
                    Directory.Delete(root, recursive: true);
                }
            }
            catch (IOException)
            {
                // Best-effort cleanup of temp scratch directory.
            }
        }
    }
}
