using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Sources.Upwork.Parsing;

/// <summary>
/// Error factory for the <see cref="UpworkParseException"/> raised by the upwork parsers.
/// Per the module <c>ParseErrors.cs</c> convention, no other file may construct
/// <see cref="UpworkParseException"/> directly.
/// </summary>
internal static class UpworkParseErrors
{
    private static readonly FailureCode EmptyHtmlCode = FailureCode.From(PlainString.From("UPWORK_PARSE_EMPTY_HTML"));
    private static readonly FailureCode MissingTitleCode = FailureCode.From(PlainString.From("UPWORK_PARSE_MISSING_TITLE"));
    private static readonly FailureCode NoProjectRowsCode = FailureCode.From(PlainString.From("UPWORK_PARSE_NO_PROJECT_ROWS"));

    internal static UpworkParseException EmptyHtml(NonEmptyString parserName) =>
        new(EmptyHtmlCode, DiagnosticMessage.From(PlainString.From($"{parserName}.Parse received empty HTML.")));

    internal static UpworkParseException MissingTitle(SiteProjectId projectId) =>
        new(MissingTitleCode, DiagnosticMessage.From(PlainString.From($"UpworkDetailParser.Parse could not locate a title for project {projectId}.")));

    internal static UpworkParseException NoProjectRows() =>
        new(NoProjectRowsCode, DiagnosticMessage.From(PlainString.From("UpworkListingParser.Parse could not locate any project rows (a[href*='/jobs/'] with _~id).")));
}
