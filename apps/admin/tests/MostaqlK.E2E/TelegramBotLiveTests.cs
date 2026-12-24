using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using MostaqlK.TestSupport.Generators;

namespace MostaqlK.E2E;

[AttributeUsage(AttributeTargets.Method)]
public sealed class TelegramE2eFactAttribute : FactAttribute
{
    public TelegramE2eFactAttribute(
        [CallerFilePath] string? sourceFilePath = null,
        [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("MOSTAQLK_LIVE_INGESTION"), "1", StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("TG_E2E_EMULATOR_URL"))
            || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("TG_E2E_API_KEY")))
        {
            Skip = "Set MOSTAQLK_LIVE_INGESTION=1 plus TG_E2E_EMULATOR_URL and TG_E2E_API_KEY to run the Telegram bot E2E lane.";
        }
    }
}

/// <summary>
/// Live-lane E2E for the Telegram bot: a real <c>MostaqlK.Telegram</c> host polls a local
/// Bot API emulator while the admin host ingests mostaql/nafezly for real. The test drives
/// the full user session — /start → all-sources pick → all-skills pick → confirm —
/// then proves live-ingested projects reach the chat as alerts on EVERY subscribed
/// source. Orchestrated by tools/e2e-telegram.ps1.
/// </summary>
[Trait("Lane", "live")]
public sealed class TelegramBotLiveTests : IAsyncLifetime
{
    private const long DefaultChatId = 700001;

    // Query URLs both subscribers paste — chat1/chat2 deliberately share the mostaql
    // one so the run also proves global query dedup; chat3 carries the nafezly leg.
    // Hosts/paths come from UrlFixtureGenerator (TestDataLiteralGate: no inline URLs).
    private const string MostaqlProjectsQueryUrl =
        UrlFixtureGenerator.MostaqlProjectsUrl + "?category=development&sort=latest";
    private const string NafezlyProjectsQueryUrl =
        UrlFixtureGenerator.NafezlyProjectsUrl + "?page=1";

    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private string _emulatorUrl = string.Empty;
    private string _platformApiUrl = string.Empty;
    private string _apiKey = string.Empty;
    private long _chatId = DefaultChatId;
    private string? _dataRoot;
    private long _lastSeq;

