using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Sources.Mostaql.Parsing;

/// <summary>
/// Error factory for the <see cref="ParseException"/> raised by <see cref="ListingParser"/> and
/// <see cref="DetailParser"/> when the Mostaql page structure does not match the expected shape.
/// Per the module `Errors.cs` convention, no other file may construct <see cref="ParseException"/>
/// directly.
/// </summary>
internal static class ParseErrors
{
    internal static ParseException EmptyHtml(NonEmptyString parserName) =>
        new(DiagnosticMessage.From(PlainString.From($"{parserName.Value}.Parse received empty HTML.")));

    internal static ParseException MissingTitle(SiteProjectId projectId) =>
        new(DiagnosticMessage.From(PlainString.From($"DetailParser.Parse could not locate a title (h1) for project {projectId.Primitive.Value}.")));

    internal static ParseException NoProjectRows() =>
        new(DiagnosticMessage.From(PlainString.From("ListingParser.Parse could not locate any project rows (tr.project-row or div.project-card).")));
}
