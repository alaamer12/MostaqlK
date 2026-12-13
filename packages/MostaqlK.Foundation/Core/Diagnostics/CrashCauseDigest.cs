namespace MostaqlK.Core.Diagnostics;

using System.Globalization;
using MostaqlK.Core.Primitives;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

/// <summary>One distinct fault line, as the dead process recorded it.</summary>
public readonly record struct FaultSummary(NonEmptyString Checkpoint, PlainString ExceptionType, PlainString Message, PositiveInt Count);

/// <summary>
/// Pulls the CAUSE out of a dead instance's own interaction log: the last distinct
/// <c>FAULT</c> lines around the moment of death. The point is legibility — a Sentry event whose
/// only content is "native crash, uptime 82 s" makes the reader open a 12 MB dump; an event whose
/// details show "ArgumentException: An invalid IterationCount is specified" names the defect in
/// the UI. Pure parsing over caller-supplied lines/paths (no Sentry, no folder discovery) so the
/// format contract is testable — and pinned by a ParserTests cross-file check, because a log
/// format change would otherwise silently rot the digest to zero findings forever.
/// </summary>
public static class CrashCauseDigest
{
    public static readonly PositiveInt DefaultTailBytes = PositiveInt.From(PlainInt.From(256 * 1024));
    public static readonly PositiveInt MaxTailBytes = PositiveInt.From(PlainInt.From(1024 * 1024));
    public static readonly PositiveInt MaxLines = PositiveInt.From(PlainInt.From(4000));
    public static readonly PositiveInt MessageTrim = PositiveInt.From(PlainInt.From(200));

