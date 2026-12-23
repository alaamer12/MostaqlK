using System.Text;
using System.Text.Json;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Services.Diagnostics;

/// <summary>
/// Structured logging sink for UI/backend interaction diagnostics. Every command entry/exit,
/// exception, and ad-hoc A/B checkpoint funnels through here so both Appium tests and a human
/// can inspect a single rolling log file instead of guessing whether a click/command actually
/// reached the backend. Writes are best-effort and never throw — a logging failure must not take
/// down the app or a test run.
/// </summary>
public static class InteractionLogger
{
    private static readonly Lock Gate = new();
    internal const long MaximumLogFileBytes = 5L * 1024 * 1024;
    internal const int RetainedLogFiles = 5;
    private const int MaxSerializedDataChars = 16_384;
    public static Func<string> LogFilePathResolver { get; set; } = () => Path.Combine(Path.GetTempPath(), "mostaqlk", "interaction-log.txt");
    private static readonly Lazy<string> LogFilePath = new(() => LogFilePathResolver());

    /// <summary>
    /// Bracket-style A/B marker. Call with the same <paramref name="checkpoint"/> and a different
    /// <paramref name="variant"/> (conventionally "A" for enter/branch-taken, "B" for exit/other
    /// branch) around a suspect code path, then diff the resulting log lines to prove whether a
    /// given branch actually executed — this is the "set(Label).ToState(...)" diagnostic the
    /// project uses instead of guessing from UI behavior alone.
    /// </summary>
    // FIX (notifications silently never firing, with zero evidence why): every one of these
    // sinks used to be [Conditional("DEBUG")], which the C# compiler strips at every CALL SITE
    // in a Release build - i.e. in the actual shipped/installed exe the user runs day to day,
    // `WindowsToastSender.SendAsync`'s catch block calling `InteractionLogger.Fault(...)` on a
    // failed toast delivery compiled away to nothing. Any real failure (COM registration error,
    // notifications disabled for the app, etc.) was therefore guaranteed to be invisible outside
    // a DEBUG build, which is exactly why this bug went unnoticed "since day one". Logging itself
    // stays best-effort/never-throws (see the try/catch in Write), so keeping it live in Release
    // carries no crash risk - only the (negligible) cost of appending a line to a local file.
    public static void Mark(PlainString checkpoint, PlainString variant, object? data = null)
        => Write("MARK", checkpoint.Value, variant.Value, data, exception: null);

    /// <summary>Logs the start of a traced command/handler invocation. See <see cref="TraceInteractionAttribute"/>.</summary>
    public static void Enter(PlainString interactionName, object? parameters = null)
        => Write("ENTER", interactionName.Value, variant: null, parameters, exception: null);

    /// <summary>
    /// Opt-in (`MOSTAQLK_DIAG_NET=1`) record of every outbound site request. "A disabled platform
    /// makes zero network requests" is a claim about the network, not about a UI state, so the only
    /// honest proof is a log line at the one place the bytes leave the process — and it must be
    /// present in a Release/published build, which is why this is an environment flag rather than
    /// a DEBUG-only call. Off by default: it would fire on every asset download.
    /// </summary>
    public static void Request(PlainString source, PlainString method, PlainString url, PlainInt? status = null)
    {
        if (!NetDiagEnabled)
        {
            return;
        }

        Write("NET", "Http.Request", variant: null, new { source = source.Value, method = method.Value, url = url.Value, status = status?.Value }, exception: null);
    }

    private static bool NetDiagEnabled =>
        string.Equals(MostaqlK.Core.Environment.ProcessEnvironment.Get("MOSTAQLK_DIAG_NET"), "1", StringComparison.Ordinal)
        && MostaqlK.Core.Environment.EnvironmentShorthands.CanUseDevShortcuts();

    /// <summary>Logs the successful completion of a traced command/handler invocation.</summary>
    public static void Exit(PlainString interactionName, object? result = null)
        => Write("EXIT", interactionName.Value, variant: null, result, exception: null);

    /// <summary>
    /// THE seam that makes a CAUGHT exception reach telemetry. Set once by
    /// <c>CrashReporter.RegisterGlobalHandlers()</c>; null in headless harnesses, so this class
    /// keeps zero Sentry references (it is linked into ParserTests/CrashPathTests).
    /// The local FAULT line below is written FIRST and unconditionally — the worst outcome of any
    /// observer failure is "not forwarded yet", never "invisible" (the exact lesson of the
    /// swallowed IterationCount throw that fed the dev69→dev70 crash loop).
    /// </summary>
    public static Action<string, Exception, object?>? FaultObserver { get; set; }

    [ThreadStatic]
    private static bool _inFaultObserver;

    /// <summary>Logs an exception thrown/caught during a traced command/handler invocation.</summary>
    public static void Fault(PlainString interactionName, Exception exception, object? data = null)
    {
        Write("FAULT", interactionName.Value, variant: null, data, exception);

        var observer = FaultObserver;
        if (observer is null || _inFaultObserver)
        {
            return;
        }

        _inFaultObserver = true;
        try
        {
            observer(interactionName.Value, exception, data);
        }
        catch
        {
            // A reporting observer must never become the crash it is reporting.
        }
        finally
        {
            _inFaultObserver = false;
        }
    }

