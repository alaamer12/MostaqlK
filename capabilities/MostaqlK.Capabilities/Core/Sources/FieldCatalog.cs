using System.Collections.Frozen;
using MostaqlK.Core.Capabilities;
using MostaqlK.Core.Formatting;
using MostaqlK.Models;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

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
        Func<ProjectDetails, NonEmptyString?>? Resolve,
        PlainBool IsMoney = default,
        PlainBool RequiresExecutorInfo = default,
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
                LabelKey.From(PlainString.From($"field.{FieldKey.ProjectStatus}")),
                static d => d.ProjectStatus?.Primitive),
            [FieldKey.PublishedDate] = new(
                SectionKey.Project,
                LabelKey.From(PlainString.From($"field.{FieldKey.PublishedDate}")),
                static d => FieldValueText.NonEmpty(d.PublishTimeText)),
            [FieldKey.ProjectType] = new(
                SectionKey.Project,
                LabelKey.From(PlainString.From($"field.{FieldKey.ProjectType}")),
                static d => d.ProjectType?.Primitive,
                RequiredCapability: CapabilityCatalog.ColumnProjectType),
            [FieldKey.Budget] = new(
                SectionKey.Project,
                LabelKey.From(PlainString.From($"field.{FieldKey.Budget}")),
                static d => d.Budget?.Primitive,
                IsMoney: PlainBool.True),
            [FieldKey.RenewalPeriod] = new(
                SectionKey.Project,
                LabelKey.From(PlainString.From($"field.{FieldKey.RenewalPeriod}")),
                static d => d.RenewalPeriod?.Primitive,
                RequiredCapability: CapabilityCatalog.ColumnRenewalPeriod),
            [FieldKey.Duration] = new(
                SectionKey.Project,
                LabelKey.From(PlainString.From($"field.{FieldKey.Duration}")),
                static d => FieldValueText.Days(d.DeliveryDays)),
            [FieldKey.ProposalCount] = new(
                SectionKey.Project,
                LabelKey.From(PlainString.From($"field.{FieldKey.ProposalCount}")),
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
                LabelKey.From(PlainString.From($"field.{FieldKey.OwnerName}")),
                static d => FieldValueText.NonEmpty(d.Owner?.Name)),
            [FieldKey.RegistrationDate] = new(
                SectionKey.Owner,
                LabelKey.From(PlainString.From($"field.{FieldKey.RegistrationDate}")),
                static d => d.Owner?.RegisteredAt),
            [FieldKey.HireRate] = new(
                SectionKey.Owner,
                LabelKey.From(PlainString.From($"field.{FieldKey.HireRate}")),
                static d => FieldValueText.Percent(d.Owner?.HiringRatePercent),
                RequiredCapability: CapabilityCatalog.ColumnOwnerHireRate),
            [FieldKey.OpenProjectsCount] = new(
                SectionKey.Owner,
                LabelKey.From(PlainString.From($"field.{FieldKey.OpenProjectsCount}")),
                static d => FieldValueText.Count(d.Owner?.OpenProjectsCount)),
            [FieldKey.InProgressCount] = new(
                SectionKey.Owner,
                LabelKey.From(PlainString.From($"field.{FieldKey.InProgressCount}")),
                static d => FieldValueText.Count(d.Owner?.InProgressProjectsCount)),
            [FieldKey.OngoingConversations] = new(
                SectionKey.Owner,
                LabelKey.From(PlainString.From($"field.{FieldKey.OngoingConversations}")),
                static d => FieldValueText.Count(d.Owner?.OngoingCommunicationsCount)),
            [FieldKey.ExecutorName] = new(
                SectionKey.Executor,
                LabelKey.From(PlainString.From($"field.{FieldKey.ExecutorName.ToString()}")),
                static d => d.ExecutorName?.Primitive,
                RequiresExecutorInfo: PlainBool.True,
                RequiredCapability: CapabilityCatalog.ColumnExecutorName),
        }.ToFrozenDictionary();

    /// <summary>
    /// Creates a standard <see cref="FieldSpec"/> for one of the 18 canonical <see cref="FieldKey"/>
    /// definitions at <paramref name="order"/>, optionally overriding its <see cref="LabelKey"/>.
    /// </summary>
    public static FieldSpec Standard(FieldKey key, NonNegativeInt order, LabelKey? labelKeyOverride = null)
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
