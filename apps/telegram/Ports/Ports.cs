using MostaqlK.Core;
using MostaqlK.Telegram.Core;
using MostaqlK.Types.Brands;

namespace MostaqlK.Telegram.Ports;

/// <summary>
/// Transport seam over the Telegram Bot API — the ONLY boundary the bot uses to talk to
/// Telegram. <c>TelegramBotAdapter</c> (Infrastructure) is the sole implementer importing
/// Telegram.Bot; tests inject fakes. All methods return <see cref="TelegramTransportResult{T}"/>
/// so TG-002/TG-003 map cleanly and Retry-After survives the boundary.
/// </summary>
public interface ITelegramTransport
{
    /// <summary>Sends a text message (HTML parse mode) with an optional inline keyboard.</summary>
    Task<TelegramTransportResult<TelegramMessageId>> SendMessageAsync(
        TelegramChatId chatId,
        string htmlText,
        IReadOnlyList<IReadOnlyList<(string Label, TelegramCallbackData CallbackData)>>? keyboard,
        CancellationToken cancellationToken);

    /// <summary>Edits an existing message's text/keyboard in place (onboarding UX).</summary>
    Task<TelegramTransportResult<bool>> EditMessageAsync(
        TelegramChatId chatId,
        TelegramMessageId messageId,
        string htmlText,
        IReadOnlyList<IReadOnlyList<(string Label, TelegramCallbackData CallbackData)>>? keyboard,
        CancellationToken cancellationToken);

    /// <summary>Acknowledges a callback query so the client spinner stops.</summary>
    Task AnswerCallbackAsync(string callbackQueryId, CancellationToken cancellationToken);

    /// <summary>
    /// Registers the bot's command menu (Bot API <c>setMyCommands</c>) for one
    /// language scope; <paramref name="languageCode"/> null registers the default
    /// scope other locales fall back to.
    /// </summary>
    Task<TelegramTransportResult<bool>> SetMyCommandsAsync(
        IReadOnlyList<BotCommandSpec> commands,
        string? languageCode,
        CancellationToken cancellationToken);

    /// <summary>Long-polls for updates; returns an empty batch on timeout, throws on transport failure.</summary>
    Task<IReadOnlyList<TelegramUpdate>> GetUpdatesAsync(long offset, int timeoutSeconds, CancellationToken cancellationToken);
}

/// <summary>One command-menu entry: wire name + localized description (setMyCommands).</summary>
public sealed record BotCommandSpec(string Name, string Description);

/// <summary>A normalized inbound update — transport-agnostic; brands enforced at the boundary.</summary>
public sealed record TelegramUpdate(
    long UpdateId,
    TelegramChatId? ChatId,
    string? DisplayName,
    string? Command,
    TelegramCallbackData? CallbackData,
    string? Text,
    string? CallbackQueryId,
    TelegramMessageId? MessageId);

/// <summary>
/// Transport outcome: value + optional typed error + retry hint. Mirrors the
/// <see cref="Result{T}"/> contract but carries <see cref="RetryAfterSeconds"/> —
/// Telegram's 429 hint cannot be expressed on <see cref="DomainError"/>.
/// </summary>
public sealed record TelegramTransportResult<T>(
    bool Success,
    T? Value,
    DomainError? Error,
    int? RetryAfterSeconds = null);

/// <summary>Platform API v1 read client (consumer key auth).</summary>
public interface IPlatformApiClient
{
    /// <summary>Fetches one page of enriched projects; null page = API disabled (TG-005).</summary>
    Task<PlatformApiResult<ProjectPage>> FetchProjectsPageAsync(
        string? pageToken,
        string? filter,
        CancellationToken cancellationToken);

    /// <summary>Fetches the consumer-visible source descriptors.</summary>
    Task<PlatformApiResult<SourceList>> FetchSourcesAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Fetches the subscription vocabulary — feed skill names that project
    /// <c>skills</c>/<c>categorySlug</c> values are drawn from (matchable by construction).
    /// </summary>
    Task<PlatformApiResult<CategoryList>> FetchCategoriesAsync(CancellationToken cancellationToken);
}

