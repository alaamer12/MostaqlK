using MostaqlK.Core.Platform;
using MostaqlK.Types.Brands;

namespace MostaqlK.Services;

/// <summary>
/// Static accessor for the platform's <see cref="IFileRevealService"/> implementation.
/// Every platform has a shape (Explorer select / open containing folder), so this is resolved
/// via <see cref="PlatformCapability{T}.Resolve"/> rather than <c>WindowsOnly</c>.
/// </summary>
public static partial class FileRevealService
{
    private static readonly Lazy<IFileRevealService> Instance = new(Create);

    /// <summary>The process-wide file-reveal implementation for the current platform.</summary>
    public static IFileRevealService Current => Instance.Value;

#pragma warning disable S3251 // Deliberate no-op on non-Windows platforms; Platforms/Windows/FileRevealService.Windows.cs supplies the Windows factory.
    static partial void TryCreateWindows(ref IFileRevealService? service);
#pragma warning restore S3251

    private static IFileRevealService Create() =>
        PlatformCapability<IFileRevealService>.Resolve(
            windows: static () =>
            {
                IFileRevealService? service = null;
                TryCreateWindows(ref service);
                return service ?? new DefaultFileRevealService();
            },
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
