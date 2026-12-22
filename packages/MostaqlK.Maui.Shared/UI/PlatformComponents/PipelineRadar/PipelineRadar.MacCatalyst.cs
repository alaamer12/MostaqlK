namespace MostaqlK.UI.PlatformComponents.PipelineRadar;

/// <summary>
/// MacCatalyst half of <see cref="PipelineRadar"/>: no native compositor rotation seam exists, so
/// <see cref="RadarPipelineState.RotationDelegatedToCompositor"/> stays <c>false</c> and the
/// managed ticker spins the head in-canvas.
/// </summary>
public partial class PipelineRadar
{
#pragma warning disable S3400 // Required partial-method implementations; the shared declarations call these seams.
    private partial bool TryStartScannerRotation() => false;
    private partial bool TryStartSweepRotation() => false;
#pragma warning restore S3400

    // No compositor seam: the managed ticker owns rotation, so there is nothing to stop or re-center.
    partial void StopScannerRotation()
    {
        // No-op: rotation is driven by the managed ticker, not a native animator.
    }

    partial void StopSweepRotation()
    {
        // No-op: rotation is driven by the managed ticker, not a native animator.
    }

    partial void UpdateRotationCenters()
    {
        // No-op: rotation pivots are computed in-canvas by the managed ticker.
    }
}
