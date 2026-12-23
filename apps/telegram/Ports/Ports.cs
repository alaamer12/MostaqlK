using MostaqlK.Core;
using MostaqlK.Telegram.Core;

namespace MostaqlK.Telegram.Ports;

/// <summary>
/// Transport seam over the Telegram Bot API — the ONLY boundary the bot uses to talk to
/// Telegram. <c>TelegramBotAdapter</c> (Infrastructure) is the sole implementer importing
/// Telegram.Bot; tests inject fakes. All methods return <see cref="Result{T}"/>-style outcomes
/// via <see cref="TelegramTransportResult"/> so TG-002/TG-003 map cleanly.
/// </summary>
public interface ITelegramTransport
{
    /// <summary>Sends a text message (HTML parse mode) with an optional inline keyboard.</summary>
    Task<TelegramTransportResult<long>> SendMessageAsync(
        long chatId,
        string htmlText,
        IReadOnlyList<IReadOnlyList<(string Label, string CallbackData)>>? keyboard,
        CancellationToken cancellationToken);

    /// <summary>Edits an existing message's text/keyboard in place (onboarding UX).</summary>
    Task<TelegramTransportResult<bool>> EditMessageAsync(
        long chatId,
        long messageId,
        string htmlText,
        IReadOnlyList<IReadOnlyList<(string Label, string CallbackData)>>? keyboard,
        CancellationToken cancellationToken);

    /// <summary>Acknowledges a callback query so the client spinner stops.</summary>
    Task AnswerCallbackAsync(string callbackQueryId, CancellationToken cancellationToken);

    /// <summary>Long-polls for updates; returns an empty batch on timeout.</summary>
    Task<IReadOnlyList<TelegramUpdate>> GetUpdatesAsync(long offset, int timeoutSeconds, CancellationToken cancellationToken);
}

/// <summary>A normalized inbound update — transport-agnostic.</summary>
public sealed record TelegramUpdate(
    long UpdateId,
    long? ChatId,
    string? DisplayName,
    string? Command,
    string? CallbackData,
    string? Text,
    string? CallbackQueryId,
    long? MessageId);

/// <summary>Transport outcome: value + optional typed error + retry hint.</summary>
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

    /// <summary>Fetches canonical categories.</summary>
    Task<PlatformApiResult<CategoryList>> FetchCategoriesAsync(CancellationToken cancellationToken);
}

/// <summary>API result: payload or a typed TG error.</summary>
public sealed record PlatformApiResult<T>(bool Success, T? Value, DomainError? Error, bool NotFound = false);

/// <summary>One page of the projects feed.</summary>
public sealed record ProjectPage(IReadOnlyList<CachedProject> Projects, string NextPageToken);

/// <summary>Source descriptor projection (mirrors GET /sources).</summary>
public sealed record SourceDescriptorDto(
    string SourceId,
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
    Task<SubscriberSnapshot?> GetAsync(long chatId, CancellationToken cancellationToken);
    Task SaveAsync(SubscriberSnapshot subscriber, CancellationToken cancellationToken);
    Task<IReadOnlyList<SubscriberSnapshot>> ListActiveAsync(CancellationToken cancellationToken);
    Task MarkBlockedAsync(long chatId, CancellationToken cancellationToken);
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

    Task MarkSentAsync(long chatId, string sourceId, string siteProjectId, long telegramMessageId, CancellationToken cancellationToken);
    Task MarkRetryableAsync(long chatId, string sourceId, string siteProjectId, int attemptCount, DateTimeOffset nextRetryAtUtc, string? errorCode, CancellationToken cancellationToken);
    Task MarkPermanentAsync(long chatId, string sourceId, string siteProjectId, int attemptCount, string? errorCode, CancellationToken cancellationToken);
}

/// <summary>A claimed ledger row joined to its cached project + subscriber prefs.</summary>
public sealed record DeliveryRow(
    long ChatId,
    string SourceId,
    string SiteProjectId,
    int AttemptCount,
    CachedProject Project,
    string LanguageTag,
    IReadOnlyDictionary<string, FieldSupport> FieldSupport);

/// <summary>Feed cursor seam — the opaque pageToken per feed name.</summary>
public interface IFeedCursorRepository
{
    Task<string?> GetTokenAsync(string feedName, CancellationToken cancellationToken);
    Task SaveTokenAsync(string feedName, string token, CancellationToken cancellationToken);
}
