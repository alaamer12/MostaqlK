using MostaqlK.Core;
using MostaqlK.Core.Capabilities;
using MostaqlK.Core.Sources;
using MostaqlK.Telegram.Core;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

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

    /// <summary>
    /// Sends a text message (HTML parse mode) with mixed callback and inline URL buttons.
    /// Default implementation delegates callback cells to <see cref="SendMessageAsync"/> so
    /// minimal fakes continue compiling without edits.
    /// </summary>
    public Task<TelegramTransportResult<TelegramMessageId>> SendMessageWithButtonsAsync(
        TelegramChatId chatId,
        string htmlText,
        IReadOnlyList<IReadOnlyList<InlineButtonCell>>? keyboard,
        CancellationToken cancellationToken)
    {
        var fallback = keyboard?
            .Select(row => (IReadOnlyList<(string Label, TelegramCallbackData CallbackData)>)row
                .Where(c => c.CallbackData is not null)
                .Select(c => (c.Label.Value, c.CallbackData!.Value))
                .ToArray())
            .Where(row => row.Count > 0)
            .ToArray();
        return SendMessageAsync(chatId, htmlText, fallback is { Length: > 0 } ? fallback : null, cancellationToken);
    }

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
/// Transport outcome composed over single-origin <see cref="Result{T}"/>, carrying
/// Telegram's optional <see cref="RetryAfterSeconds"/> hint for 429 pacing.
/// </summary>
public sealed record TelegramTransportResult<T>(
    Result<T> Outcome,
    int? RetryAfterSeconds = null)
{
    public TelegramTransportResult(bool success, T? value, DomainError? error, int? retryAfterSeconds = null)
        : this(
            success ? Result<T>.Ok(value!) : Result<T>.Err(error ?? TelegramErrors.TransportTransient()),
            retryAfterSeconds)
    {
    }

    public bool Success => Outcome.IsOk.Value;
    public T? Value => Outcome.IsOk.Value ? Outcome.Value : default;
    public DomainError? Error => Outcome.IsError.Value ? Outcome.Error : null;

    public static TelegramTransportResult<T> Ok(T value) => new(Result<T>.Ok(value));
    public static TelegramTransportResult<T> Fail(DomainError error, int? retryAfterSeconds = null) =>
        new(Result<T>.Err(error), retryAfterSeconds);
}

/// <summary>Platform API v1 read/write client (consumer key auth).</summary>
public interface IPlatformApiClient
{
    /// <summary>Fetches one page of enriched projects; NotFound = API disabled (TG-005).</summary>
    public Task<PlatformApiResult<ProjectPage>> FetchProjectsPageAsync(
        string? pageToken,
        string? filter,
        CancellationToken cancellationToken);

    /// <summary>Fetches the consumer-visible source descriptors.</summary>
    public Task<PlatformApiResult<SourceList>> FetchSourcesAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Fetches one page of a saved query's attributed project feed
    /// (<c>GET /api/v1/queries/{queryId}/projects</c>).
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

    /// <summary>Registers a saved-search query (<c>POST /api/v1/queries</c>).</summary>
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

    /// <summary>
    /// Records an upgrade intent (<c>POST /api/v1/access/upgrade-intents</c>) triggered by
    /// a <see cref="BotCallbackKind.Upgrade"/> inline button.
    /// </summary>
    public Task<PlatformApiResult<bool>> RecordUpgradeIntentAsync(
        TelegramChatId chatId,
        UpgradeActionKey actionKey,
        string idempotencyKey,
        CancellationToken cancellationToken) =>
        Task.FromResult(PlatformApiResult<bool>.Fail(TelegramErrors.PlatformApiDisabled(), notFound: true));
}

/// <summary>
/// Platform API outcome composed over single-origin <see cref="Result{T}"/>.
/// <see cref="NotFound"/> marks TG-005 (flag OFF / missing resource);
/// <see cref="NotModified"/> marks HTTP 304 ETag cache hits.
/// </summary>
public sealed record PlatformApiResult<T>(
    Result<T> Outcome,
    bool NotFound = false,
    bool NotModified = false)
{
    public PlatformApiResult(bool success, T? value, DomainError? error, bool notFound = false, bool notModified = false)
        : this(
            success ? Result<T>.Ok(value!) : Result<T>.Err(error ?? TelegramErrors.PlatformApiTransient()),
            notFound,
            notModified)
    {
    }

    public bool Success => Outcome.IsOk.Value;
    public T? Value => Outcome.IsOk.Value ? Outcome.Value : default;
    public DomainError? Error => Outcome.IsError.Value ? Outcome.Error : null;

    public static PlatformApiResult<T> Ok(T value) => new(Result<T>.Ok(value));
    public static PlatformApiResult<T> Fail(DomainError error, bool notFound = false) =>
        new(Result<T>.Err(error), notFound);
    public static PlatformApiResult<T> CacheHit(T value) =>
        new(Result<T>.Ok(value), NotFound: false, NotModified: true);
}

