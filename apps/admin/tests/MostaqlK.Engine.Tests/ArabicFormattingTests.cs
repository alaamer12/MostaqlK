using MostaqlK.Core.Formatting;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Engine.Tests;

/// <summary>
/// Covers the shared Arabic formatting/parse helpers that every surface (feed cards, radar,
/// detail views, scrapers) renders through — previously zero behavioral coverage.
/// </summary>
public sealed class ArabicFormattingTests
{
    private static readonly DateTimeOffset FixedUtc = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

    private static UtcTimestamp At(TimeSpan ago) =>
        UtcTimestamp.From(UtcInstant.From(FixedUtc - ago));

    private static UtcTimestamp Now() => UtcTimestamp.From(UtcInstant.From(FixedUtc));

    // ---------- ArabicRelativeTime ----------

    [Fact]
    public void Relative_time_buckets_minutes_hours_and_days()
    {
        var (mins, minText) = ArabicRelativeTime.GetRelative(At(TimeSpan.FromMinutes(7)), Now());
        Assert.Equal(7, mins.Value);
        Assert.Equal("منذ 7 دقائق", minText.Value);

        var (hours, hourText) = ArabicRelativeTime.GetRelative(At(TimeSpan.FromHours(3)), Now());
        Assert.Equal(3, hours.Value);
        Assert.Equal("منذ 3 ساعات", hourText.Value);

        var (days, dayText) = ArabicRelativeTime.GetRelative(At(TimeSpan.FromDays(5)), Now());
        Assert.Equal(5, days.Value);
        Assert.Equal("منذ 5 أيام", dayText.Value);
    }

    [Fact]
    public void Relative_time_uses_singular_dual_and_moments_forms()
    {
        Assert.Equal("منذ لحظات", ArabicRelativeTime.Since(At(TimeSpan.FromSeconds(30)), Now()).Value);
        Assert.Equal("منذ دقيقة", ArabicRelativeTime.Since(At(TimeSpan.FromMinutes(1)), Now()).Value);
        Assert.Equal("منذ دقيقتان", ArabicRelativeTime.Since(At(TimeSpan.FromMinutes(2)), Now()).Value);
        Assert.Equal("منذ يوم واحد", ArabicRelativeTime.Since(At(TimeSpan.FromDays(1)), Now()).Value);
        Assert.Equal("منذ يومان", ArabicRelativeTime.Since(At(TimeSpan.FromDays(2)), Now()).Value);
        Assert.Equal("منذ 15 يوم", ArabicRelativeTime.Since(At(TimeSpan.FromDays(15)), Now()).Value);
    }

    [Fact]
    public void Relative_time_future_timestamp_clamps_to_moments()
    {
        Assert.Equal("منذ لحظات", ArabicRelativeTime.Since(At(TimeSpan.FromHours(-3)), Now()).Value);
    }

    [Fact]
    public void Relative_time_days_formats_counts()
    {
        Assert.Equal("يوم واحد", ArabicRelativeTime.Days(DurationDays.From(PlainInt.From(1))).Value);
        Assert.Equal("يومان", ArabicRelativeTime.Days(DurationDays.From(PlainInt.From(2))).Value);
        Assert.Equal("7 أيام", ArabicRelativeTime.Days(DurationDays.From(PlainInt.From(7))).Value);
        Assert.Equal("20 يوم", ArabicRelativeTime.Days(DurationDays.From(PlainInt.From(20))).Value);
    }

    [Theory]
    [InlineData("منذ 7 دقائق", 7)]
    [InlineData("منذ ١٥ يوما", 15)] // Arabic-Indic digits
    [InlineData("منذ دقيقتين", 2)]
    [InlineData("منذ ساعتين", 2)]
    [InlineData("منذ يوم", 1)]
    [InlineData("منذ لحظات", 0)]
    [InlineData("random text", 0)]
    [InlineData(null, 0)]
    public void Parse_relative_number_reads_digits_dual_singular_and_zero(string? input, int expected)
    {
        Assert.Equal(expected, ArabicRelativeTime.ParseRelativeNumber(PlainString.From(input)).Value);
    }

