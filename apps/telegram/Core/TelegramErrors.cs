using MostaqlK.Core;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Telegram.Core;

/// <summary>
/// Single-origin Telegram bot error codes (TG-001..TG-012, contract §6.2). Every expected
/// failure returns a <see cref="DomainError"/> through these factories — never thrown,
/// never stringly-typed. Throw contract reserved for startup config and schema faults.
/// </summary>
public static class TelegramErrors
{
    // Single-origin wire codes — persisted on ledger rows and compared by callers.
    public const string CodeInvalidCallback = "TG-001";
    public const string CodeRateLimited = "TG-002";
    public const string CodeBlocked = "TG-003";
    public const string CodePlatformTransient = "TG-004";
    public const string CodePlatformDisabled = "TG-005";
    public const string CodePlatformBadRequest = "TG-006";
    public const string CodeMessageTooLarge = "TG-007";
    public const string CodeSignupsPaused = "TG-008";
    public const string CodeStoreBusy = "TG-009";
    public const string CodeUnknownInput = "TG-010";
    public const string CodeTransportTransient = "TG-011";
    public const string CodeQueryRejected = "TG-012";

    /// <summary>True when <paramref name="error"/> is the TG-003 blocked-bot outcome.</summary>
    public static PlainBool IsBlocked(DomainError? error) =>
        PlainBool.From(string.Equals(error?.Code.Value, CodeBlocked, StringComparison.Ordinal));

    private static DomainError Make(string code, string message, string fix, Exception? cause = null) =>
        new(
            NonEmptyString.From(PlainString.From(code)),
            NonEmptyString.From(PlainString.From(message)),
            NonEmptyString.From(PlainString.From(message)),
            NonEmptyString.From(PlainString.From(fix)),
            Cause: cause);

    /// <summary>TG-001 — invalid or oversized callback_data payload.</summary>
    public static DomainError InvalidCallback() =>
        Make(CodeInvalidCallback, "The callback payload is invalid or oversized.", "Ask the user to retry the action.");

    /// <summary>TG-002 — Telegram returned 429; honor Retry-After.</summary>
    public static DomainError TelegramRateLimited(Exception? cause = null) =>
        Make(CodeRateLimited, "Telegram rate limit hit.", "Retry after the server-provided delay.", cause);

    /// <summary>TG-003 — Telegram returned 403: the user blocked the bot.</summary>
    public static DomainError TelegramBlocked(Exception? cause = null) =>
        Make(CodeBlocked, "The user blocked the bot.", "Mark the subscriber blocked; stop deliveries.", cause);

    /// <summary>TG-004 — Platform API transient failure (timeout, 5xx, network).</summary>
    public static DomainError PlatformApiTransient(Exception? cause = null) =>
        Make(CodePlatformTransient, "The Platform API is temporarily unavailable.", "Retry with backoff; keep the feed cursor.", cause);

    /// <summary>TG-005 — Platform API 404: platform.api_v1 flag is OFF.</summary>
    public static DomainError PlatformApiDisabled() =>
        Make(CodePlatformDisabled, "The Platform API is disabled.", "Check the platform.api_v1 feature flag.");

    /// <summary>TG-006 — Platform API 400: bad token or contract drift.</summary>
    public static DomainError PlatformApiBadRequest() =>
        Make(CodePlatformBadRequest, "The Platform API rejected the request.", "Verify the page token and API contract version.");

    /// <summary>TG-007 — rendered card exceeded 4096 UTF-16 units even after truncation.</summary>
    public static DomainError MessageTooLarge() =>
        Make(CodeMessageTooLarge, "The rendered message exceeded the Telegram size cap.", "Use the compact alert profile.");

    /// <summary>TG-008 — new signups paused by telegram.new_signups flag.</summary>
    public static DomainError SignupsPaused() =>
        Make(CodeSignupsPaused, "New sign-ups are currently paused.", "Retry later or contact the operator.");

    /// <summary>TG-009 — SQLite busy or write failure on telegram.sv1.db.</summary>
    public static DomainError StoreBusy(Exception? cause = null) =>
        Make(CodeStoreBusy, "The local store is busy.", "Retry after the busy timeout; check WAL health.", cause);

    /// <summary>Startup failure: bot token missing (throw contract, not a DomainError).</summary>
    public static InvalidOperationException MissingBotToken() =>
        new("MOSTAQLK_TG_BOT_TOKEN is not set — the bot cannot start without a BotFather token.");

    /// <summary>TG-010 — unrecognized command or input shape.</summary>
    public static DomainError UnknownInput() =>
        Make(CodeUnknownInput, "The input was not recognized.", "Show the help text.");

    /// <summary>TG-011 — Telegram Bot API transport failure (timeout, network, non-API exception).</summary>
    public static DomainError TransportTransient(Exception? cause = null) =>
        Make(CodeTransportTransient, "The Telegram Bot API is temporarily unavailable.", "Retry with backoff.", cause);

    /// <summary>TG-012 — Platform API 422: the source's own listing rejected the saved query.</summary>
    public static DomainError QueryRejected() =>
        Make(CodeQueryRejected, "The source rejected the saved query.", "Ask the user to fix the URL or parameters and retry.");
}
