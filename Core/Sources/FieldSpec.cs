using MostaqlK.Models;

namespace MostaqlK.Core.Sources;

/// <summary>
/// One entry of a source's <see cref="ISourceDescriptor.SchemaMap"/>: which parsed field the
/// UI renders, inside which section, in what order, WHAT IT IS CALLED and HOW ITS VALUE IS READ.
/// Pure data — each source seeds the order its details/card UI assumes today, so schema-driven
/// rendering (v3 UI) reproduces the current layout without a single <c>if (source)</c> branch.
/// (backend-ui-contract §1/§8.1)
/// <para>
/// v4 D57 is why the last three parameters exist. Before them, a new rendered field kind needed
/// <c>FieldSpec</c> data **plus** two edits to shared UI — a <c>FieldLabels</c> entry and a
/// <c>ResolveValue</c> case whose <c>_ =&gt; null</c> silently dropped any key someone forgot to
/// register. The label and the retrieval now travel with the field, so the renderer is a pure
/// walker and a source that invents a section or a field changes only its own module.
/// </para>
/// </summary>
/// <param name="Key">Stable field key (e.g. "budget", "project_status", "owner_name").</param>
/// <param name="Section">Section id the field belongs to (e.g. "summary", "project", "owner").</param>
/// <param name="Order">Render position within the source, lower first.</param>
/// <param name="LabelAr">The row's Arabic label, supplied by the source that owns the field. Null on a structural key (title/description/skills/attachments), which the renderer never walks.</param>
/// <param name="Resolve">Reads the display string for this field off the project, or null when the project carries nothing for it (the row is then omitted, never blank).</param>
/// <param name="IsMoney">Marks a currency figure so the host can isolate it LTR — data, because the shared renderer has no business knowing which key happens to be money.</param>
/// <param name="RequiresExecutorInfo">Skips the row on a source whose capabilities lack executor info. Replaces the renderer's old hardcoded <c>key == "executor_name"</c> branch.</param>
public sealed record FieldSpec(
    string Key,
    string Section,
    int Order,
    string? LabelAr = null,
    Func<ProjectDetails, string?>? Resolve = null,
    bool IsMoney = false,
    bool RequiresExecutorInfo = false);
