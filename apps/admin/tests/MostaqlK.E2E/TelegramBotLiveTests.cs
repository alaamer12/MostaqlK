using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;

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
/// the full user session — /start → source pick → category pick → confirm — then proves a
/// live-ingested project reaches the chat as an alert. Orchestrated by tools/e2e-telegram.ps1.
/// </summary>
[Trait("Lane", "live")]
public sealed class TelegramBotLiveTests : IAsyncLifetime
{
    private const long DefaultChatId = 700001;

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
        string?[] sourceIds;
        string?[] categorySlugs;
        while (true)
        {
            var sources = await GetJsonAsync($"{_platformApiUrl}/api/v1/sources");
            sourceIds = ReadItems(sources, "results", "sources")
                .Select(item => ReadField(item, "sourceId", "id")).Where(s => s is not null).ToArray();
            var skills = await GetJsonAsync($"{_platformApiUrl}/api/v1/skills");
            categorySlugs = ReadItems(skills, "results", "skills", "categories")
                .Select(item => ReadField(item, "slug")).Where(s => s is not null).ToArray();
            if (sourceIds.Length >= 1 && categorySlugs.Length >= 1)
            {
                break;
            }

            Assert.True(DateTime.UtcNow < catalogDeadline,
                $"Platform API catalog never populated (sources={sourceIds.Length}, skills={categorySlugs.Length}).");
            await Task.Delay(TimeSpan.FromSeconds(15));
        }

        // Pick a target project that exposes a category — subscribe to ITS source and
        // category so ProjectMatchPolicy guarantees an alert (categories[0] may belong
        // to no current project, and a category from another source never matches).
        var projectsPayload = await GetJsonAsync(
            $"{_platformApiUrl}/api/v1/projects?maxPageSize=100&fieldMask=*");
        var target = ReadItems(projectsPayload, "results")
            .Select(item => new
            {
                SourceId = ReadField(item, "sourceId"),
                Category = ReadField(item, "categorySlug") ?? ReadSkills(item).FirstOrDefault(),
            })
            .FirstOrDefault(p => p.SourceId is not null
                && !string.IsNullOrWhiteSpace(p.Category));
        Assert.NotNull(target);
        var targetSourceId = target.SourceId!;
        var targetCategory = target.Category!;

        // ---- session step 1: /start → source picker ----
        await InjectAsync(new { type = "message", chatId = _chatId, text = "/start", messageId = 1 });
        var picker = await WaitForCallAsync("sendMessage", HasKeyboardPrefix("tg:src:"), TimeSpan.FromSeconds(60));
        var pickerMessageId = picker.GetProperty("messageId").GetInt64();
        var sourceCallback = CallbackData(picker, $"tg:src:{targetSourceId}") ?? FirstCallbackData(picker, "tg:src:");
        Assert.False(string.IsNullOrEmpty(sourceCallback), "Source picker keyboard carried no tg:src:* callback.");

        // ---- session step 2: pick a source, then "next" → category picker ----
        // Sources step is multi-select: the pick toggles, tg:next advances.
        await InjectCallbackAsync(sourceCallback, pickerMessageId);
        await WaitForCallAsync("editMessageText",
            c => KeyboardHasCallback(c, sourceCallback), TimeSpan.FromSeconds(60));

        await InjectCallbackAsync("tg:next", pickerMessageId);
        var categoryPicker = await WaitForCallAsync("editMessageText", HasKeyboardPrefix("tg:cat:"), TimeSpan.FromSeconds(60));
        var categoryMessageId = categoryPicker.GetProperty("messageId").GetInt64();
        Assert.Equal(pickerMessageId, categoryMessageId); // edit-in-place: same message evolves

        // ---- session step 3: toggle the matched category → next → confirm ----
        // Category callbacks carry the ordinal into the /skills vocabulary (64-byte cap).
        var categoryIndex = Array.FindIndex(categorySlugs, s => string.Equals(s, targetCategory, StringComparison.Ordinal));
        Assert.True(categoryIndex >= 0, $"Target category '{targetCategory}' absent from /skills vocabulary.");
        var categoryCallback = $"tg:cat:{categoryIndex}";
        await InjectCallbackAsync(categoryCallback, categoryMessageId);
        await WaitForCallAsync("editMessageText", c => KeyboardHasCallback(c, categoryCallback), TimeSpan.FromSeconds(60));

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
            await AssertSubscriberPersistedAsync();
        }

        // ---- live ingestion → Platform API feed ----
        var projectsDeadline = DateTime.UtcNow.AddMinutes(10);
        var projectCount = 0;
        while (DateTime.UtcNow < projectsDeadline)
        {
            var projects = await GetJsonAsync($"{_platformApiUrl}/api/v1/projects?pageSize=1");
            projectCount = ReadItems(projects, "results").Count();
            if (projectCount > 0)
            {
                break;
            }

            await Task.Delay(TimeSpan.FromSeconds(15));
        }

        Assert.True(projectCount > 0,
            "Live ingestion never produced a project visible via /api/v1/projects within 10 minutes.");

        // ---- alert delivery: feed sync → ledger → transport ----
        var alert = await WaitForCallAsync(
            "sendMessage",
            c => c.GetProperty("text").GetString()!.Contains("http", StringComparison.Ordinal),
            TimeSpan.FromMinutes(10));
        Assert.Equal(_chatId, alert.GetProperty("chatId").GetInt64());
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

    private async Task InjectCallbackAsync(string data, long messageId)
    {
        await InjectAsync(new
        {
            type = "callback",
            chatId = _chatId,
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

    private static string? FirstCallbackData(JsonElement call, string prefix)
    {
        var markup = call.TryGetProperty("replyMarkup", out var inner) ? inner : call;
        if (markup.ValueKind != JsonValueKind.Object
            || !markup.TryGetProperty("inline_keyboard", out var rows))
        {
            return null;
        }

        return rows.EnumerateArray()
            .SelectMany(row => row.EnumerateArray())
            .Select(button => button.TryGetProperty("callback_data", out var data) ? data.GetString() : null)
            .FirstOrDefault(data => data?.StartsWith(prefix, StringComparison.Ordinal) == true);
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

    private static IEnumerable<string> ReadSkills(JsonElement item)
    {
        if (item.ValueKind == JsonValueKind.Object
            && item.TryGetProperty("skills", out var skills)
            && skills.ValueKind == JsonValueKind.Array)
        {
            foreach (var skill in skills.EnumerateArray())
            {
                if (skill.ValueKind == JsonValueKind.String && skill.GetString() is { Length: > 0 } s)
                {
                    yield return s;
                }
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
    private async Task AssertSubscriberPersistedAsync()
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
                    SELECT s.state, s.onboarding_step
                    FROM telegram_subscribers s WHERE s.chat_id = $chat;
                    """;
                command.Parameters.AddWithValue("$chat", _chatId);
                await using var reader = await command.ExecuteReaderAsync();
                Assert.True(await reader.ReadAsync(), $"No telegram_subscribers row for chat {_chatId}.");
                Assert.Equal("active", reader.GetString(0));
                Assert.Equal("complete", reader.GetString(1));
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
}