    public ValueTask InitializeAsync()
    {
        _emulatorUrl = Environment.GetEnvironmentVariable("TG_E2E_EMULATOR_URL")!;
        // No literal default: the URL arrives from the orchestrator (TestDataLiteralGate).
        _platformApiUrl = Environment.GetEnvironmentVariable("TG_E2E_PLATFORM_API_URL")
            ?? Environment.GetEnvironmentVariable("ADMIN_E2E_URL")
            ?? throw new InvalidOperationException(
                "TG_E2E_PLATFORM_API_URL (or ADMIN_E2E_URL) must point at the running admin host.");
        _apiKey = Environment.GetEnvironmentVariable("TG_E2E_API_KEY")!;
        _chatId = long.TryParse(Environment.GetEnvironmentVariable("TG_E2E_CHAT_ID"), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : DefaultChatId;
        _dataRoot = Environment.GetEnvironmentVariable("TG_E2E_DATA_ROOT");
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        _http.Dispose();
        return ValueTask.CompletedTask;
    }

    [TelegramE2eFact]
    public async Task Full_onboarding_session_delivers_live_project_alert()
    {
        await ResetEmulatorAsync();

        // ---- Platform API sanity: consumer key + live catalog ----
        // Sources/categories appear only after the admin's first discovery tick.
        var catalogDeadline = DateTime.UtcNow.AddMinutes(5);
        string[] sourceIds;
        string[] categorySlugs;
        while (true)
        {
            var sources = await GetJsonAsync($"{_platformApiUrl}/api/v1/sources");
            sourceIds = ReadItems(sources, "results", "sources")
                .Select(item => ReadField(item, "sourceId", "id")).Where(s => s is not null).Select(s => s!).ToArray();
            var skills = await GetJsonAsync($"{_platformApiUrl}/api/v1/skills");
            categorySlugs = ReadItems(skills, "results", "skills", "categories")
                .Select(item => ReadField(item, "slug")).Where(s => s is not null).Select(s => s!).ToArray();
            if (sourceIds.Length >= 1 && categorySlugs.Length >= 1)
            {
                break;
            }

            Assert.True(DateTime.UtcNow < catalogDeadline,
                $"Platform API catalog never populated (sources={sourceIds.Length}, skills={categorySlugs.Length}).");
            await Task.Delay(TimeSpan.FromSeconds(15));
        }

        // ---- live ingestion → Platform API feed, per source ----
        // /api/v1/sources only advertises sources that already have enriched feed
        // rows, and enrichment is backlog-paced (mostaql detail fetches run ~60s
        // each at a 2 rpm budget). Wait until the feed carries BOTH live sites —
        // only then does the source picker offer them and /skills carry their
        // vocabulary. This is the proof that live scraping reached the API for
        // both mostaql and nafezly before the user session even starts.
        var feedDeadline = DateTime.UtcNow.AddMinutes(15);
        var expectedSources = new[] { "mostaql", "nafezly" };
        while (true)
        {
            var projects = await GetJsonAsync(
                $"{_platformApiUrl}/api/v1/projects?maxPageSize=100&fieldMask=*");
            var feedSources = ReadItems(projects, "results")
                .Select(item => ReadField(item, "sourceId"))
                .Where(s => s is not null)
                .ToHashSet(StringComparer.Ordinal);
            if (expectedSources.All(feedSources.Contains))
            {
                break;
            }

            Assert.True(DateTime.UtcNow < feedDeadline,
                $"Feed never carried every source (have: {string.Join(", ", feedSources.OrderBy(s => s, StringComparer.Ordinal))}).");
            await Task.Delay(TimeSpan.FromSeconds(15));
        }

        // Re-read the catalog now that both sources are consumer-visible: the
        // picker and the /skills vocabulary are derived from these lists.
        var sourcesReload = await GetJsonAsync($"{_platformApiUrl}/api/v1/sources");
        sourceIds = ReadItems(sourcesReload, "results", "sources")
            .Select(item => ReadField(item, "sourceId", "id")).Where(s => s is not null).Select(s => s!).ToArray();
        var skillsReload = await GetJsonAsync($"{_platformApiUrl}/api/v1/skills");
        categorySlugs = ReadItems(skillsReload, "results", "skills", "categories")
            .Select(item => ReadField(item, "slug")).Where(s => s is not null).Select(s => s!).ToArray();
        Assert.True(sourceIds.Length >= expectedSources.Length,
            $"/sources advertised {sourceIds.Length} source(s) after both sites had feed rows: [{string.Join(", ", sourceIds)}].");
        Assert.True(categorySlugs.Length > 0, "/skills vocabulary empty after feed rows existed.");

        // ---- session step 1: /start → source picker ----
        await InjectAsync(new { type = "message", chatId = _chatId, text = "/start", messageId = 1 });
        var picker = await WaitForCallAsync("sendMessage", HasKeyboardPrefix("tg:src:"), TimeSpan.FromSeconds(60));
        var pickerMessageId = picker.GetProperty("messageId").GetInt64();

        // ---- session step 2: toggle EVERY source (multi-select), then next ----
        // Sources step is multi-select: each pick toggles, tg:next advances.
        foreach (var sourceId in sourceIds)
        {
            var sourceCallback = $"tg:src:{sourceId}";
            await InjectCallbackAsync(sourceCallback, pickerMessageId);
            await WaitForCallAsync("editMessageText",
                c => KeyboardHasCallback(c, "tg:src:"), TimeSpan.FromSeconds(60));
        }

        await InjectCallbackAsync("tg:next", pickerMessageId);
        var categoryPicker = await WaitForCallAsync("editMessageText", HasKeyboardPrefix("tg:cat:"), TimeSpan.FromSeconds(60));
        var categoryMessageId = categoryPicker.GetProperty("messageId").GetInt64();
        Assert.Equal(pickerMessageId, categoryMessageId); // edit-in-place: same message evolves

        // ---- session step 3: toggle EVERY known skill, then next → confirm ----
        // Category callbacks carry the ordinal into the /skills vocabulary (64-byte
        // cap). Subscribing the whole vocabulary makes the alert assertion
        // deterministic: any subsequently-enriched project on a subscribed source
        // matches (EnqueueMatchesAsync evaluates subscribers at feed-sync time, so
        // only projects enriched AFTER confirmation can alert — the enrichment
        // backlog guarantees a steady stream for ~30+ min).
        Assert.True(categorySlugs.Length <= 100,
            $"/skills vocabulary ({categorySlugs.Length}) exceeds the inline-keyboard button cap.");
        for (var index = 0; index < categorySlugs.Length; index++)
        {
            var categoryCallback = $"tg:cat:{index}";
            await InjectCallbackAsync(categoryCallback, categoryMessageId);
            await WaitForCallAsync("editMessageText",
                c => KeyboardHasCallback(c, "tg:cat:"), TimeSpan.FromSeconds(60));
        }

        await InjectCallbackAsync("tg:next", categoryMessageId);
        await WaitForCallAsync("editMessageText", HasKeyboardPrefix("tg:ok"), TimeSpan.FromSeconds(60));

        // ---- session step 4: confirm → active subscriber ----
        await InjectCallbackAsync("tg:ok", categoryMessageId);
        // "/prefs" appears in the welcome copy in both shipped languages.
        await WaitForCallAsync("editMessageText",
            c => c.GetProperty("text").GetString()!.Contains("/prefs", StringComparison.Ordinal),
            TimeSpan.FromSeconds(60));

        // ---- ACID: subscriber row persisted as active with prefs ----
        if (!string.IsNullOrWhiteSpace(_dataRoot))
        {
            await AssertSubscriberPersistedAsync(sourceIds.Length);
        }

        // ---- saved search: /filter → paste a live projects URL → admin validates + stores ----
        // The bot forwards the text verbatim; the admin canonicalizes, dedups, and runs ONE
        // live listing ping through the source's own pipeline (rate-budgeted — can take a
        // minute under the discovery permit). A 200 means api_saved_queries holds the row;
        // the bot then links it locally. Query-attributed ALERTS are P2 — not asserted here.
        await InjectAsync(new { type = "message", chatId = _chatId, text = "/filter", messageId = 900 });
        await WaitForCallAsync("sendMessage",
            c => c.GetProperty("text").GetString()!.Contains("category=development", StringComparison.Ordinal),
            TimeSpan.FromSeconds(60));
        await InjectAsync(new
        {
            type = "message",
            chatId = _chatId,
            text = MostaqlProjectsQueryUrl,
            messageId = 901,
        });
        await WaitForCallAsync("sendMessage",
            c => c.GetProperty("text").GetString()!.Contains("✅", StringComparison.Ordinal),
            TimeSpan.FromMinutes(6));
        if (!string.IsNullOrWhiteSpace(_dataRoot))
        {
            await AssertQueryLinkPersistedAsync();
        }

        // ---- Phase 2: query-attributed alert proof (P2) ----
        // A second subscriber pinned to nafezly-only prefs onboards fast (zero skills =
        // match-all within nafezly) and saves a broad mostaql query. ProjectMatchPolicy
        // rejects every mostaql project for it, so a 'sent' ledger row on (chat2,
        // 'mostaql', *) can ONLY have come from EnqueueQueryMatchesAsync — the query lane.
        const long queryChatId = 700002;
        await InjectAsync(new { type = "message", chatId = queryChatId, text = "/start", messageId = 950 });
        var queryPicker = await WaitForCallAsync("sendMessage", HasKeyboardPrefix("tg:src:"), TimeSpan.FromSeconds(60));
        var queryPickerMessageId = queryPicker.GetProperty("messageId").GetInt64();
        // Sources step is multi-select: toggle nafezly only, then advance.
        await InjectCallbackAsync("tg:src:nafezly", queryPickerMessageId, queryChatId);
        await WaitForCallAsync("editMessageText",
            c => KeyboardHasCallback(c, "tg:src:"), TimeSpan.FromSeconds(60));
        await InjectCallbackAsync("tg:next", queryPickerMessageId, queryChatId);
        var queryCategoryPicker = await WaitForCallAsync("editMessageText",
            c => KeyboardHasCallback(c, "tg:cat:"), TimeSpan.FromSeconds(60));
        var queryCategoryMessageId = queryCategoryPicker.GetProperty("messageId").GetInt64();
        await InjectCallbackAsync("tg:next", queryCategoryMessageId, queryChatId); // zero skills → confirm
        await WaitForCallAsync("editMessageText", HasKeyboardPrefix("tg:ok"), TimeSpan.FromSeconds(60));
        await InjectCallbackAsync("tg:ok", queryCategoryMessageId, queryChatId);
        await WaitForCallAsync("editMessageText",
            c => c.GetProperty("text").GetString()!.Contains("/prefs", StringComparison.Ordinal),
            TimeSpan.FromSeconds(60));

        await InjectAsync(new { type = "message", chatId = queryChatId, text = "/filter", messageId = 951 });
        await WaitForCallAsync("sendMessage",
            c => c.GetProperty("text").GetString()!.Contains("category=development", StringComparison.Ordinal),
            TimeSpan.FromSeconds(60));
        await InjectAsync(new
        {
            type = "message",
            chatId = queryChatId,
            // Same URL as chat1's /filter on purpose: exercises global query dedup
            // (one poll serves both subscribers) while keeping chat2's mostaql alerts
            // provably query-lane-only via its nafezly-only prefs.
            text = MostaqlProjectsQueryUrl,
            messageId = 952,
        });
        await WaitForCallAsync("sendMessage",
            c => c.GetProperty("text").GetString()!.Contains("تم حفظ البحث بنجاح", StringComparison.Ordinal)
                || c.GetProperty("text").GetString()!.Contains("Search saved", StringComparison.Ordinal),
            TimeSpan.FromMinutes(6));

        string queryId;
        string nafezlyQueryId;
        if (!string.IsNullOrWhiteSpace(_dataRoot))
        {
            queryId = await AssertQueryLinkPersistedAsync(queryChatId);
        }
        else
        {
            // No sqlite access: recover the wire id via the subscribers-delta echo is not
            // possible — the query feed assertion below needs it, so fail loudly instead.
            Assert.Fail("TG_E2E_DATA_ROOT is required for the query-attributed alert leg.");
            return;
        }

        // ---- Phase 3: the nafezly mirror of Phase 2 ----
        // chat3 pins MOSTAQL-only prefs (zero skills = match-all within mostaql) and saves
        // a nafezly listing URL — host→source resolution for nafezly is exercised here for
        // the first time. Its nafezly 'sent' ledger rows can then ONLY come from
        // EnqueueQueryMatchesAsync, the exact mirror of chat2's mostaql proof.
        const long nafezlyChatId = 700003;
        await InjectAsync(new { type = "message", chatId = nafezlyChatId, text = "/start", messageId = 960 });
        var nafezlyPicker = await WaitForCallAsync("sendMessage", HasKeyboardPrefix("tg:src:"), TimeSpan.FromSeconds(60));
        var nafezlyPickerMessageId = nafezlyPicker.GetProperty("messageId").GetInt64();
        await InjectCallbackAsync("tg:src:mostaql", nafezlyPickerMessageId, nafezlyChatId);
        await WaitForCallAsync("editMessageText",
            c => KeyboardHasCallback(c, "tg:src:"), TimeSpan.FromSeconds(60));
        await InjectCallbackAsync("tg:next", nafezlyPickerMessageId, nafezlyChatId);
        var nafezlyCategoryPicker = await WaitForCallAsync("editMessageText",
            c => KeyboardHasCallback(c, "tg:cat:"), TimeSpan.FromSeconds(60));
        var nafezlyCategoryMessageId = nafezlyCategoryPicker.GetProperty("messageId").GetInt64();
        await InjectCallbackAsync("tg:next", nafezlyCategoryMessageId, nafezlyChatId); // zero skills → confirm
        await WaitForCallAsync("editMessageText", HasKeyboardPrefix("tg:ok"), TimeSpan.FromSeconds(60));
        await InjectCallbackAsync("tg:ok", nafezlyCategoryMessageId, nafezlyChatId);
        await WaitForCallAsync("editMessageText",
            c => c.GetProperty("text").GetString()!.Contains("/prefs", StringComparison.Ordinal),
            TimeSpan.FromSeconds(60));

        await InjectAsync(new { type = "message", chatId = nafezlyChatId, text = "/filter", messageId = 961 });
        await WaitForCallAsync("sendMessage",
            c => c.GetProperty("text").GetString()!.Contains("category=development", StringComparison.Ordinal),
            TimeSpan.FromSeconds(60));
        await InjectAsync(new
        {
            type = "message",
            chatId = nafezlyChatId,
            text = NafezlyProjectsQueryUrl,
            messageId = 962,
        });
        await WaitForCallAsync("sendMessage",
            c => c.GetProperty("text").GetString()!.Contains("تم حفظ البحث بنجاح", StringComparison.Ordinal)
                || c.GetProperty("text").GetString()!.Contains("Search saved", StringComparison.Ordinal),
            TimeSpan.FromMinutes(6));
        nafezlyQueryId = await AssertQueryLinkPersistedAsync(nafezlyChatId);

        // ---- alert delivery: one 'sent' ledger row per subscribed source ----
        // Feed sync runs every few seconds; each newly-enriched matching project
        // enqueues a ledger row. Assert coverage of EVERY source, not just "an"
        // alert — this is what proves both mostaql and nafezly deliver end-to-end.
        await AssertAlertsDeliveredForSourcesAsync(sourceIds);

        // P2 contract + delivery proofs for BOTH query lanes, asserted in parallel:
        // chat2 (nafezly-only prefs) proves mostaql, chat3 (mostaql-only prefs)
        // proves nafezly — each 'sent' row is reachable only via EnqueueQueryMatchesAsync.
        var mostaqlFeed = AssertQueryFeedPopulatedAsync(queryId);
        var nafezlyFeed = AssertQueryFeedPopulatedAsync(nafezlyQueryId);
        await Task.WhenAll(mostaqlFeed, nafezlyFeed);
        var mostaqlAlert = AssertQueryLaneAlertDeliveredAsync(queryChatId, "mostaql");
        var nafezlyAlert = AssertQueryLaneAlertDeliveredAsync(nafezlyChatId, "nafezly");
        await Task.WhenAll(mostaqlAlert, nafezlyAlert);
    }

    // ---- driver helpers ----

    private async Task ResetEmulatorAsync()
    {
        using var response = await _http.PostAsync($"{_emulatorUrl}/__control/reset", content: null);
        response.EnsureSuccessStatusCode();
        _lastSeq = 0;
    }

    private async Task<JsonElement> GetJsonAsync(string url)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add("X-Api-Key", _apiKey);
        using var response = await _http.SendAsync(request);
        response.EnsureSuccessStatusCode();
        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        return doc.RootElement.Clone();
    }

