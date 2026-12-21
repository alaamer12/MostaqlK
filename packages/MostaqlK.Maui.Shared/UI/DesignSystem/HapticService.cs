namespace MostaqlK.UI.DesignSystem;

/// <summary>
/// Platform-neutral implementation of <see cref="IHapticService"/>. Per-OS tactile calls live in
/// <c>HapticService.Android.cs</c> and <c>HapticService.iOS.cs</c>; desktop targets (Windows,
/// MacCatalyst) silently no-op through the omitted partial hooks.
/// </summary>
public sealed partial class HapticService : IHapticService
{
    public void Selection() => PerformSelection();

    public void ImpactLight() => PerformImpactLight();

    public void ImpactMedium() => PerformImpactMedium();

    public void NotifySuccess() => PerformNotifySuccess();

    public void NotifyWarning() => PerformNotifyWarning();

#pragma warning disable S3251 // Deliberate no-ops on platforms without mobile haptic engines.
    partial void PerformSelection();
    partial void PerformImpactLight();
    partial void PerformImpactMedium();
    partial void PerformNotifySuccess();
    partial void PerformNotifyWarning();
#pragma warning restore S3251
}
