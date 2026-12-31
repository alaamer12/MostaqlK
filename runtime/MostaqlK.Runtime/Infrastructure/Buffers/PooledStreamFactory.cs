using Microsoft.IO;

namespace MostaqlK.Infrastructure.Buffers;

/// <summary>
/// Sole sealed seam over <see cref="RecyclableMemoryStreamManager"/> (<c>FLW-W07</c>).
/// Tuned for a 512 MB swapless container and Mobile devices to eliminate Large Object Heap
/// (LOH) fragmentation across HTTP, CFFI, and Platform API body buffering hot paths.
/// Callers receive <see cref="MemoryStream"/> so <c>Microsoft.IO</c> never leaks outside this file.
/// </summary>
public static class PooledStreamFactory
{
    private const int BlockSizeBytes = 16 * 1024;
    private const int LargeBufferMultipleBytes = 64 * 1024;
    private const int MaximumBufferSizeBytes = 8 * 1024 * 1024;
    private const long MaximumSmallPoolFreeBytes = 4L * 1024 * 1024;
    private const long MaximumLargePoolFreeBytes = 16L * 1024 * 1024;

    private static readonly RecyclableMemoryStreamManager Manager = new(new RecyclableMemoryStreamManager.Options
    {
        BlockSize = BlockSizeBytes,
        LargeBufferMultiple = LargeBufferMultipleBytes,
        MaximumBufferSize = MaximumBufferSizeBytes,
        MaximumSmallPoolFreeBytes = MaximumSmallPoolFreeBytes,
        MaximumLargePoolFreeBytes = MaximumLargePoolFreeBytes,
        UseExponentialLargeBuffer = true,
        AggressiveBufferReturn = true,
    });

    /// <summary>Rents an empty pooled <see cref="MemoryStream"/> tagged for diagnostics.</summary>
    public static MemoryStream GetStream(string? tag = null) =>
        tag is null ? Manager.GetStream() : Manager.GetStream(tag);

    /// <summary>Rents a pooled <see cref="MemoryStream"/> pre-populated with <paramref name="buffer"/>.</summary>
    public static MemoryStream GetStream(ReadOnlySpan<byte> buffer, string? tag = null) =>
        tag is null ? Manager.GetStream(buffer) : Manager.GetStream(tag, buffer);
}
