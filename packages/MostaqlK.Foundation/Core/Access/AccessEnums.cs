using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Access;

/// <summary>How a denial should be presented to the user.</summary>
public enum UpgradePresentationMode
{
    /// <summary>Subtle badge; feature visible but marked as plan-gated.</summary>
    LockedBadge = 0,

    /// <summary>Feature renders interactively but actions route to upgrade.</summary>
    InteractivePreview = 1,

    /// <summary>Feature area blurred with upgrade CTA overlay.</summary>
    BlurredOverlay = 2,

    /// <summary>Hard navigation to the upgrade/paywall surface.</summary>
    HardRedirect = 3,
}

/// <summary>Remediation intent attached to a denial verdict.</summary>
public enum RemediationAction
{
    /// <summary>No user action can lift this denial (Hidden/Allowed/Degraded).</summary>
    None = 0,

    /// <summary>Route to plan upgrade flow (<c>UpgradeActionKey</c>).</summary>
    TriggerUpgrade = 1,

    /// <summary>Route to quota top-up / plan upgrade for an exhausted metric.</summary>
    ShowQuotaUpgrade = 2,

    /// <summary>Suggest alternative sources that structurally support the feature.</summary>
    SuggestSources = 3,

    /// <summary>Contact an administrator/policy owner.</summary>
    ContactAdmin = 4,

    /// <summary>Verify/repair the account session or identity.</summary>
    VerifyAccount = 5,
}
