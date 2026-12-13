using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Models;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.TestSupport.Generators;

/// <summary>
/// Named special states of <see cref="ProjectDetails"/> beyond the happy-path
/// <see cref="ProjectGenerator"/> states — the scenarios enrichment/commit
/// tests actually assert on (failed scrape, contract-violating payloads,
/// bidder/provenance/skill populations). Every state is explicit about which
/// contract clause it exercises; nothing here mirrors production parsing.
/// </summary>
public static class EnrichmentDetailsGenerator
{
    /// <summary>Pre-enrichment payload (same as <see cref="ProjectGenerator.Details"/>).</summary>
    public static ProjectDetails Pending(SourceId? source = null, SiteProjectId? id = null) =>
        ProjectGenerator.Details(source, id);

    /// <summary>Fully contract-satisfying enriched payload (same as <see cref="ProjectGenerator.Enriched"/>).</summary>
    public static ProjectDetails Enriched(SourceId? source = null, SiteProjectId? id = null) =>
        ProjectGenerator.Enriched(source, id);

    /// <summary>
    /// A scrape that failed: <see cref="EnrichmentStatus.Failed"/> with bounded
    /// diagnostic detail stamped — the poison/retry path shape.
    /// </summary>
    public static ProjectDetails Failed(
        string diagnostic,
        SourceId? source = null,
        SiteProjectId? id = null)
    {
        var details = ProjectGenerator.Details(source, id);
        details.EnrichmentStatus = EnrichmentStatus.Failed;
        details.EnrichmentError = DiagnosticMessage.From(PlainString.From(diagnostic));
        details.EnrichmentErrorAt = UtcTimestamp.Now();
        return details;
    }

    /// <summary>Enriched status but missing the budget contract field.</summary>
    public static ProjectDetails EnrichedMissingBudget(SourceId? source = null, SiteProjectId? id = null)
    {
        var details = ProjectGenerator.Enriched(source, id);
        details.Budget = null;
        return details;
    }

    /// <summary>Enriched status but missing the owner contract field.</summary>
    public static ProjectDetails EnrichedMissingOwner(SourceId? source = null, SiteProjectId? id = null)
    {
        var details = ProjectGenerator.Enriched(source, id);
        details.Owner = new Owner();
        return details;
    }

    /// <summary>Enriched payload carrying <paramref name="count"/> resolved-identity bidders.</summary>
    public static ProjectDetails WithBidders(int count, SourceId? source = null, SiteProjectId? id = null)
    {
        var details = ProjectGenerator.Enriched(source, id);
        for (var i = 0; i < count; i++)
        {
            details.Bidders.Add(new ProjectBidder
            {
                Source = details.Source,
                SiteProjectId = details.ProjectId,
                PerformerKey = PerformerKey.From(PlainString.From($"performer-{details.ProjectId.Primitive.Value}-{i}")),
                DisplayName = NonEmptyString.From(PlainString.From($"منافس {i}")),
                BidAmount = NonNegativeDecimal.From(PlainDecimal.From(100m + i)),
                DeliveredDays = DurationDays.From(PlainInt.From(3 + i)),
                State = NonEmptyString.From(PlainString.From("submitted")),
            });
        }

        return details;
    }

    /// <summary>Enriched payload carrying <paramref name="count"/> skills.</summary>
    public static ProjectDetails WithSkills(int count, SourceId? source = null, SiteProjectId? id = null)
    {
        var details = ProjectGenerator.Enriched(source, id);
        for (var i = 0; i < count; i++)
        {
            details.Skills.Add(new ProjectSkill
            {
                Name = SkillName.From(PlainString.From($"skill-{i}")),
            });
        }

        return details;
    }

    /// <summary>
    /// Enriched payload with one <see cref="FieldResolution"/> provenance entry
    /// per supplied field — for drift/provenance assertions.
    /// </summary>
    public static ProjectDetails WithProvenance(
        SourceId? source,
        SiteProjectId? id,
        params (FieldKey Field, PlainString? Value, ExtractionPath Path, double Confidence)[] entries)
    {
        var details = ProjectGenerator.Enriched(source, id);
        foreach (var (field, value, path, confidence) in entries)
        {
            details.FieldProvenance[field] = new FieldResolution(
                value,
                path,
                UnitIntervalDouble.From(PlainDouble.From(confidence)));
        }

        return details;
    }
}
