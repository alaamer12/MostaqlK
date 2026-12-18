using MostaqlK.Core.Platform;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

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
/// Cross-platform fallback for Android/iOS/MacCatalyst: there is no "reveal in folder" on mobile,
/// and a raw <c>file://</c> URI is rejected by Android API 24+ (<c>FileUriExposedException</c>) and
/// meaningless on iOS. The honest equivalent is handing the file itself to the OS via
/// <see cref="Launcher"/>'s <c>OpenFileRequest</c> (MAUI issues a provider-backed content URI), so the
/// user lands in the file's viewer/share target. Missing files and platforms with no handler degrade
/// to a logged no-op — never an unhandled exception.
/// </summary>
internal sealed class DefaultFileRevealService : IFileRevealService
{
    public async Task RevealAsync(FilePathBrand localPath)
    {
        var path = localPath.Primitive.Value;
        if (!File.Exists(path))
        {
            return;
        }

        try
        {
            await Launcher.Default.OpenAsync(new OpenFileRequest
            {
                File = new Microsoft.Maui.Storage.ReadOnlyFile(path)
            });
        }
        catch (Exception ex)
        {
            InteractionLogger.Mark(PlainString.From("FileRevealService.OpenFailed"), PlainString.From("E"), new { Path = path, Error = ex.Message });
        }
    }
}
