using MostaqlK.Core.Platform;
using MostaqlK.Types.Brands;

namespace MostaqlK.Services;

/// <summary>
/// Static accessor for the platform's <see cref="IFileRevealService"/> implementation.
/// Every platform has a shape (Explorer select / open containing folder), so this is resolved
/// via <see cref="PlatformCapability{T}.Resolve"/> rather than <c>WindowsOnly</c>.
/// </summary>
public static class FileRevealService
{
    private static readonly Lazy<IFileRevealService> Instance = new(Create);

    /// <summary>The process-wide file-reveal implementation for the current platform.</summary>
    public static IFileRevealService Current => Instance.Value;

    private static IFileRevealService Create() =>
        PlatformCapability<IFileRevealService>.Resolve(
#if WINDOWS
            windows: static () => new WindowsFileRevealService(),
#else
            windows: null,
#endif
            android: static () => new DefaultFileRevealService(),
            ios: static () => new DefaultFileRevealService(),
            macCatalyst: static () => new DefaultFileRevealService())
        ?? new DefaultFileRevealService();
}

/// <summary>
/// Cross-platform fallback: opens the containing folder via MAUI's <see cref="Launcher"/>.
/// Used on non-Windows targets (and as a last-resort default).
/// </summary>
internal sealed class DefaultFileRevealService : IFileRevealService
{
    public async Task RevealAsync(FilePathBrand localPath)
    {
        var folder = Path.GetDirectoryName(localPath.Primitive.Value);
        if (!string.IsNullOrEmpty(folder))
        {
            await Launcher.Default.OpenAsync($"file://{folder}");
        }
    }
}

/// <summary>
/// Windows implementation: opens Explorer with the file selected via <c>explorer.exe /select</c>.
/// Behavior is byte-identical to the former inline call in <c>AttachmentItemViewModel.RevealAsync</c>.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
internal sealed class WindowsFileRevealService : IFileRevealService
{
    public Task RevealAsync(FilePathBrand localPath)
    {
        _ = System.Diagnostics.Process.Start(System.IO.Path.Combine(Environment.SystemDirectory, "explorer.exe"), $"/select,\"{localPath.Primitive.Value}\"");
        return Task.CompletedTask;
    }
}