    /// <summary>
    /// Reads at most <paramref name="maxBytes"/> from the END of the file (a shared log can be
    /// hundreds of KB and every instance of the channel appends to it — never read it whole).
    /// The first possibly-partial line is discarded. Returns empty for a missing/unreadable file.
    /// </summary>
    public static IReadOnlyList<PlainString> ReadBoundedTail(FilePathBrand path, PositiveInt maxBytes)
    {
        var cap = Math.Clamp(maxBytes.Value, 1, MaxTailBytes.Value);
        try
        {
            var rawPath = path.Primitive.Value;
            if (!File.Exists(rawPath))
            {
                return Array.Empty<PlainString>();
            }

            using var fs = new FileStream(rawPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var take = Math.Min(cap, fs.Length);
            fs.Seek(fs.Length - take, SeekOrigin.Begin);
            using var reader = new StreamReader(fs);
            var text = reader.ReadToEnd();
            var cut = text.IndexOf('\n');
            if (take < fs.Length && cut >= 0)
            {
                text = text[(cut + 1)..];
            }

            var lines = text.Split('\n');
            var end = lines.Length;
            if (end > 0 && lines[^1].Length == 0)
            {
                end--;
            }

            var kept = Math.Max(0, end - MaxLines.Value);
            var result = new List<PlainString>(end - kept);
            for (var i = kept; i < end; i++)
            {
                result.Add(PlainString.From(lines[i].TrimEnd('\r')));
            }

            return result;
        }
        catch
        {
            return Array.Empty<PlainString>();
        }
    }

    /// <summary>
    /// Selects FAULT lines of one pid inside a UTC window and folds identical (checkpoint, type,
    /// first message line) entries into counted summaries, newest first, capped at
    /// <paramref name="maxDistinct"/>. Lines that do not parse (embed newlines from messages,
    /// foreign formats) are skipped, never guessed at.
    /// </summary>
    public static IReadOnlyList<FaultSummary> Extract(
        IEnumerable<PlainString> lines,
        NonNegativeInt pid,
        UtcTimestamp fromUtc,
        UtcTimestamp toUtc,
        PositiveInt? maxDistinct = null)
    {
        ArgumentNullException.ThrowIfNull(lines);

        var cap = maxDistinct?.Value ?? 3;
        var from = fromUtc.Primitive.Value;
        var to = toUtc.Primitive.Value;
        var found = new List<FaultSummary>();
        foreach (var line in lines.Reverse())
        {
            if (!TryParse(line, out var ts, out var linePid, out var kind, out var checkpoint, out var exceptionPart).Value)
            {
                continue;
            }

            if (!string.Equals(kind.Value, "FAULT", StringComparison.Ordinal) || linePid.Value != pid.Value)
            {
                continue;
            }

            var utc = ts.Primitive.Value;
            if (utc < from || utc > to)
            {
                continue;
            }

            var exText = exceptionPart.Value;
            string type = "";
            string message = exText;
            var colon = exText.IndexOf(": ", StringComparison.Ordinal);
            if (colon > 0)
            {
                type = exText[..colon];
                message = exText[(colon + 2)..];
            }

            if (message.Length > MessageTrim.Value)
            {
                message = message[..MessageTrim.Value] + "…";
            }

            var typePlain = PlainString.From(type);
            var messagePlain = PlainString.From(message);
            var index = found.FindIndex(f =>
                string.Equals(f.Checkpoint.Value, checkpoint.Value, StringComparison.Ordinal)
                && f.ExceptionType.EqualsOrdinal(typePlain)
                && f.Message.EqualsOrdinal(messagePlain));
            if (index >= 0)
            {
                var f = found[index];
                found[index] = f with { Count = PositiveInt.From(PlainInt.From(f.Count.Value + 1)) };
                continue;
            }

            found.Add(new FaultSummary(checkpoint, typePlain, messagePlain, PositiveInt.From(PlainInt.From(1))));
            if (found.Count >= cap)
            {
                break;
            }
        }

        return found;
    }

    /// <summary>
    /// Parses the exact <c>InteractionLogger</c> line shape:
    /// <c>{ DateTimeOffset:O } | pid=N | KIND | checkpoint [| variant=V | data=… | exception=Type: msg]</c>.
    /// Timestamps are LOCAL-with-offset in the file; comparisons stay in UTC via <see cref="UtcTimestamp"/>.
    /// </summary>
    public static PlainBool TryParse(
        PlainString line,
        out UtcTimestamp timestamp,
        out NonNegativeInt pid,
        out NonEmptyString kind,
        out NonEmptyString checkpoint,
        out PlainString exceptionPart)
    {
        timestamp = default;
        pid = NonNegativeInt.Zero;
        kind = default;
        checkpoint = default;
        exceptionPart = PlainString.Empty;

        if (line.IsNullOrWhiteSpace)
        {
            return PlainBool.False;
        }

        var parts = line.Value.Split(" | ", StringSplitOptions.None);
        if (parts.Length < 4)
        {
            return PlainBool.False;
        }

        // The timestamp must parse strictly: a continuation line (an embedded newline from a
        // multi-line exception message) starts with arbitrary text and must fall out here, not
        // be guessed at. The "O" round-trip format never contains " | ", so field splitting is safe.
        if (!CanonicalTimestamp.TryParseExactOffset(parts[0], out var dto))
        {
            return PlainBool.False;
        }

        if (!parts[1].StartsWith("pid=", StringComparison.Ordinal)
            || !int.TryParse(parts[1].AsSpan(4), System.Globalization.CultureInfo.InvariantCulture, out var rawPid)
            || !NonNegativeInt.TryFrom(PlainInt.From(rawPid), out pid))
        {
            return PlainBool.False;
        }

        if (!NonEmptyString.TryFrom(PlainString.From(parts[2]), out kind)
            || !NonEmptyString.TryFrom(PlainString.From(parts[3]), out checkpoint))
        {
            return PlainBool.False;
        }

        timestamp = UtcTimestamp.From(UtcInstant.From(dto.ToUniversalTime()));
        var exceptionRaw = parts.LastOrDefault(part => part.StartsWith("exception=", StringComparison.Ordinal));
        if (exceptionRaw is not null)
        {
            exceptionPart = PlainString.From(exceptionRaw["exception=".Length..]);
        }

        return PlainBool.True;
    }

    /// <summary>
    /// Resolves the DEAD build's day-log directory: <c>{channelRoot}\{versionTag}\log\{yyyy-MM-dd}</c>,
    /// falling back to the newest sibling version folder that has that day, then null (caller skips
    /// the digest). Version folders are the digit-prefixed entries of the channel root — the same
    /// convention <c>LogDirectoryPurger.PruneSiblingVersions</c> relies on.
    /// </summary>
    public static FilePathBrand? ResolveLogPath(FilePathBrand channelRoot, VersionTag? versionTag, UtcTimestamp crashLocalDate)
    {
        try
        {
            var rootPath = channelRoot.Primitive.Value;
            var day = crashLocalDate.Primitive.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (versionTag is { } tag)
            {
                var direct = Path.Combine(rootPath, tag.Primitive.Value, "log", day);
                if (Directory.Exists(direct))
                {
                    return FilePathBrand.From(PlainString.From(direct));
                }
            }

            if (!Directory.Exists(rootPath))
            {
                return null;
            }

            // Newest version folder that has this day's dir (version tags are MAJOR.MINOR.PATCH.devN —
            // ordinal on the name is not a reliable sort; write time of the log dir is).
            string? best = null;
            DateTime bestWrite = default;
            foreach (var dir in Directory.GetDirectories(rootPath))
            {
                var name = Path.GetFileName(dir);
                if (name.Length == 0 || !char.IsAsciiDigit(name[0]))
                {
                    continue;
                }

                var candidate = Path.Combine(dir, "log", day);
                if (!Directory.Exists(candidate))
                {
                    continue;
                }

                var write = Directory.GetLastWriteTimeUtc(candidate);
                if (best is null || write > bestWrite)
                {
                    best = candidate;
                    bestWrite = write;
                }
            }

            return best is null ? null : FilePathBrand.From(PlainString.From(best));
        }
        catch
        {
            return null;
        }
    }
}
