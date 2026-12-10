using System.Text.Json;
using MostaqlK.Core.Canonical;
using MostaqlK.Core.Primitives;
using MostaqlK.Core.Sources;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Engine.Tests;

public sealed class FieldDriftLoggerTests
{
    private sealed class MutableTimeProvider(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;

        public override DateTimeOffset GetUtcNow() => _now;

        public void SetUtcNow(DateTimeOffset now) => _now = now;
    }

    private static readonly SourceId AlphaSource = SourceId.From(PlainString.From("alpha"));

    private static FieldLineage CreateLineage(
        FieldQualityStatus status,
        DateTimeOffset observedAtUtc,
        long projectId = 100,
        string? rawSnippet = "100 - 200 USD") =>
        new(
            AlphaSource,
            projectId,
            "budget",
            "Range",
            status == FieldQualityStatus.InferredDrift ? "Exact" : "Range",
            "Inference",
            "v1",
            status,
            status == FieldQualityStatus.Unrecoverable ? "PARSE_UNRECOVERABLE_BUDGET" : "DRIFT_SHAPE_CHANGED",
            "Expected Range, observed Exact; recovered via Inference",
            rawSnippet,
            observedAtUtc);

    [Fact]
    public async Task Try_record_skips_valid_and_absent_and_writes_drift_jsonl()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "mostaqlk-drift-test-" + Guid.NewGuid().ToString("N"));
        var now = new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);
        var clock = new MutableTimeProvider(now);

        try
        {
            await using var logger = new FieldDriftLogger(tempRoot, clock: clock);

            Assert.False(logger.TryRecord(CreateLineage(FieldQualityStatus.Valid, now)));
            Assert.False(logger.TryRecord(CreateLineage(FieldQualityStatus.Absent, now)));
            Assert.True(logger.TryRecord(CreateLineage(FieldQualityStatus.InferredDrift, now, 101, "line1\r\n\tالميزانية")));
            Assert.True(logger.TryRecord(CreateLineage(FieldQualityStatus.Unrecoverable, now, 102, "bad")));

            await logger.FlushAsync();

            Assert.Equal(2, logger.WrittenCount);
            Assert.Equal(0, logger.DroppedCount);
            Assert.Equal(0, logger.OverflowSuppressedCount);

            string expectedFile = Path.Combine(tempRoot, "drift", "2026-12-08", "field-drift-001.jsonl");
            Assert.True(File.Exists(expectedFile));

            string[] lines = File.ReadAllLines(expectedFile);
            Assert.Equal(2, lines.Length);

            using JsonDocument first = JsonDocument.Parse(lines[0]);
            Assert.Equal("alpha", first.RootElement.GetProperty("source").GetString());
            Assert.Equal(101, first.RootElement.GetProperty("siteProjectId").GetInt64());
            Assert.Equal("InferredDrift", first.RootElement.GetProperty("qualityStatus").GetString());
            Assert.Equal(CanonicalTimestamp.FormatUtc(now), first.RootElement.GetProperty("observedAtUtc").GetString());

            string? snippet = first.RootElement.GetProperty("rawSnippet").GetString();
            Assert.NotNull(snippet);
            Assert.DoesNotContain('\r', snippet);
            Assert.DoesNotContain('\n', snippet);
            Assert.DoesNotContain('\t', snippet);
            Assert.Contains("الميزانية", snippet, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task Logger_rotates_by_size_and_enforces_max_files_per_day_cap()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "mostaqlk-drift-rot-" + Guid.NewGuid().ToString("N"));
        var now = new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);
        var clock = new MutableTimeProvider(now);
        var options = new FieldDriftLoggerOptions(MaxFileBytes: 250, MaxFilesPerDay: 2, RetentionDays: 7, ChannelCapacity: 64);

        try
        {
            await using var logger = new FieldDriftLogger(tempRoot, options, clock);

            for (int i = 1; i <= 5; i++)
            {
                Assert.True(logger.TryRecord(CreateLineage(FieldQualityStatus.InferredDrift, now, i, new string('x', 80))));
            }

            await logger.FlushAsync();

            string dayDir = Path.Combine(tempRoot, "drift", "2026-12-08");
            Assert.True(File.Exists(Path.Combine(dayDir, "field-drift-001.jsonl")));
            Assert.True(File.Exists(Path.Combine(dayDir, "field-drift-002.jsonl")));
            Assert.False(File.Exists(Path.Combine(dayDir, "field-drift-003.jsonl")));

            Assert.Equal(2, logger.WrittenCount);
            Assert.Equal(3, logger.OverflowSuppressedCount);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task Logger_purges_expired_directories_on_init_and_utc_day_rollover()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "mostaqlk-drift-purge-" + Guid.NewGuid().ToString("N"));
        string driftRoot = Path.Combine(tempRoot, "drift");
        Directory.CreateDirectory(Path.Combine(driftRoot, "2026-11-28"));
        File.WriteAllText(Path.Combine(driftRoot, "2026-11-28", "field-drift-001.jsonl"), "{}\n");
        Directory.CreateDirectory(Path.Combine(driftRoot, "2026-12-02"));
        File.WriteAllText(Path.Combine(driftRoot, "2026-12-02", "field-drift-001.jsonl"), "{}\n");

        var day1 = new DateTimeOffset(2026, 12, 8, 23, 55, 0, TimeSpan.Zero);
        var clock = new MutableTimeProvider(day1);
        var options = new FieldDriftLoggerOptions(RetentionDays: 7);

        try
        {
            await using var logger = new FieldDriftLogger(tempRoot, options, clock);

            // 2026-11-28 is older than 7 days from 2026-12-08 (cutoff 2026-12-01) -> purged on init
            Assert.False(Directory.Exists(Path.Combine(driftRoot, "2026-11-28")));
            // 2026-12-02 is within 7 days -> kept on init
            Assert.True(Directory.Exists(Path.Combine(driftRoot, "2026-12-02")));

            Assert.True(logger.TryRecord(CreateLineage(FieldQualityStatus.InferredDrift, day1, 1)));
            await logger.FlushAsync();
            Assert.True(File.Exists(Path.Combine(driftRoot, "2026-12-08", "field-drift-001.jsonl")));

            // Roll over to 2026-12-10 (cutoff 2026-12-03) -> 2026-12-02 is now expired and purged
            DateTimeOffset day2 = day1.AddDays(2);
            clock.SetUtcNow(day2);
            Assert.True(logger.TryRecord(CreateLineage(FieldQualityStatus.InferredDrift, day2, 2)));
            await logger.FlushAsync();

            Assert.True(File.Exists(Path.Combine(driftRoot, "2026-12-10", "field-drift-001.jsonl")));
            Assert.False(Directory.Exists(Path.Combine(driftRoot, "2026-12-02")));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task Logger_returns_false_after_dispose_and_validates_options()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "mostaqlk-drift-disp-" + Guid.NewGuid().ToString("N"));
        var now = new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

        try
        {
            Assert.Throws<ArgumentException>(() => new FieldDriftLogger("   "));
            Assert.Throws<ArgumentOutOfRangeException>(() => new FieldDriftLogger(tempRoot, new FieldDriftLoggerOptions(MaxFileBytes: 0)));

            var logger = new FieldDriftLogger(tempRoot);
            await logger.DisposeAsync();
            await logger.DisposeAsync();

            Assert.False(logger.TryRecord(CreateLineage(FieldQualityStatus.InferredDrift, now, 1)));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task Logger_accounts_for_every_queued_item_across_written_and_dropped_under_burst()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "mostaqlk-drift-burst-" + Guid.NewGuid().ToString("N"));
        var now = new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);
        var options = new FieldDriftLoggerOptions(MaxFilesPerDay: 20, ChannelCapacity: 2);

        try
        {
            await using var logger = new FieldDriftLogger(tempRoot, options);
            const int total = 200;

            for (int i = 0; i < total; i++)
            {
                Assert.True(logger.TryRecord(CreateLineage(FieldQualityStatus.InferredDrift, now, i)));
            }

            await logger.FlushAsync();

            Assert.Equal(total, logger.WrittenCount + logger.DroppedCount + logger.OverflowSuppressedCount);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }
}
