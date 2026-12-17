namespace MostaqlK.UI.PlatformComponents.PipelineRadar;

/// <summary>
/// MacCatalyst half of <see cref="PipelineRadar"/>: no native compositor rotation seam exists, so
/// <see cref="RadarPipelineState.RotationDelegatedToCompositor"/> stays <c>false</c> and the
/// managed ticker spins the head in-canvas.
/// </summary>
public partial class PipelineRadar
{
    private partial bool TryStartScannerRotation() => false;
    private partial bool TryStartSweepRotation() => false;
}
