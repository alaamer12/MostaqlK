using System.Diagnostics;
using System.Runtime.Versioning;
using MostaqlK.Types.Brands;

namespace MostaqlK.Services;

public static partial class FileRevealService
{
    static partial void TryCreateWindows(ref IFileRevealService? service) =>
        service = new WindowsFileRevealService();
}

/// <summary>
/// Windows implementation: opens Explorer with the file selected via <c>explorer.exe /select</c>.
/// Behavior is byte-identical to the former inline call in <c>AttachmentItemViewModel.RevealAsync</c>.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsFileRevealService : IFileRevealService
{
    public Task RevealAsync(FilePathBrand localPath)
    {
        _ = Process.Start(Path.Combine(Environment.SystemDirectory, "explorer.exe"), $"/select,\"{localPath.Primitive.Value}\"");
        return Task.CompletedTask;
    }
}
