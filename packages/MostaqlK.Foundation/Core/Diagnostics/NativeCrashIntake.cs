namespace MostaqlK.Core.Diagnostics;

using System.Globalization;
using System.Text;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

/// <summary>What the crash forwarder may do with one pending record on a given launch.</summary>
public enum IntakeAction
{
    /// <summary>Forward it now (this path is the ONLY one that may delete the record after success).</summary>
    Send,

    /// <summary>Launch budget spent — keep the file, try again next launch (the fix for silent backlog loss).</summary>
    DeferBudget,

    /// <summary>Proven already forwarded (key in the reported ledger); safe to delete.</summary>
    DropDuplicate,

    /// <summary>Older than the log retention it would cite; the attachments would be empty shells.</summary>
    DropTooOld,
}

/// <summary>
/// A burst of native deaths inside <see cref="NativeCrashIntake.ClusterWindow"/>. Three or more
/// (<see cref="NativeCrashIntake.LoopThreshold"/>) is a crash LOOP and becomes ONE legible event —
/// a per-dump pile of identical messages is what made the October loop look like a bad day instead
/// of a broken build.
/// </summary>
public readonly record struct CrashCluster(
    IReadOnlyList<PendingCrashRecord> Records,
    IReadOnlyDictionary<PlainString, PositiveInt> ExitCodeHistogram,
    UtcTimestamp WindowStartUtc,
    UtcTimestamp WindowEndUtc,
    NonNegativeDouble? MinUptimeSeconds,
    NonNegativeDouble? MaxUptimeSeconds,
    VersionTag? VersionTag)
{
    public NonNegativeInt Count => NonNegativeInt.From(PlainInt.From(Records.Count));

    public PlainBool IsLoop => PlainBool.From(Records.Count >= NativeCrashIntake.LoopThreshold.Value);

    /// <summary>Exit-code name carried by the most deaths (tie: first seen in the newest-first order).</summary>
    public PlainString DominantExitCode
    {
        get
        {
            PlainString best = PlainString.Empty;
            int bestCount = 0;
            foreach (var pair in ExitCodeHistogram)
            {
                if (pair.Value.Value > bestCount)
                {
                    best = pair.Key;
                    bestCount = pair.Value.Value;
                }
            }

            return best;
        }
    }
}

/// <summary>
/// Pure intake decisions for post-mortem crash forwarding: clustering, the per-launch dump budget,
/// dedupe, and the event text/fingerprints. Isolated from Windows (no WER, no Sentry, no IO) so
/// CrashPathTests can replay a real crash-loop backlog and prove nothing is silently deleted —
/// exactly the failure the October incident showed (5 of 8 witnessed deaths were dropped).
/// </summary>
public static class NativeCrashIntake
{
    /// <summary>Deaths inside the window that make it a loop worth one grouped event.</summary>
    public static readonly PositiveInt LoopThreshold = PositiveInt.From(PlainInt.From(3));

    /// <summary>Sliding window for clustering — deliberately the same span as the watchdog's crash-loop guard.</summary>
    public static readonly TimeSpan ClusterWindow = TimeSpan.FromMinutes(30);

    /// <summary>Gzipped dump ATTACHMENTS forwarded per launch (dumps are ~12 MB each, minigun-proofing).</summary>
    public static readonly PositiveInt MaxDumpsPerLaunch = PositiveInt.From(PlainInt.From(3));

    /// <summary>Pending records older than this are dropped: the day-log attachments are already purged.</summary>
    public static readonly TimeSpan MaxRecordAge = TimeSpan.FromDays(7);