    private async Task InjectAsync(object action)
    {
        using var response = await _http.PostAsJsonAsync($"{_emulatorUrl}/__control/update", action);
        response.EnsureSuccessStatusCode();
    }

    private async Task InjectCallbackAsync(string data, long messageId, long? chatId = null)
    {
        await InjectAsync(new
        {
            type = "callback",
            chatId = chatId ?? _chatId,
            data,
            messageId,
            callbackQueryId = $"cb-{Guid.NewGuid():N}",
        });
    }

    private async Task<JsonElement> WaitForCallAsync(
        string method, Func<JsonElement, bool> predicate, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            var calls = await GetSentCallsAsync();
            var match = calls.FirstOrDefault(c =>
                string.Equals(c.GetProperty("method").GetString(), method, StringComparison.Ordinal)
                && c.GetProperty("seq").GetInt64() > _lastSeq
                && predicate(c));
            if (match.ValueKind != JsonValueKind.Undefined)
            {
                _lastSeq = Math.Max(_lastSeq, match.GetProperty("seq").GetInt64());
                return match;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(500));
        }

        var dump = await GetSentCallsAsync();
        Assert.Fail($"Timed out waiting for bot call '{method}'. Recorded calls: {JsonSerializer.Serialize(dump)}");
        return default;
    }

    private async Task<JsonElement[]> GetSentCallsAsync()
    {
        using var response = await _http.GetAsync($"{_emulatorUrl}/__control/sent?after={_lastSeq}");
        response.EnsureSuccessStatusCode();
        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        return doc.RootElement.GetProperty("calls").EnumerateArray()
            .Select(e => e.Clone()).ToArray();
    }

    private static Func<JsonElement, bool> HasKeyboardPrefix(string prefix) =>
        c => KeyboardHasCallback(c, prefix);

    private static bool KeyboardHasCallback(JsonElement callOrMarkup, string callbackPrefix)
    {
        var markup = callOrMarkup.TryGetProperty("replyMarkup", out var inner) ? inner : callOrMarkup;
        return CallbackData(markup, callbackPrefix) is not null
            || (markup.ValueKind == JsonValueKind.Object
                && markup.TryGetProperty("inline_keyboard", out var rows)
                && rows.EnumerateArray().Any(row => row.EnumerateArray().Any(button =>
                    button.TryGetProperty("callback_data", out var data)
                    && data.GetString()!.StartsWith(callbackPrefix, StringComparison.Ordinal))));
    }

    /// <summary>Exact callback-data lookup inside a recorded call's reply markup.</summary>
    private static string? CallbackData(JsonElement callOrMarkup, string exactData)
    {
        var markup = callOrMarkup.TryGetProperty("replyMarkup", out var inner) ? inner : callOrMarkup;
        if (markup.ValueKind != JsonValueKind.Object
            || !markup.TryGetProperty("inline_keyboard", out var rows))
        {
            return null;
        }

        return rows.EnumerateArray()
            .SelectMany(row => row.EnumerateArray())
            .Select(button => button.TryGetProperty("callback_data", out var data) ? data.GetString() : null)
            .FirstOrDefault(data => string.Equals(data, exactData, StringComparison.Ordinal));
    }

    private static IEnumerable<JsonElement> ReadItems(JsonElement root, params string[] arrayProperties)
    {
        foreach (var property in arrayProperties)
        {
            if (root.TryGetProperty(property, out var array) && array.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in array.EnumerateArray())
                {
                    yield return item.Clone();
                }

                yield break;
            }
        }
    }

    private static string? ReadField(JsonElement item, params string[] names)
    {
        if (item.ValueKind == JsonValueKind.String)
        {
            return item.GetString();
        }

        foreach (var name in names)
        {
            if (item.ValueKind == JsonValueKind.Object
                && item.TryGetProperty(name, out var value)
                && value.ValueKind == JsonValueKind.String)
            {
                return value.GetString();
            }
        }

        return null;
    }

    // Poll-retry on the subscriber row: sqlite/busy races while the bot writes are
    // retried until the deadline, then rethrown — the catch is a wait, not a swallow.
    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "poll-retry on subscriber row until deadline, then rethrow")]
    private async Task AssertSubscriberPersistedAsync(int expectedSources)
    {
        var dbPath = Path.Combine(_dataRoot!, "telegram.sv1.db");
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (true)
        {
            try
            {
                await using var connection = new Microsoft.Data.Sqlite.SqliteConnection(
                    $"Data Source={dbPath};Mode=ReadOnly");
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText = """
                    SELECT s.state, s.onboarding_step,
                        (SELECT COUNT(*) FROM telegram_subscriber_sources ss WHERE ss.chat_id = s.chat_id)
                    FROM telegram_subscribers s WHERE s.chat_id = $chat;
                    """;
                command.Parameters.AddWithValue("$chat", _chatId);
                await using var reader = await command.ExecuteReaderAsync();
                Assert.True(await reader.ReadAsync(), $"No telegram_subscribers row for chat {_chatId}.");
                Assert.Equal("active", reader.GetString(0));
                Assert.Equal("complete", reader.GetString(1));
                Assert.Equal(expectedSources, reader.GetInt64(2));
                return;
            }
            catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException)
            {
                if (DateTime.UtcNow >= deadline)
                {
                    throw;
                }

                await Task.Delay(TimeSpan.FromSeconds(2));
            }
        }
    }

    /// <summary>
    /// Polls telegram_subscriber_queries until the /filter link lands — proof the admin
    /// accepted the pasted URL (canonicalize → dedup → live validation ping → 200) AND the
    /// bot persisted its side of the link.
    /// </summary>
    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "poll-retry on subscriber_queries until deadline, then rethrow")]
    private async Task<string> AssertQueryLinkPersistedAsync(long chatId = DefaultChatId)
    {
        var dbPath = Path.Combine(_dataRoot!, "telegram.sv1.db");
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (true)
        {
            try
            {
                await using var connection = new Microsoft.Data.Sqlite.SqliteConnection(
                    $"Data Source={dbPath};Mode=ReadOnly");
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText = """
                    SELECT query_id, source_id FROM telegram_subscriber_queries
                    WHERE chat_id = $chat;
                    """;
                command.Parameters.AddWithValue("$chat", chatId);
                var links = new List<(string QueryId, string SourceId)>();
                await using var reader = await command.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                {
                    links.Add((reader.GetString(0), reader.GetString(1)));
                }

                if (links.Count >= 1)
                {
                    return links[0].QueryId;
                }

                Assert.True(DateTime.UtcNow < deadline,
                    $"No telegram_subscriber_queries row for chat {chatId} — the admin never accepted the saved query.");
            }
            catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException)
            {
                Assert.True(DateTime.UtcNow < deadline, $"Subscriber-queries DB unreadable: {ex.Message}");
            }

            await Task.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>
    /// Polls the delivery ledger until every subscribed source has a 'sent' row —
    /// the authoritative proof that a live-ingested project alerted the chat on
    /// EACH source (mostaql AND nafezly), not just "an" alert happened.
    /// </summary>
    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "poll-retry on delivery ledger until deadline, then rethrow")]
    private async Task AssertAlertsDeliveredForSourcesAsync(IReadOnlyCollection<string> sourceIds)
    {
        if (string.IsNullOrWhiteSpace(_dataRoot))
        {
            // No sqlite access: fall back to counting transport-level alert messages.
            var calls = await WaitForCallCountAsync(
                "sendMessage",
                c => c.GetProperty("text").GetString()!.Contains("http", StringComparison.Ordinal),
                sourceIds.Count, TimeSpan.FromMinutes(15));
            Assert.True(calls >= sourceIds.Count,
                $"Expected >= {sourceIds.Count} alert sendMessage calls, saw {calls}.");
            return;
        }

        var dbPath = Path.Combine(_dataRoot, "telegram.sv1.db");
        var deadline = DateTime.UtcNow.AddMinutes(15);
        while (true)
        {
            try
            {
                await using var connection = new Microsoft.Data.Sqlite.SqliteConnection(
                    $"Data Source={dbPath};Mode=ReadOnly");
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText = """
                    SELECT DISTINCT source_id FROM telegram_delivery_ledger
                    WHERE chat_id = $chat AND status = 'sent';
                    """;
                command.Parameters.AddWithValue("$chat", _chatId);
                var delivered = new HashSet<string>(StringComparer.Ordinal);
                await using var reader = await command.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                {
                    delivered.Add(reader.GetString(0));
                }

                if (sourceIds.All(delivered.Contains))
                {
                    return;
                }

                Assert.True(DateTime.UtcNow < deadline,
                    $"Alerts never delivered for every source. Delivered: [{string.Join(", ", delivered.OrderBy(s => s, StringComparer.Ordinal))}]; " +
                    $"expected: [{string.Join(", ", sourceIds.OrderBy(s => s, StringComparer.Ordinal))}].");
            }
            catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException)
            {
                Assert.True(DateTime.UtcNow < deadline, $"Ledger unreadable at deadline: {ex.Message}");
            }

            await Task.Delay(TimeSpan.FromSeconds(3));
        }
    }

    private async Task<int> WaitForCallCountAsync(
        string method, Func<JsonElement, bool> predicate, int count, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            var calls = await GetSentCallsAsync();
            var matched = calls.Count(c =>
                string.Equals(c.GetProperty("method").GetString(), method, StringComparison.Ordinal)
                && predicate(c));
            if (matched >= count)
            {
                return matched;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(500));
        }

        return 0;
    }

    /// <summary>
    /// Contract proof for the per-query feed: <c>GET /api/v1/queries/{id}/projects</c> must
    /// carry at least one enriched project once the poller has attributed hits and the
    /// enrichment lane has reached them. Enrichment is backlog-paced, so the deadline is
    /// generous — the assertion is about correctness, not latency.
    /// </summary>
    private async Task AssertQueryFeedPopulatedAsync(string queryId)
    {
        var deadline = DateTime.UtcNow.AddMinutes(20);
        while (true)
        {
            var page = await GetJsonAsync(
                $"{_platformApiUrl}/api/v1/queries/{queryId}/projects?maxPageSize=100");
            if (ReadItems(page, "results").Any())
            {
                return;
            }

            Assert.True(DateTime.UtcNow < deadline,
                $"Per-query feed for {queryId} never carried an enriched project — " +
                "hits→enriched-feed join or the query poller is broken.");
            await Task.Delay(TimeSpan.FromSeconds(15));
        }
    }

    /// <summary>
    /// The P2 money assertion: a 'sent' ledger row for (chatId, sourceId) whose ONLY
    /// possible writer is <c>EnqueueQueryMatchesAsync</c> — that subscriber holds no
    /// mostaql source preference, so the pref-match lane structurally cannot enqueue it.
    /// </summary>
    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "poll-retry on query-lane ledger row until deadline, then rethrow")]
    private async Task AssertQueryLaneAlertDeliveredAsync(long chatId, string sourceId)
    {
        var dbPath = Path.Combine(_dataRoot!, "telegram.sv1.db");
        var deadline = DateTime.UtcNow.AddMinutes(15);
        while (true)
        {
            try
            {
                await using var connection = new Microsoft.Data.Sqlite.SqliteConnection(
                    $"Data Source={dbPath};Mode=ReadOnly");
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText = """
                    SELECT COUNT(*) FROM telegram_delivery_ledger
                    WHERE chat_id = $chat AND source_id = $src AND status = 'sent';
                    """;
                command.Parameters.AddWithValue("$chat", chatId);
                command.Parameters.AddWithValue("$src", sourceId);
                var sent = (long)(await command.ExecuteScalarAsync())!;
                if (sent > 0)
                {
                    return;
                }

                Assert.True(DateTime.UtcNow < deadline,
                    $"No query-attributed 'sent' alert for chat {chatId} on {sourceId} — " +
                    "the per-query feed lane never delivered.");
            }
            catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException)
            {
                Assert.True(DateTime.UtcNow < deadline, $"Ledger unreadable at deadline: {ex.Message}");
            }

            await Task.Delay(TimeSpan.FromSeconds(3));
        }
    }
}