    // ---------- LastScanText ----------

    [Fact]
    public void Last_scan_text_never_scanned_and_seconds_precision()
    {
        Assert.Equal("لم يتم الفحص بعد", LastScanText.Elapsed(null, Now()).Value);
        Assert.Equal("منذ لحظات", LastScanText.Elapsed(At(TimeSpan.FromSeconds(2)), Now()).Value);
        Assert.Equal("منذ 42 ثانية", LastScanText.Elapsed(At(TimeSpan.FromSeconds(42)), Now()).Value);
        Assert.Equal("آخر فحص: منذ 3 دقائق", LastScanText.Labelled(At(TimeSpan.FromMinutes(3)), Now()).Value);
    }

    // ---------- TextTruncator ----------

    [Fact]
    public void Truncate_respects_max_length_including_ellipsis()
    {
        Assert.Equal("", TextTruncator.Truncate(null, PositiveInt.From(PlainInt.From(10))).Value);
        Assert.Equal("short", TextTruncator.Truncate(PlainString.From("short"), PositiveInt.From(PlainInt.From(10))).Value);

        string truncated = TextTruncator.Truncate(
            PlainString.From("abcdefghijklmnopqrstuvwxyz"), PositiveInt.From(PlainInt.From(10))).Value;
        Assert.Equal(10, truncated.Length);
        Assert.EndsWith("...", truncated);
    }

    [Fact]
    public void Truncate_handles_limit_smaller_than_ellipsis()
    {
        string truncated = TextTruncator.Truncate(
            PlainString.From("abcdefghij"), PositiveInt.From(PlainInt.From(2))).Value;
        Assert.Equal("ab", truncated);
    }

    [Fact]
    public void TruncateWords_breaks_at_whitespace_when_possible()
    {
        string truncated = TextTruncator.TruncateWords(
            PlainString.From("hello world again"), PositiveInt.From(PlainInt.From(15))).Value;
        Assert.Equal("hello world...", truncated);
    }

    // ---------- ArabicNameFormatter ----------

    [Fact]
    public void Name_formatter_strips_definite_article_and_extracts_initials()
    {
        Assert.Equal("عتيبي", ArabicNameFormatter.StripArticle(PlainString.From("العتيبي")).Value);
        Assert.Equal("ال", ArabicNameFormatter.StripArticle(PlainString.From("ال")).Value); // bare article kept
        Assert.Equal("ع", ArabicNameFormatter.GetFirstLetter(PlainString.From("العتيبي")).Value);
        Assert.Equal("أ", ArabicNameFormatter.GetFirstLetter(PlainString.From("أحمد")).Value);

        Assert.Equal("أع", ArabicNameFormatter.GetInitials(PlainString.From("أحمد العتيبي")).Value);
        Assert.Equal("سم", ArabicNameFormatter.GetInitials(PlainString.From("سارة المطيري")).Value);
        Assert.Equal("عم", ArabicNameFormatter.GetInitials(PlainString.From("عميل")).Value);
        Assert.Equal("؟", ArabicNameFormatter.GetInitials(null).Value);
    }

    // ---------- ArabicProposalParser ----------

    [Theory]
    [InlineData(0, "0 عرض")]
    [InlineData(1, "عرض واحد")]
    [InlineData(2, "عرضان")]
    [InlineData(5, "5 عروض")]
    [InlineData(11, "11 عرضاً")]
    public void Proposal_format_covers_all_plural_buckets(int count, string expected)
    {
        Assert.Equal(expected, ArabicProposalParser.Format(ProposalCount.From(PlainInt.From(count))).Value);
    }

    [Theory]
    [InlineData("عرض واحد", 1)]
    [InlineData("عرضان", 2)]
    [InlineData("عرضين", 2)]
    [InlineData("5 عروض", 5)]
    [InlineData("أضف أول عرض", 0)]
    [InlineData("", 0)]
    [InlineData(null, 0)]
    public void Proposal_parse_reads_words_dual_and_digits(string? input, int expected)
    {
        Assert.Equal(expected, ArabicProposalParser.Parse(PlainString.From(input)).Number.Primitive.Value);
    }
}