/// <summary>One page of the projects feed.</summary>
public sealed record ProjectPage(IReadOnlyList<CachedProject> Projects, string NextPageToken);

/// <summary>Source descriptor projection (mirrors GET /sources) using shared Brands.</summary>
public sealed record SourceDescriptorDto(
    SourceId SourceId,
    NonEmptyString DisplayName,
    CurrencyIso CurrencyIso,
    CurrencyPlacement CurrencyPlacement,
    /// <summary>/fc capability map emitted by the admin (capability id → availability); null when absent.</summary>
    IReadOnlyDictionary<CapabilityId, CapabilityAvailability>? Capabilities = null,
    PlainString? DisplayNameEn = null,
    CanonicalProjectUrlPattern? CanonicalUrlPattern = null);

public sealed record SourceList(IReadOnlyList<SourceDescriptorDto> Sources);

/// <summary>Category projection (mirrors GET /categories or /skills).</summary>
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

    /// <summary>Enqueues pending deliveries for a whole page of projects in one atomic write batch.</summary>
    public async Task<int> EnqueueMatchesBatchAsync(
        IReadOnlyList<CachedProject> projects, CancellationToken cancellationToken)
    {
        var total = 0;
        foreach (var project in projects)
        {
            total += await EnqueueMatchesAsync(project, cancellationToken).ConfigureAwait(false);
        }

        return total;
    }

    /// <summary>Enqueues pending deliveries for every active subscriber HOLDING <paramref name="queryId"/>.</summary>
    public Task<int> EnqueueQueryMatchesAsync(CachedProject project, string queryId, CancellationToken cancellationToken);

    /// <summary>Enqueues pending query deliveries for a whole page of projects in one atomic write batch.</summary>
    public async Task<int> EnqueueQueryMatchesBatchAsync(
        IReadOnlyList<CachedProject> projects, string queryId, CancellationToken cancellationToken)
    {
        var total = 0;
        foreach (var project in projects)
        {
            total += await EnqueueQueryMatchesAsync(project, queryId, cancellationToken).ConfigureAwait(false);
        }

        return total;
    }

    /// <summary>Claims due rows up to <paramref name="limit"/>, marking them in-flight.</summary>
    public Task<IReadOnlyList<DeliveryRow>> ClaimDueAsync(int limit, CancellationToken cancellationToken);

    public Task MarkSentAsync(TelegramChatId chatId, SourceId sourceId, string siteProjectId, TelegramMessageId telegramMessageId, CancellationToken cancellationToken);
    public Task MarkRetryableAsync(TelegramChatId chatId, SourceId sourceId, string siteProjectId, int attemptCount, DateTimeOffset nextRetryAtUtc, string? errorCode, CancellationToken cancellationToken);
    public Task MarkPermanentAsync(TelegramChatId chatId, SourceId sourceId, string siteProjectId, int attemptCount, string? errorCode, CancellationToken cancellationToken);
}

/// <summary>/fc seam: resolves per-source field support and display names for alert rendering.</summary>
public interface IFieldSupportResolver
{
    /// <summary>Support level for every <see cref="TelegramProjectField"/> on <paramref name="sourceId"/>.</summary>
    public IReadOnlyDictionary<TelegramProjectField, FieldSupport> ForSource(SourceId sourceId);

    /// <summary>Refreshes the remote /fc capability snapshot when stale; called once per delivery cycle.</summary>
    public Task RefreshAsync(CancellationToken cancellationToken);

    /// <summary>Returns the cached localized display name for <paramref name="sourceId"/>, or null if unknown.</summary>
    public PlainString? SourceDisplayName(SourceId sourceId, LanguageTag languageTag) => null;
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

    /// <summary>Clears the stored cursor (e.g. after expired-token 400). Default saves empty string.</summary>
    public Task ResetTokenAsync(string feedName, CancellationToken cancellationToken) =>
        SaveTokenAsync(feedName, string.Empty, cancellationToken);
}

/// <summary>Saved-search persistence seam (telegram_subscriber_queries).</summary>
public interface ISubscriberQueryRepository
{
    public Task<IReadOnlyList<SavedQueryRef>> ListAsync(TelegramChatId chatId, CancellationToken cancellationToken);
    public Task<IReadOnlyList<string>> ListDistinctQueryIdsAsync(CancellationToken cancellationToken);
    public Task<IReadOnlyList<SubscriberSnapshot>> ListSubscribersAsync(string queryId, CancellationToken cancellationToken);
    public Task<bool> AddAsync(TelegramChatId chatId, SavedQueryRef query, CancellationToken cancellationToken);
    public Task<bool> RemoveAsync(TelegramChatId chatId, string queryId, CancellationToken cancellationToken);
    public Task<int> RemoveAllForQueryAsync(string queryId, CancellationToken cancellationToken);
    public Task<int> CountAsync(TelegramChatId chatId, CancellationToken cancellationToken);
}

/// <summary>One subscriber↔query link row (telegram_subscriber_queries).</summary>
public sealed record SavedQueryRef(string QueryId, SourceId SourceId, string QueryText);