    /// <summary>
    /// Dedupe key, format-compatible with the pre-dev71 reported ledger on disk (name|bytes|mtime
    /// for dumps — byte-identity makes a moved/renamed dump a NEW event, which is the old, proven
    /// rule; pid+time fallback for deaths WER never dumped).
    /// </summary>
    public static NonEmptyString KeyFor(PendingCrashRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        if (record.DumpPath is not { } dumpPath)
        {
            return NonEmptyString.From(PlainString.From($"pid-{record.Pid.Value}-{record.DetectedAtUtc.Primitive.Value:O}"));
        }

        var rawPath = dumpPath.Primitive.Value;
        try
        {
            var info = new FileInfo(rawPath);
            return NonEmptyString.From(PlainString.From($"{info.Name}|{info.Length}|{info.LastWriteTimeUtc:O}"));
        }
        catch
        {
            return dumpPath.Primitive;
        }
    }

    /// <summary>Identity of a whole cluster in the reported ledger (a loop is one event, sent once).</summary>
    public static NonEmptyString ClusterKey(CrashCluster cluster) =>
        NonEmptyString.From(PlainString.From(
            $"cluster|{cluster.WindowStartUtc.Primitive.Value:O}|{cluster.WindowEndUtc.Primitive.Value:O}|{cluster.Count.Value}"));

    /// <summary>
    /// Groups records into bursts: records sorted newest-first, split wherever consecutive deaths
    /// are more than <paramref name="window"/> apart. Clusters come back newest-first.
    /// </summary>
    public static IReadOnlyList<CrashCluster> Cluster(
        IReadOnlyList<PendingCrashRecord> records,
        TimeSpan window,
        PositiveInt loopThreshold)
    {
        ArgumentNullException.ThrowIfNull(records);
        _ = loopThreshold;

        var ordered = new List<PendingCrashRecord>(records);
        ordered.Sort(static (a, b) => b.DetectedAtUtc.Primitive.Value.CompareTo(a.DetectedAtUtc.Primitive.Value));

        var clusters = new List<CrashCluster>();
        var run = new List<PendingCrashRecord>();
        foreach (var record in ordered)
        {
            if (run.Count > 0 && run[^1].DetectedAtUtc.Primitive.Value - record.DetectedAtUtc.Primitive.Value > window)
            {
                clusters.Add(Build(run));
                run.Clear();
            }

            run.Add(record);
        }

        if (run.Count > 0)
        {
            clusters.Add(Build(run));
        }

        return clusters;
    }

    private static CrashCluster Build(List<PendingCrashRecord> run)
    {
        var histogram = new Dictionary<PlainString, PositiveInt>();
        NonNegativeDouble? min = null;
        NonNegativeDouble? max = null;
        VersionTag? version = null;
        foreach (var r in run)
        {
            var name = r.ExitCodeName.IsEmpty ? PlainString.From("<unknown>") : r.ExitCodeName;
            histogram[name] = histogram.TryGetValue(name, out var existing)
                ? PositiveInt.From(PlainInt.From(existing.Value + 1))
                : PositiveInt.From(PlainInt.From(1));
            if (r.UptimeSeconds is { } s)
            {
                min = min is null || s.Value < min.Value.Value ? s : min;
                max = max is null || s.Value > max.Value.Value ? s : max;
            }

            version ??= r.VersionTag;
        }

        return new CrashCluster(
            run.AsReadOnly(),
            histogram,
            run[^1].DetectedAtUtc,
            run[0].DetectedAtUtc,
            min,
            max,
            version);
    }

    /// <summary>
    /// Decides one record's fate on this launch. Order is load-bearing: age-out and duplicate are
    /// proven facts (delete-safe); budget is uncertainty (keep for later); only
    /// <see cref="IntakeAction.Send"/> followed by a successful forward may delete.
    /// </summary>
    public static IntakeAction Decide(
        PendingCrashRecord record,
        UtcTimestamp nowUtc,
        IReadOnlyCollection<NonEmptyString> alreadyReported,
        NonNegativeInt dumpAttachmentsSentSoFar)
    {
        ArgumentNullException.ThrowIfNull(record);

        if (nowUtc.Primitive.Value - record.DetectedAtUtc.Primitive.Value > MaxRecordAge)
        {
            return IntakeAction.DropTooOld;
        }

        if (alreadyReported.Contains(KeyFor(record)))
        {
            return IntakeAction.DropDuplicate;
        }

        var carriesDump = record.DumpPath is not null;
        if (carriesDump && dumpAttachmentsSentSoFar.Value >= MaxDumpsPerLaunch.Value)
        {
            return IntakeAction.DeferBudget;
        }

        return IntakeAction.Send;
    }

