using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Sources.Nafezly.Parsing;

/// <summary>
/// Error factory for the <see cref="NafezlyParseException"/> raised by <see cref="NafezlyListingParser"/>
/// and <see cref="NafezlyDetailParser"/> when a nafezly page does not match the expected shape. Per the
/// module <c>ParseErrors.cs</c> convention, no other file may construct <see cref="NafezlyParseException"/>
/// directly.
/// </summary>
internal static class NafezlyParseErrors
{
    private static readonly FailureCode EmptyHtmlCode = FailureCode.From(PlainString.From("NAFEZLY_PARSE_EMPTY_HTML"));
    private static readonly FailureCode MissingTitleCode = FailureCode.From(PlainString.From("NAFEZLY_PARSE_MISSING_TITLE"));
    private static readonly FailureCode NoProjectRowsCode = FailureCode.From(PlainString.From("NAFEZLY_PARSE_NO_PROJECT_ROWS"));

    internal static NafezlyParseException EmptyHtml(NonEmptyString parserName) =>
        new(EmptyHtmlCode, DiagnosticMessage.From(PlainString.From($"{parserName}.Parse received empty HTML.")));

    internal static NafezlyParseException MissingTitle(SiteProjectId projectId) =>
        new(MissingTitleCode, DiagnosticMessage.From(PlainString.From($"NafezlyDetailParser.Parse could not locate a title for project {projectId}.")));

    internal static NafezlyParseException NoProjectRows() =>
        new(NoProjectRowsCode, DiagnosticMessage.From(PlainString.From("NafezlyListingParser.Parse could not locate any project rows (div.project-box).")));
}
