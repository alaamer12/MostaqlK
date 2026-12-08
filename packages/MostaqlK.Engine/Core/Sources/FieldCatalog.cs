using System.Collections.Frozen;
using MostaqlK.Core.Capabilities;
using MostaqlK.Core.Formatting;
using MostaqlK.Core.Types.Brands;
using MostaqlK.Models;

namespace MostaqlK.Core.Sources;

/// <summary>
/// Single-origin factory for standard <see cref="FieldSpec"/> schema-map entries so source modules
/// declare canonical field order without duplicating section IDs, dictionary keys, value extractors,
/// or capability links.
/// </summary>
public static class FieldCatalog
{
    private sealed record FieldTemplate(
        SectionKey Section,
        LabelKey? LabelKey,
        Func<ProjectDetails, string?>? Resolve,
        bool IsMoney = false,
        bool RequiresExecutorInfo = false,
        CapabilityId? RequiredCapability = null);

    private static readonly FrozenDictionary<FieldKey, FieldTemplate> Templates =
        new Dictionary<FieldKey, FieldTemplate>
        {
            [FieldKey.Title] = new(
                SectionKey.Summary,
                LabelKey: null,
                Resolve: null),
            [FieldKey.Description] = new(
                SectionKey.Summary,
                LabelKey: null,
                Resolve: null),
            [FieldKey.ProjectStatus] = new(
                SectionKey.Project,
                LabelKey.From($"field.{FieldKey.ProjectStatus.Value}"),
                static d => FieldValueText.NonEmpty(d.ProjectStatus)),
            [FieldKey.PublishedDate] = new(
                SectionKey.Project,
                LabelKey.From($"field.{FieldKey.PublishedDate.Value}"),
                static d => FieldValueText.NonEmpty(d.PublishTimeText)),
            [FieldKey.ProjectType] = new(
                SectionKey.Project,
                LabelKey.From($"field.{FieldKey.ProjectType.Value}"),
                static d => FieldValueText.NonEmpty(d.ProjectType),
                RequiredCapability: CapabilityCatalog.ColumnProjectType),
            [FieldKey.Budget] = new(
                SectionKey.Project,
                LabelKey.From($"field.{FieldKey.Budget.Value}"),
                static d => FieldValueText.NonEmpty(d.Budget),
                IsMoney: true),
            [FieldKey.RenewalPeriod] = new(
                SectionKey.Project,
                LabelKey.From($"field.{FieldKey.RenewalPeriod.Value}"),
                static d => FieldValueText.NonEmpty(d.RenewalPeriod),
                RequiredCapability: CapabilityCatalog.ColumnRenewalPeriod),
            [FieldKey.Duration] = new(
                SectionKey.Project,
                LabelKey.From($"field.{FieldKey.Duration.Value}"),
                static d => FieldValueText.Days(d.DeliveryDays)),
            [FieldKey.ProposalCount] = new(
                SectionKey.Project,
                LabelKey.From($"field.{FieldKey.ProposalCount.Value}"),
                static d => FieldValueText.Proposals(d.ProposalCount)),
            [FieldKey.Skills] = new(
                SectionKey.Skills,
                LabelKey: null,
                Resolve: null),
            [FieldKey.Attachments] = new(
                SectionKey.Attachments,
                LabelKey: null,
                Resolve: null,
                RequiredCapability: CapabilityCatalog.Attachments),
            [FieldKey.OwnerName] = new(
                SectionKey.Owner,
                LabelKey.From($"field.{FieldKey.OwnerName.Value}"),
                static d => FieldValueText.NonEmpty(d.Owner?.Name)),
            [FieldKey.RegistrationDate] = new(
                SectionKey.Owner,
                LabelKey.From($"field.{FieldKey.RegistrationDate.Value}"),
                static d => FieldValueText.NonEmpty(d.Owner?.RegisteredAt)),
            [FieldKey.HireRate] = new(
                SectionKey.Owner,
                LabelKey.From($"field.{FieldKey.HireRate.Value}"),
                static d => FieldValueText.Percent(d.Owner?.HiringRatePercent),
                RequiredCapability: CapabilityCatalog.ColumnOwnerHireRate),
            [FieldKey.OpenProjectsCount] = new(
                SectionKey.Owner,
                LabelKey.From($"field.{FieldKey.OpenProjectsCount.Value}"),
                static d => FieldValueText.Count(d.Owner?.OpenProjectsCount)),
            [FieldKey.InProgressCount] = new(
                SectionKey.Owner,
                LabelKey.From($"field.{FieldKey.InProgressCount.Value}"),
                static d => FieldValueText.Count(d.Owner?.InProgressProjectsCount)),
            [FieldKey.OngoingConversations] = new(
                SectionKey.Owner,
                LabelKey.From($"field.{FieldKey.OngoingConversations.Value}"),
                static d => FieldValueText.Count(d.Owner?.OngoingCommunicationsCount)),
            [FieldKey.ExecutorName] = new(
                SectionKey.Executor,
                LabelKey.From($"field.{FieldKey.ExecutorName.Value}"),
                static d => FieldValueText.NonEmpty(d.ExecutorName),
                RequiresExecutorInfo: true,
                RequiredCapability: CapabilityCatalog.ColumnExecutorName),
        }.ToFrozenDictionary();

    /// <summary>
    /// Creates a standard <see cref="FieldSpec"/> for one of the 18 canonical <see cref="FieldKey"/>
    /// definitions at <paramref name="order"/>, optionally overriding its <see cref="LabelKey"/>.
    /// </summary>
    public static FieldSpec Standard(FieldKey key, int order, LabelKey? labelKeyOverride = null)
    {
        if (!Templates.TryGetValue(key, out FieldTemplate? template))
        {
            throw new ArgumentException($"Unknown standard field key '{key}'.", nameof(key));
        }

        LabelKey? resolvedLabelKey = labelKeyOverride ?? template.LabelKey;
        return new FieldSpec(
            key,
            template.Section,
            order,
            labelKey: resolvedLabelKey,
            resolve: template.Resolve,
            isMoney: template.IsMoney,
            requiresExecutorInfo: template.RequiresExecutorInfo,
            requiredCapability: template.RequiredCapability);
    }
}
