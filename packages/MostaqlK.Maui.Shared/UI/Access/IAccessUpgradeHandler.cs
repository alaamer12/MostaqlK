using MostaqlK.Core.Access;
using MostaqlK.Core.Configuration;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.UI.Access;

/// <summary>
/// Host-provided upgrade remediation seam (ADR-0021). <see cref="AccessGateView"/>
/// and <see cref="ClampProvenanceBadge"/> never navigate or bill directly — they
/// hand the typed verdict/clamp outcome to the host, which owns the actual
/// paywall surface: a <c>Plugin.Maui.BottomSheet</c> on mobile, a modal dialog
/// on desktop, a deep link on Telegram.
/// </summary>
public interface IAccessUpgradeHandler
{
    /// <summary>Presents the plan-upgrade flow for a Tier-50 <c>RequiresUpgrade</c> verdict.</summary>
    public Task HandleUpgradeAsync(
        AccessVerdict.AccessRequiresUpgrade verdict,
        CancellationToken cancellationToken = default);

    /// <summary>Presents the quota top-up / plan-upgrade flow for a Tier-60 <c>QuotaExceeded</c> verdict.</summary>
    public Task HandleQuotaAsync(
        AccessVerdict.AccessQuotaExceeded verdict,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Presents the upgrade flow for a plan-layer config clamp
    /// (<see cref="ConfigClampOutcome.ConfigClampedByPlan"/>). Only ever invoked
    /// for plan clamps — safety/surface clamps render neutral badges and never
    /// reach this handler (ADR-0021 paywall rule).
    /// </summary>
    /// <param name="outcome">The plan clamp outcome.</param>
    /// <param name="key">Setting whose effective value was clamped.</param>
    /// <param name="resolution">Full six-layer resolution for context/audit.</param>
    public Task HandleBoundUpgradeAsync(
        ConfigClampOutcome.ConfigClampedByPlan outcome,
        SettingKey key,
        EffectiveNumericResolution resolution,
        CancellationToken cancellationToken = default);
}