/// <summary>API result: payload or a typed TG error; NotFound marks TG-005 (flag OFF).</summary>
public sealed record PlatformApiResult<T>(bool Success, T? Value, DomainError? Error, bool NotFound = false);

/// <summary>One page of the projects feed.</summary>
public sealed record ProjectPage(IReadOnlyList<CachedProject> Projects, string NextPageToken);

/// <summary>Source descriptor projection (mirrors GET /sources).</summary>
public sealed record SourceDescriptorDto(
    SourceId SourceId,
    string DisplayName,
    string CurrencyIso,
    string CurrencyPlacement);

public sealed record SourceList(IReadOnlyList<SourceDescriptorDto> Sources);

/// <summary>Category projection (mirrors GET /categories).</summary>
public sealed record CategoryDto(string Slug, string LabelAr, string LabelEn);

public sealed record CategoryList(IReadOnlyList<CategoryDto> Categories);

/// <summary>Subscriber persistence seam (telegram.sv1.db).</summary>
public interface ISubscriberRepository
{
    Task<SubscriberSnapshot?> GetAsync(TelegramChatId chatId, CancellationToken cancellationToken);
    Task SaveAsync(SubscriberSnapshot subscriber, CancellationToken cancellationToken);
    Task<IReadOnlyList<SubscriberSnapshot>> ListActiveAsync(CancellationToken cancellationToken);
    Task MarkBlockedAsync(TelegramChatId chatId, CancellationToken cancellationToken);
}

/// <summary>Cached-project persistence seam (telegram_cached_projects).</summary>
public interface ICachedProjectRepository
{
    Task UpsertProjectsAsync(IReadOnlyList<CachedProject> projects, CancellationToken cancellationToken);
}

/// <summary>Delivery ledger seam — atomic enqueue + claim + outcome recording.</summary>
public interface IDeliveryLedgerRepository
{
    /// <summary>Enqueues pending deliveries for every active subscriber matching the project.</summary>
    Task<int> EnqueueMatchesAsync(CachedProject project, CancellationToken cancellationToken);

    /// <summary>Claims due rows up to <paramref name="limit"/>, marking them in-flight.</summary>
    Task<IReadOnlyList<DeliveryRow>> ClaimDueAsync(int limit, CancellationToken cancellationToken);

    Task MarkSentAsync(TelegramChatId chatId, SourceId sourceId, string siteProjectId, TelegramMessageId telegramMessageId, CancellationToken cancellationToken);
    Task MarkRetryableAsync(TelegramChatId chatId, SourceId sourceId, string siteProjectId, int attemptCount, DateTimeOffset nextRetryAtUtc, string? errorCode, CancellationToken cancellationToken);
    Task MarkPermanentAsync(TelegramChatId chatId, SourceId sourceId, string siteProjectId, int attemptCount, string? errorCode, CancellationToken cancellationToken);
}

/// <summary>
/// /fc seam: resolves per-source field support for alert rendering. Implemented in
/// Application over <c>CapabilityEvaluator</c> + the registered source descriptors —
/// the ledger never stores support levels (they are derived, not state).
/// </summary>
public interface IFieldSupportResolver
{
    /// <summary>Support level for every <see cref="TelegramProjectField"/> on <paramref name="sourceId"/>.</summary>
    IReadOnlyDictionary<TelegramProjectField, FieldSupport> ForSource(SourceId sourceId);
}

/// <summary>A claimed ledger row joined to its cached project + subscriber language.</summary>
public sealed record DeliveryRow(
    TelegramChatId ChatId,
    SourceId SourceId,
    string SiteProjectId,
    int AttemptCount,
    CachedProject Project,
    LanguageTag LanguageTag);

/// <summary>Feed cursor seam — the opaque pageToken per feed name.</summary>
public interface IFeedCursorRepository
{
    Task<string?> GetTokenAsync(string feedName, CancellationToken cancellationToken);
    Task SaveTokenAsync(string feedName, string token, CancellationToken cancellationToken);
}
