namespace MostaqlK.Core.Terminology;

/// <summary>
/// Platform-neutral semantic domain concepts that may carry site-specific terminology when
/// a single source is active.
/// </summary>
public enum SemanticTerm
{
    /// <summary>Freelancer / service provider (e.g. مستقل / منفّذ).</summary>
    Performer,

    /// <summary>Primary work opportunity / project listing.</summary>
    WorkItem,

    /// <summary>Packaged / fixed-scope service offering.</summary>
    ServiceItem,

    /// <summary>Proposal / bid / offer submitted on a work item.</summary>
    Offer,

    /// <summary>Client / project owner posting work.</summary>
    Client,

    /// <summary>Project budget or price range.</summary>
    Budget,

    /// <summary>Expected delivery duration.</summary>
    Duration,

    /// <summary>Awarded / hired / completed status label.</summary>
    AwardedStatus,
}