    /// <summary>
    /// The sibling of <see cref="FaultObserver"/> for <see cref="Failure"/>: a domain error that is
    /// observed and not propagated also reaches telemetry, deduped by <c>error.Code</c> — a
    /// permanent 403 on every poll becomes ONE budgeted signal instead of local-only silence.
    /// Same rule as the fault funnel: the local ERROR line is written first and unconditionally.
    /// </summary>
    public static Action<string, MostaqlK.Core.DomainError, object?>? FailureObserver { get; set; }

    /// <summary>
    /// Logs a failing <see cref="MostaqlK.Core.Result{T}"/>. This sink did not exist before, which
    /// is exactly how a hard, permanent failure (the listing endpoint answering 403 on every single
    /// poll cycle) could stay completely invisible: <see cref="MostaqlK.Core.DomainError"/> values
    /// were constructed faithfully and then dropped on the floor, and only *exceptions* had
    /// anywhere to go. Any code that observes <c>Result.IsError.Value</c> and does not propagate it to a
    /// caller must report it here.
    /// </summary>
    public static void Failure(PlainString checkpoint, MostaqlK.Core.DomainError error, object? data = null)
    {
        Write(
            "ERROR",
            checkpoint.Value,
            variant: error.Code.Value,
            data: new
            {
                Code = error.Code.Value,
                InternalMessage = error.InternalMessage.Value,
                ExternalMessage = error.ExternalMessage.Value,
                FixMessage = error.FixMessage?.Value,
                Detail = data,
            },
            exception: error.Cause);

        var observer = FailureObserver;
        if (observer is null || _inFaultObserver)
        {
            return;
        }

        _inFaultObserver = true;
        try
        {
            observer(checkpoint.Value, error, data);
        }
        catch
        {
            // A reporting observer must never become the crash it is reporting.
        }
        finally
        {
            _inFaultObserver = false;
        }
    }

    /// <summary>Absolute path of the rolling diagnostics log file, for tests to read/tail.</summary>
    public static string LogFilePath_ForTests => LogFilePath.Value;

    private static void Write(string kind, string checkpoint, string? variant, object? data, Exception? exception)
    {
        try
        {
            var entry = new StringBuilder()
                .Append(DateTimeOffset.Now.ToString("O"))
                // The pid is part of the line because every instance of a channel shares this file:
                // without it, a second process (a toast-activated launch, a leftover from a harness
                // run) interleaves marks that look like the primary's, and a crash in one becomes
                // unattributable after the fact.
                .Append(" | pid=").Append(Environment.ProcessId)
                .Append(" | ").Append(kind)
                .Append(" | ").Append(checkpoint);

            if (variant is not null)
            {
                entry.Append(" | variant=").Append(variant);
            }

            if (data is not null)
            {
                entry.Append(" | data=").Append(SafeSerialize(data));
            }

            if (exception is not null)
            {
                entry.Append(" | exception=").Append(exception.GetType().Name)
                     .Append(": ").Append(exception.Message);
            }

            entry.Append(Environment.NewLine);

            lock (Gate)
            {
                var logFilePath = LogFilePath.Value;
                AppendLine(PlainString.From(logFilePath), PlainString.From(entry.ToString()));
            }
        }
        catch
        {
            // Diagnostics must never crash the app/tests they are trying to help debug.
        }
    }

    internal static void AppendLine(PlainString logFilePath, PlainString line)
    {
        var path = logFilePath.Value;
        var text = line.Value;
        text = BoundLine(text);
        var incomingBytes = Encoding.UTF8.GetByteCount(text);
        RotateIfNeeded(path, incomingBytes);

        var logDir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(logDir) && !Directory.Exists(logDir))
        {
            Directory.CreateDirectory(logDir);
        }

        File.AppendAllText(path, text, Encoding.UTF8);
    }

    private static string BoundLine(string line)
    {
        const string suffix = "...<truncated>";
        if (Encoding.UTF8.GetByteCount(line) <= MaximumLogFileBytes)
        {
            return line;
        }

        var low = 0;
        var high = line.Length;
        while (low < high)
        {
            var middle = low + ((high - low) / 2);
            if (Encoding.UTF8.GetByteCount(line[..middle]) + Encoding.UTF8.GetByteCount(suffix) <= MaximumLogFileBytes)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return line[..Math.Max(0, low - 1)] + suffix;
    }

    private static void RotateIfNeeded(string logFilePath, long incomingBytes)
    {
        var info = new FileInfo(logFilePath);
        if (!info.Exists || info.Length + incomingBytes <= MaximumLogFileBytes)
        {
            return;
        }

        for (var index = RetainedLogFiles; index >= 1; index--)
        {
            var source = index == 1 ? logFilePath : $"{logFilePath}.{index - 1}";
            var destination = $"{logFilePath}.{index}";
            if (File.Exists(source))
            {
                File.Move(source, destination, overwrite: true);
            }
        }
    }

    private static string SafeSerialize(object data)
    {
        try
        {
            var serialized = JsonSerializer.Serialize(data);
            return serialized.Length <= MaxSerializedDataChars
                ? serialized
                : serialized[..MaxSerializedDataChars] + "...<truncated>";
        }
        catch
        {
            var fallback = data.ToString() ?? "<unserializable>";
            return fallback.Length <= MaxSerializedDataChars
                ? fallback
                : fallback[..MaxSerializedDataChars] + "...<truncated>";
        }
    }
}
