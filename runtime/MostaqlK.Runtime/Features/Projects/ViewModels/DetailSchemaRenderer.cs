using MostaqlK.Core.Conventions;
using MostaqlK.Core.Formatting;
using MostaqlK.Core.Languages;
using MostaqlK.Core.Sources;
using MostaqlK.Models;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Features.Projects.ViewModels;

/// <summary>
/// One schema-driven meta row of the details page: a label/value pair the
/// <see cref="ISourceDescriptor.SchemaMap"/> says to render, inside a named section, at a given
/// order, plus the <see cref="IsMoney"/> flag that tells the host to isolate a Latin-currency
/// figure in <c>FlowDirection=LeftToRight</c> (backend-ui-contract §7).
/// </summary>
/// <param name="Key">The SchemaMap field key this row was built from.</param>
/// <param name="Section">The SchemaMap section id the row belongs to (grouping key).</param>
/// <param name="Order">The SchemaMap render order (within the source, ascending).</param>
/// <param name="LabelAr">Arabic field label, taken from the field table (never a source literal).</param>
/// <param name="Value">The resolved display value. A row is only emitted when this is non-empty.</param>
/// <param name="IsMoney">True when <paramref name="Value"/> is a currency figure needing LTR isolation.</param>
public sealed record DetailMetaRow(
    FieldKey Key,
    SectionKey Section,
    NonNegativeInt Order,
    NonEmptyString LabelAr,
    NonEmptyString Value,
    PlainBool IsMoney);

/// <summary>
/// A group of <see cref="DetailMetaRow"/>s sharing one <see cref="ISourceDescriptor.SchemaMap"/>
/// <see cref="Section"/>, titled for the host. The details view-model builds these from the renderer's
/// flat, order-sorted rows (grouped by section, within-group order preserved); a source that has no
/// row for a section produces no group, so its header is never rendered empty.
/// </summary>
/// <param name="Section">The SchemaMap section id (grouping key).</param>
/// <param name="HeaderAr">Arabic section header, from <see cref="DetailSchemaRenderer.SectionTitleAr"/>.</param>
/// <param name="Rows">The section's rows in ascending <see cref="DetailMetaRow.Order"/>.</param>
public sealed record DetailSectionGroup(
    SectionKey Section,
    NonEmptyString HeaderAr,
    IReadOnlyList<DetailMetaRow> Rows);

/// <summary>
/// One big-value/tiny-label mini of the details page DECISION STRIP (the "2-second go/no-go scan",
/// backend-ui-contract §7 / multi-source-requirements §6). The strip is the fixed approved fact set —
/// الميزانية · مدة التسليم · العروض المقدمة · الحالة · نُشر — rendered from the loaded project's own
/// values; a fact is only emitted when its underlying value is present (absent ⇒ omitted, never a "—"
/// placeholder), so each source naturally shows the subset it carries with no per-source branch.
/// </summary>
/// <param name="Key">Stable key identifying the fact (for the accent/money styling switch).</param>
/// <param name="LabelAr">The approved tiny caption (mockup wording, e.g. "مدة التسليم").</param>
/// <param name="Value">The formatted display value.</param>
/// <param name="IsMoney">True when the value is a Latin-currency figure needing LTR isolation.</param>
/// <param name="IsAccent">True when the value paints in the positive/state (green) ink rather than plain ink.</param>
public sealed record DecisionFact(
    FieldKey Key,
    NonEmptyString LabelAr,
    NonEmptyString Value,
    PlainBool IsMoney,
    PlainBool IsAccent,
    NonNegativeInt Column = default);

/// <summary>
/// Turns a source's <see cref="ISourceDescriptor.SchemaMap"/> + a <see cref="ProjectDetails"/> into
/// the ordered, section-grouped meta rows the details page renders — the schema/capability-driven
/// composition behind backend-ui-contract §1 (SchemaMap UI-read), §7 (executor block + money
/// direction), replacing the old hand-authored field order.
/// <para>
/// Three rules, all data-driven (no <c>if (source == X)</c> anywhere):
/// 1. Which fields appear, in which section, in what order = the descriptor's <c>SchemaMap</c>.
/// 2. A field whose value is null/empty is OMITTED entirely (never a "—" placeholder row) — that
///    is what "capability truth" means for the nullable extras (attachments/supervised/owner stats).
/// 3. The executor row is additionally gated on <see cref="SourceCapabilities.HasExecutorInfo"/>:
///    absent capability = the row is never emitted, even if a value somehow existed.
/// </para>
/// <para>
/// Structural keys (title/description/skills/attachments) are NOT meta rows — the host renders those
/// sections specially; the presence of <c>skills</c>/<c>attachments</c> in the map is handled by the
/// view-model's own <see cref="ProjectDetailsViewModel"/> collections (empty ⇒ section not shown).
/// </para>
/// </summary>
public static class DetailSchemaRenderer
{
    /// <summary>Keys the host renders as whole sections rather than as label/value rows.</summary>
    private static readonly HashSet<FieldKey> StructuralKeys =
    [
        FieldKey.Title,
        FieldKey.Description,
        FieldKey.Skills,
        FieldKey.Attachments,
    ];

