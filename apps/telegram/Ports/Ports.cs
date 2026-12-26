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
    public Task<TelegramTransportResult<TelegramMessageId>> SendMessageAsync(
        TelegramChatId chatId,
        string htmlText,
        IReadOnlyList<IReadOnlyList<(string Label, TelegramCallbackData CallbackData)>>? keyboard,
        CancellationToken cancellationToken);

    /// <summary>Edits an existing message's text/keyboard in place (onboarding UX).</summary>
    public Task<TelegramTransportResult<bool>> EditMessageAsync(
        TelegramChatId chatId,
        TelegramMessageId messageId,
        string htmlText,
        IReadOnlyList<IReadOnlyList<(string Label, TelegramCallbackData CallbackData)>>? keyboard,
        CancellationToken cancellationToken);

    /// <summary>Acknowledges a callback query so the client spinner stops.</summary>
    public Task AnswerCallbackAsync(string callbackQueryId, CancellationToken cancellationToken);

    /// <summary>
    /// Registers the bot's command menu (Bot API <c>setMyCommands</c>) for one
    /// language scope; <paramref name="languageCode"/> null registers the default
    /// scope other locales fall back to.
    /// </summary>
    public Task<TelegramTransportResult<bool>> SetMyCommandsAsync(
        IReadOnlyList<BotCommandSpec> commands,
        string? languageCode,
        CancellationToken cancellationToken);

    /// <summary>Long-polls for updates; returns an empty batch on timeout, throws on transport failure.</summary>
    public Task<IReadOnlyList<TelegramUpdate>> GetUpdatesAsync(long offset, int timeoutSeconds, CancellationToken cancellationToken);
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
    public Task<PlatformApiResult<ProjectPage>> FetchProjectsPageAsync(
        string? pageToken,
        string? filter,
        CancellationToken cancellationToken);

    /// <summary>Fetches the consumer-visible source descriptors.</summary>
    public Task<PlatformApiResult<SourceList>> FetchSourcesAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Fetches one page of a saved query's attributed project feed
    /// (<c>GET /api/v1/queries/{queryId}/projects</c>) — the projects that query's listing
    /// surfaced and that reached the enriched feed. Same item shape as the global feed.
    /// </summary>
    public Task<PlatformApiResult<ProjectPage>> FetchQueryProjectsPageAsync(
        string queryId,
        string? pageToken,
        CancellationToken cancellationToken);

    /// <summary>
    /// Fetches the subscription vocabulary — feed skill names that project
    /// <c>skills</c>/<c>categorySlug</c> values are drawn from (matchable by construction).
    /// </summary>
    public Task<PlatformApiResult<CategoryList>> FetchCategoriesAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Registers a saved-search query (<c>POST /api/v1/queries</c>): the admin canonicalizes,
    /// dedups, and live-validates it once. Sends <paramref name="idempotencyKey"/> so retries
    /// never double-register; subscriber counting is a separate
    /// <see cref="AdjustQuerySubscribersAsync"/> call so re-saves never double-count.
    /// </summary>
    public Task<PlatformApiResult<SavedQueryRegistration>> RegisterQueryAsync(
        string text,
        string? sourceId,
        string idempotencyKey,
        CancellationToken cancellationToken);

    /// <summary>Adjusts a saved query's global subscriber count (<c>POST /api/v1/queries/{id}/subscribers</c>).</summary>
    public Task<PlatformApiResult<int>> AdjustQuerySubscribersAsync(
        string queryId,
        int delta,
        CancellationToken cancellationToken);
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
    string CurrencyPlacement,
    /// <summary>/fc capability map emitted by the admin (capability id → Full|Partial|Unavailable); null when absent.</summary>
    IReadOnlyDictionary<string, string>? Capabilities = null);

public sealed record SourceList(IReadOnlyList<SourceDescriptorDto> Sources);

/// <summary>Category projection (mirrors GET /categories).</summary>
public sealed record CategoryDto(string Slug, string LabelAr, string LabelEn);

public sealed record CategoryList(IReadOnlyList<CategoryDto> Categories);

/// <summary>Saved-query registration projection (mirrors POST /api/v1/queries).</summary>
public sealed record SavedQueryRegistration(
    string QueryId,
    string SourceId,
    string Query,
    string Status,
    int ProjectCount,
    int SubscriberCount,
    bool Validated,
    bool Cached);

/// <summary>Subscriber persistence seam (telegram.sv1.db).</summary>
public interface ISubscriberRepository
{
    public Task<SubscriberSnapshot?> GetAsync(TelegramChatId chatId, CancellationToken cancellationToken);
    public Task SaveAsync(SubscriberSnapshot subscriber, CancellationToken cancellationToken);
    public Task<IReadOnlyList<SubscriberSnapshot>> ListActiveAsync(CancellationToken cancellationToken);
    public Task MarkBlockedAsync(TelegramChatId chatId, CancellationToken cancellationToken);
}