    /// <summary>Grouped-event text; contains the loop count so the issue title alone says "crash loop".</summary>
    public static DiagnosticMessage BuildMessage(CrashCluster cluster)
    {
        var span = cluster.WindowEndUtc.Primitive.Value - cluster.WindowStartUtc.Primitive.Value;
        var sb = new StringBuilder();
        if (cluster.Count.Value >= LoopThreshold.Value)
        {
            sb.Append("Native fail-fast LOOP: ").Append(cluster.Count.Value).Append(" deaths in ")
              .Append((int)Math.Ceiling(span.TotalMinutes)).Append(" min");
        }
        else
        {
            sb.Append("Native fail-fast burst: ").Append(cluster.Count.Value).Append(" deaths in ")
              .Append((int)Math.Ceiling(span.TotalMinutes)).Append(" min");
        }

        sb.Append(" [crash-loop] codes:");
        foreach (var pair in cluster.ExitCodeHistogram.OrderByDescending(p => p.Value.Value))
        {
            sb.Append(' ').Append(pair.Key.Value).Append(" x").Append(pair.Value.Value);
        }

        if (cluster.MinUptimeSeconds is { } min && cluster.MaxUptimeSeconds is { } max)
        {
            sb.Append(", uptimes ")
              .Append(min.Value.ToString("0", CultureInfo.InvariantCulture)).Append('-')
              .Append(max.Value.ToString("0", CultureInfo.InvariantCulture)).Append(" s");
        }

        return DiagnosticMessage.From(PlainString.From(sb.ToString()));
    }

    /// <summary>Single-death event text (same shape the forwarder used before, kept stable for history).</summary>
    public static DiagnosticMessage BuildSingleMessage(PendingCrashRecord record)
    {
        var uptime = record.UptimeSeconds is { } s
            ? TimeSpan.FromSeconds(s.Value).ToString(@"d\.hh\:mm\:ss", CultureInfo.InvariantCulture)
            : "unknown";
        return DiagnosticMessage.From(PlainString.From(
            $"Native crash (fail-fast) of previous session: {record.ExitCodeName.Value}, uptime {uptime}"));
    }

    /// <summary>
    /// Grouped fingerprint. Carries the version tag on purpose: a NEW loop on a NEW build must not
    /// hide inside the old issue's history — that is how "the app is crash-looping" becomes visible
    /// the same hour it starts. Deliberately NOT carrying the window start: one loop = one issue.
    /// </summary>
    public static NonEmptyString[] BuildFingerprint(CrashCluster cluster)
    {
        var code = cluster.DominantExitCode.IsNullOrWhiteSpace
            ? NonEmptyString.From(PlainString.From("<unknown>"))
            : NonEmptyString.From(cluster.DominantExitCode);
        var version = cluster.VersionTag?.Primitive ?? NonEmptyString.From(PlainString.From("unknown-version"));
        return
        [
            NonEmptyString.From(PlainString.From(cluster.IsLoop.Value ? "native-fail-fast-loop" : "native-fail-fast-burst")),
            code,
            version,
        ];
    }

    /// <summary>Per-death fingerprint: same grouping rule — version-scoped, code-scoped, time-agnostic.</summary>
    public static NonEmptyString[] BuildSingleFingerprint(PendingCrashRecord record)
    {
        var code = record.ExitCodeName.IsNullOrWhiteSpace
            ? NonEmptyString.From(PlainString.From("<unknown>"))
            : NonEmptyString.From(record.ExitCodeName);
        var version = record.VersionTag?.Primitive ?? NonEmptyString.From(PlainString.From("unknown-version"));
        return
        [
            NonEmptyString.From(PlainString.From("native-fail-fast")),
            code,
            version,
        ];
    }
}