    /// <summary>
    /// Optional fault reporter for a field the source declared but gave no label or no retrieval for.
    /// The app wires this to <c>InteractionLogger.Failure</c>; tests leave it null. It exists because
    /// the silent <c>_ =&gt; null</c> default this class used to carry is precisely how "a section that
    /// should have rendered" becomes invisible (D57).
    /// </summary>
    public static Action<DiagnosticMessage, Exception?>? FaultSink { get; set; }

    /// <summary>
    /// Localized header for a SchemaMap <c>Section</c> id in <paramref name="language"/> using
    /// <paramref name="dictionary"/> (defaulting to <see cref="LanguageDictionaryService.Default"/>).
    /// Unknown sections fall back to the raw id so a future source's new section never renders blank.
    /// </summary>
    public static PlainString SectionTitle(
        PlainString section,
        LanguageTag language,
        LanguageDictionaryService? dictionary = null)
    {
        if (Presence.IsBlank(section).Value || !SectionKey.TryFrom(section, out SectionKey sectionKey))
        {
            return section;
        }

        LanguageDictionaryService service = dictionary ?? LanguageDictionaryService.Default;
        LabelKey labelKey = LabelKey.From(PlainString.From($"section.{sectionKey.ToString()}"));
        PlainString resolved = service.ResolveLabel(labelKey, language);
        return string.Equals(resolved.Value, labelKey.ToString(), StringComparison.Ordinal)
            ? section
            : resolved;
    }

    /// <summary>
    /// Arabic header for a SchemaMap <c>Section</c> id, used by the host to title a group. Unknown
    /// sections fall back to the raw id so a future source's new section never renders blank.
    /// </summary>
    public static PlainString SectionTitleAr(PlainString section) =>
        SectionTitle(section, LanguageTag.Arabic);

    /// <summary>
    /// True when the currency suffix is a Latin/other non-Arabic symbol (nafezly "$") that reads
    /// mangled inside an RTL paragraph and so needs a <c>LeftToRight</c> isolation; Arabic suffixes
    /// ("ر.س") and an empty suffix render fine in the page's RTL flow. Pure function of descriptor
    /// data — no source id consulted (the §7 "descriptor-driven, not a site literal" rule).
    /// </summary>
    public static PlainBool MoneyNeedsLtr(PlainString currencySuffix) =>
        PlainBool.From(
            !string.IsNullOrEmpty(currencySuffix.Value)
            && !currencySuffix.Value.Any(c => c is >= '٠' and <= 'ي' or >= '\u0600' and <= '\u06FF'));

    /// <summary>
    /// Builds the ordered meta rows for one project against its source descriptor. Rows are returned
    /// in ascending <see cref="FieldSpec.Order"/>; the caller groups them by <see cref="DetailMetaRow.Section"/>
    /// for the section headers while keeping that within-group order.
    /// </summary>
    public static IReadOnlyList<DetailMetaRow> Render(ISourceDescriptor descriptor, ProjectDetails details)
    {
        var rows = new List<DetailMetaRow>();

        // Order defensively: the descriptor already seeds ascending order, but the render contract
        // ("order within a section by Order") must not depend on the seed's array order alone.
        foreach (var spec in descriptor.SchemaMap.OrderBy(s => s.Order))
        {
            if (StructuralKeys.Contains(spec.TypedKey))
            {
                continue;
            }

            // §7 executor gate, now data: the field says which capability it needs instead of the
            // shared renderer naming a key.
            if (spec.RequiresExecutorInfo.Value && !descriptor.Capabilities.HasExecutorInfo.Value)
            {
                continue;
            }

            // /fc gate: a field that declares RequiredCapability renders only when the source's
            // manifest resolves it (exact or inherited) to a supported availability. Undeclared
            // resolves fail-closed to Unsupported — the row is omitted, never blank.
            if (spec.RequiredCapability is { } requiredCapability
                && !descriptor.CapabilityManifest.Resolve(requiredCapability).IsSupported.Value)
            {
                continue;
            }

            if (spec.LabelAr is not { } labelAr || spec.Resolve is null)
            {
                // A declared field with no label or no retrieval is a bug in the source's own map, and
                // it used to become an invisible missing row. Say it loudly where it can be seen.
                var reason = $"SchemaMap field '{spec.Key}' on source '{descriptor.Id}' has no {(spec.LabelAr is null ? "LabelAr" : "Resolve")}";
#if DEBUG
                throw new InvalidOperationException(reason);
#else
                FaultSink?.Invoke(DiagnosticMessage.From(PlainString.From(reason)), null);
                continue;
#endif
            }

            NonEmptyString? value;
            try
            {
                value = spec.Resolve(details);
            }
            catch (Exception ex)
            {
                // A module-side resolver is still module code: one bad field must not tear down the
                // whole details page. Report it, drop the row, keep the rest.
                FaultSink?.Invoke(DiagnosticMessage.From(PlainString.From($"SchemaMap field '{spec.Key}' resolver failed")), ex);
                continue;
            }

            if (value is not { } resolvedValue)
            {
                // Absent/null field ⇒ row omitted entirely, never an empty label (rule 2).
                continue;
            }

            rows.Add(new DetailMetaRow(
                spec.TypedKey,
                spec.TypedSection,
                spec.Order,
                labelAr,
                resolvedValue,
                PlainBool.From(spec.IsMoney.Value && MoneyNeedsLtr(descriptor.CurrencySuffix).Value)));
        }

        return rows;
    }
}
