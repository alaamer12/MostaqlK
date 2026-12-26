using System.Text.RegularExpressions;

namespace MostaqlK.Sources.Upwork.Parsing;

/// <summary>
/// The money/count/time/percent regexes both upwork parsers read from tile and detail-page text.
/// Single owner per pattern (bugfree): the listing card and the job-details block phrase the
/// same facts in the same English UI, so one definition keeps the two parsers from drifting.
/// All patterns carry a match timeout — scraped text is untrusted input — and named or
/// non-capturing groups only (MA0023).
/// </summary>
internal static class UpworkTextPatterns
{
    /// <summary><c>$15.00 - $35.00/hr</c>, <c>$15 - $35</c>, or a bare <c>$500</c>.</summary>
    internal static readonly Regex Budget = new(
        @"\$\s*(?:[\d,]+(?:\.\d{1,2})?)\s*(?:-|–|—|to)\s*\$?\s*(?:[\d,]+(?:\.\d{1,2})?)\s*(?:/hr|/hour|per hour)?|\$\s*(?:[\d,]+(?:\.\d{1,2})?)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));

    /// <summary>
    /// <c>5 proposals</c>, <c>5 to 10 proposals</c>, <c>less than 5 proposals</c>,
    /// <c>Proposals: 12</c>. Digit groups are named <c>a</c>/<c>b</c>/<c>c</c>/<c>d</c> per
    /// alternative; callers take the first successful one.
    /// </summary>
    internal static readonly Regex Proposals = new(
        @"(?<a>\d+)\s*(?:to\s*(?<b>\d+)\s*)?proposals?|less than\s*(?<c>\d+)\s*proposals?|proposals?\s*[:\-–]?\s*(?<d>\d+)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));

    /// <summary><c>3 hours ago</c>, <c>2 days ago</c>, <c>1 week ago</c> — count in group <c>n</c>.</summary>
    internal static readonly Regex Posted = new(
        @"(?<n>\d+)\s*(?:minute|hour|day|week|month)s?\s+ago",
        RegexOptions.Compiled | RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));

    /// <summary><c>85%</c>, <c>90 %</c>, <c>72.5%</c> — the client-card hire-rate figure (group <c>n</c>).</summary>
    internal static readonly Regex Percent = new(
        @"(?<n>\d+(?:[.,]\d+)?)\s*%",
        RegexOptions.Compiled, TimeSpan.FromSeconds(1));
}