/// <summary>Cached-project persistence seam (telegram_cached_projects).</summary>
public interface ICachedProjectRepository
{
    public Task UpsertProjectsAsync(IReadOnlyList<CachedProject> projects, CancellationToken cancellationToken);
}

/// <summary>Delivery ledger seam — atomic enqueue + claim + outcome recording.</summary>
public interface IDeliveryLedgerRepository
{
    /// <summary>Enqueues pending deliveries for every active subscriber matching the project.</summary>
    public Task<int> EnqueueMatchesAsync(CachedProject project, CancellationToken cancellationToken);

    /// <summary>
    /// Enqueues pending deliveries for every active subscriber HOLDING
    /// <paramref name="queryId"/> — saved-search alerts bypass source/category prefs because
    /// the query IS the filter. Ledger PK dedupes against pref-matched rows for the same project.
    /// </summary>
    public Task<int> EnqueueQueryMatchesAsync(CachedProject project, string queryId, CancellationToken cancellationToken);

    /// <summary>Claims due rows up to <paramref name="limit"/>, marking them in-flight.</summary>
    public Task<IReadOnlyList<DeliveryRow>> ClaimDueAsync(int limit, CancellationToken cancellationToken);

    public Task MarkSentAsync(TelegramChatId chatId, SourceId sourceId, string siteProjectId, TelegramMessageId telegramMessageId, CancellationToken cancellationToken);
    public Task MarkRetryableAsync(TelegramChatId chatId, SourceId sourceId, string siteProjectId, int attemptCount, DateTimeOffset nextRetryAtUtc, string? errorCode, CancellationToken cancellationToken);
    public Task MarkPermanentAsync(TelegramChatId chatId, SourceId sourceId, string siteProjectId, int attemptCount, string? errorCode, CancellationToken cancellationToken);
}

/// <summary>
/// /fc seam: resolves per-source field support for alert rendering. Implemented in
/// Application over <c>CapabilityEvaluator</c> + the registered source descriptors —
/// the ledger never stores support levels (they are derived, not state).
/// </summary>
public interface IFieldSupportResolver
{
    /// <summary>Support level for every <see cref="TelegramProjectField"/> on <paramref name="sourceId"/>.</summary>
    public IReadOnlyDictionary<TelegramProjectField, FieldSupport> ForSource(SourceId sourceId);

    /// <summary>Refreshes the remote /fc capability snapshot when stale; called once per delivery cycle.</summary>
    public Task RefreshAsync(CancellationToken cancellationToken);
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
    public Task<string?> GetTokenAsync(string feedName, CancellationToken cancellationToken);
    public Task SaveTokenAsync(string feedName, string token, CancellationToken cancellationToken);
}

/// <summary>
/// Saved-search persistence seam (telegram_subscriber_queries): which admin-side query ids
/// each subscriber follows. Query alerts bypass source/category prefs — the query IS the
/// filter — so this table is the only link between a chat and its saved searches.
/// </summary>
public interface ISubscriberQueryRepository
{
    /// <summary>Saved queries for one chat, oldest first.</summary>
    public Task<IReadOnlyList<SavedQueryRef>> ListAsync(TelegramChatId chatId, CancellationToken cancellationToken);

    /// <summary>Distinct query ids across ALL subscribers — the P2 per-query feed sync iterates these.</summary>
    public Task<IReadOnlyList<string>> ListDistinctQueryIdsAsync(CancellationToken cancellationToken);

    /// <summary>Active subscribers holding <paramref name="queryId"/> — the query-alert match set.</summary>
    public Task<IReadOnlyList<SubscriberSnapshot>> ListSubscribersAsync(string queryId, CancellationToken cancellationToken);

    /// <summary>Attaches a query to a subscriber; returns false when the link already existed.</summary>
    public Task<bool> AddAsync(TelegramChatId chatId, SavedQueryRef query, CancellationToken cancellationToken);

    /// <summary>Detaches a query; returns false when the row did not exist.</summary>
    public Task<bool> RemoveAsync(TelegramChatId chatId, string queryId, CancellationToken cancellationToken);

    /// <summary>
    /// Detaches <paramref name="queryId"/> from EVERY subscriber — used when the admin
    /// reports the query feed as gone (404) so dead links stop being polled forever.
    /// Returns the number of links removed.
    /// </summary>
    public Task<int> RemoveAllForQueryAsync(string queryId, CancellationToken cancellationToken);

    /// <summary>How many queries the subscriber already holds (cap enforcement).</summary>
    public Task<int> CountAsync(TelegramChatId chatId, CancellationToken cancellationToken);
}

/// <summary>One subscriber↔query link row (telegram_subscriber_queries).</summary>
public sealed record SavedQueryRef(string QueryId, SourceId SourceId, string QueryText);
