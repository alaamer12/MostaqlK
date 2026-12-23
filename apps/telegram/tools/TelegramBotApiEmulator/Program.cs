using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;

// MostaqlK Telegram Bot API emulator — a local, zero-auth stand-in for
// api.telegram.org used by the E2E lane. It implements exactly the Bot API
// methods MostaqlK.Telegram.Infrastructure.Telegram.TelegramBotAdapter calls
// (getUpdates long-poll, sendMessage, editMessageText, answerCallbackQuery,
// setMyCommands, getMe) and exposes a /__control/* plane so a test driver can
// inject user updates and inspect every outbound call the bot made.
//
// Wire contract: the SDK targets {BaseUrl}/bot{token}/{method}; the emulator
// accepts any /bot*/{method} path (token is not validated) and answers with
// the standard {ok,result|error_code,description} envelope.

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();
var state = new EmulatorState();

app.MapGet("/__control/health", () => Results.Ok(new
{
    ok = true,
    pendingUpdates = state.PendingCount,
    recordedCalls = state.CallCount,
}));

app.MapGet("/__control/sent", (long? after, HttpContext http) =>
{
    var calls = state.CallsAfter(after ?? 0);
    return Results.Ok(new { ok = true, calls });
});

app.MapPost("/__control/update", async (HttpContext http) =>
{
    using var document = await JsonDocument.ParseAsync(http.Request.Body);
    var updateId = state.EnqueueUserUpdate(document.RootElement);
    return Results.Ok(new { ok = true, updateId });
});

app.MapPost("/__control/reset", () =>
{
    state.Reset();
    return Results.Ok(new { ok = true });
});

// Bot API catch-all: /bot{token}/{method} (and bare /{method} for convenience).
app.MapMethods("/{*path}", ["GET", "POST"], async (HttpContext http) =>
{
    var segments = http.Request.Path.Value?.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries) ?? [];
    var method = segments.Length > 0 && segments[0].StartsWith("bot", StringComparison.Ordinal)
        ? segments.Length > 1 ? segments[1] : string.Empty
        : segments.Length > 0 ? segments[0] : string.Empty;

    var prms = await RequestParams.ReadAsync(http.Request);
    return method switch
    {
        "getUpdates" => await HandleGetUpdates(http, state, prms),
        "sendMessage" => HandleSendMessage(http, state, prms),
        "editMessageText" => HandleEditMessage(http, state, prms),
        "answerCallbackQuery" => HandleAnswerCallback(http, state, prms),
        "setMyCommands" => HandleSetMyCommands(http, state, prms),
        "getMe" => Results.Json(new { ok = true, result = new { id = 999000001L, is_bot = true, first_name = "E2E Bot", username = "mostaqlk_e2e_bot" } }),
        _ => Results.Json(new { ok = false, error_code = 404, description = $"emulator: unknown method '{method}'" }),
    };
});

app.Run();

// ---- Bot API handlers ----

static async Task<IResult> HandleGetUpdates(HttpContext http, EmulatorState emulator, RequestParams prms)
{
    var offset = prms.Long("offset") ?? 0;
    var timeoutMs = Math.Clamp((int)(prms.Long("timeout") ?? 0) * 1000, 0, 60_000);
    var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);

    while (true)
    {
        var batch = emulator.UpdatesSince(offset);
        if (batch.Count > 0 || DateTime.UtcNow >= deadline)
        {
            return Results.Json(new { ok = true, result = batch });
        }

        await Task.Delay(100, http.RequestAborted);
    }
}

static IResult HandleSendMessage(HttpContext http, EmulatorState emulator, RequestParams prms)
{
    var chatId = prms.Long("chat_id") ?? 0;
    var text = prms.String("text") ?? string.Empty;
    var messageId = emulator.NextMessageId();
    emulator.Record(new RecordedCall(
        emulator.NextSeq(), "sendMessage", chatId, messageId,
        text, prms.Raw("reply_markup"), null));

    var unixNow = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    return Results.Json(new
    {
        ok = true,
        result = new
        {
            message_id = messageId,
            date = unixNow,
            chat = new { id = chatId, type = "private", first_name = "E2E" },
            from = new { id = 999000001L, is_bot = true, first_name = "E2E Bot", username = "mostaqlk_e2e_bot" },
            text,
        },
    });
}

static IResult HandleEditMessage(HttpContext http, EmulatorState emulator, RequestParams prms)
{
    var chatId = prms.Long("chat_id") ?? 0;
    var messageId = prms.Long("message_id") ?? 0;
    var text = prms.String("text") ?? string.Empty;
    emulator.Record(new RecordedCall(
        emulator.NextSeq(), "editMessageText", chatId, messageId,
        text, prms.Raw("reply_markup"), null));
    return Results.Json(new { ok = true, result = true });
}

static IResult HandleAnswerCallback(HttpContext http, EmulatorState emulator, RequestParams prms)
{
    emulator.Record(new RecordedCall(
        emulator.NextSeq(), "answerCallbackQuery", prms.Long("chat_id") ?? 0, null,
        prms.String("callback_query_id") ?? string.Empty, null, prms.String("callback_query_id")));
    return Results.Json(new { ok = true, result = true });
}

static IResult HandleSetMyCommands(HttpContext http, EmulatorState emulator, RequestParams prms)
{
    emulator.Record(new RecordedCall(
        emulator.NextSeq(), "setMyCommands", null, null,
        prms.Raw("commands")?.ToJsonString() ?? string.Empty, null, prms.String("language_code")));
    return Results.Json(new { ok = true, result = true });
}

// ---- request parameter extraction (JSON body OR form/query) ----

internal sealed class RequestParams
{
    private readonly Dictionary<string, string> _scalar = new(StringComparer.Ordinal);
    private readonly Dictionary<string, JsonNode?> _raw = new(StringComparer.Ordinal);

    public static async Task<RequestParams> ReadAsync(HttpRequest request)
    {
        var prms = new RequestParams();
        var contentType = request.ContentType ?? string.Empty;
        var body = await new StreamReader(request.Body).ReadToEndAsync();

        if (body.Length > 0 && (contentType.Contains("json", StringComparison.OrdinalIgnoreCase)
            || body.TrimStart().StartsWith('{')))
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in doc.RootElement.EnumerateObject())
                {
                    if (prop.Value.ValueKind is JsonValueKind.String or JsonValueKind.Number
                        or JsonValueKind.True or JsonValueKind.False)
                    {
                        prms._scalar[prop.Name] = prop.Value.ValueKind == JsonValueKind.String
                            ? prop.Value.GetString() ?? string.Empty
                            : prop.Value.GetRawText();
                    }

                    prms._raw[prop.Name] = JsonNode.Parse(prop.Value.GetRawText());
                }
            }
        }
        else if (request.HasFormContentType)
        {
            var form = await request.ReadFormAsync();
            foreach (var kv in form)
            {
                prms._scalar[kv.Key] = kv.Value.ToString();
                // Form-encoded nested objects arrive as JSON strings.
                if (kv.Value.ToString().TrimStart().StartsWith('{') || kv.Value.ToString().TrimStart().StartsWith('['))
                {
                    try { prms._raw[kv.Key] = JsonNode.Parse(kv.Value.ToString()); } catch (JsonException) { }
                }
            }
        }

        foreach (var kv in request.Query)
        {
            prms._scalar.TryAdd(kv.Key, kv.Value.ToString());
        }

        return prms;
    }

    public long? Long(string name) =>
        _scalar.TryGetValue(name, out var raw) && long.TryParse(raw, out var v) ? v : null;

    public string? String(string name) =>
        _scalar.TryGetValue(name, out var raw) ? raw : null;

    public JsonNode? Raw(string name) =>
        _raw.TryGetValue(name, out var node) ? node : null;
}

// ---- emulator state ----

internal sealed record RecordedCall(
    long Seq, string Method, long? ChatId, long? MessageId,
    string Text, JsonNode? ReplyMarkup, string? Detail);

internal sealed class EmulatorState
{
    private readonly object _gate = new();
    private readonly List<JsonObject> _updates = [];
    private readonly List<RecordedCall> _calls = [];
    private long _nextUpdateId = 1;
    private long _nextMessageId = 1000;
    private long _nextSeq = 1;

    public int PendingCount { get { lock (_gate) { return _updates.Count; } } }
    public int CallCount { get { lock (_gate) { return _calls.Count; } } }

    public long NextSeq() { lock (_gate) { return _nextSeq++; } }
    public long NextMessageId() { lock (_gate) { return _nextMessageId++; } }

    public long EnqueueUserUpdate(JsonElement action)
    {
        var type = action.TryGetProperty("type", out var t) ? t.GetString() : "message";
        var chatId = action.TryGetProperty("chatId", out var c) ? c.GetInt64() : 700001L;
        var firstName = action.TryGetProperty("firstName", out var f) ? f.GetString() ?? "E2E" : "E2E";
        var messageId = action.TryGetProperty("messageId", out var m) ? m.GetInt64() : 1L;
        var unixNow = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        JsonObject update;
        lock (_gate)
        {
            var updateId = _nextUpdateId++;
            JsonObject NewUser() => new()
            {
                ["id"] = chatId,
                ["is_bot"] = false,
                ["first_name"] = firstName,
            };
            if (type == "callback")
            {
                var data = action.TryGetProperty("data", out var d) ? d.GetString() ?? string.Empty : string.Empty;
                var cbId = action.TryGetProperty("callbackQueryId", out var q) && q.GetString() is { Length: > 0 } qid
                    ? qid
                    : $"cb-{updateId}";
                update = new JsonObject
                {
                    ["update_id"] = updateId,
                    ["callback_query"] = new JsonObject
                    {
                        ["id"] = cbId,
                        ["from"] = NewUser(),
                        ["message"] = new JsonObject
                        {
                            ["message_id"] = messageId,
                            ["date"] = unixNow,
                            ["chat"] = new JsonObject { ["id"] = chatId, ["type"] = "private" },
                            ["text"] = string.Empty,
                        },
                        ["data"] = data,
                    },
                };
            }
            else
            {
                var text = action.TryGetProperty("text", out var x) ? x.GetString() ?? string.Empty : string.Empty;
                update = new JsonObject
                {
                    ["update_id"] = updateId,
                    ["message"] = new JsonObject
                    {
                        ["message_id"] = messageId,
                        ["date"] = unixNow,
                        ["chat"] = new JsonObject { ["id"] = chatId, ["type"] = "private", ["first_name"] = firstName },
                        ["from"] = NewUser(),
                        ["text"] = text,
                    },
                };
            }

            _updates.Add(update);
            return updateId;
        }
    }

    public List<JsonObject> UpdatesSince(long offset)
    {
        lock (_gate)
        {
            return _updates
                .Where(u => u["update_id"]!.GetValue<long>() >= offset)
                .Select(u => JsonNode.Parse(u.ToJsonString())!.AsObject())
                .ToList();
        }
    }

    public void Record(RecordedCall call)
    {
        lock (_gate) { _calls.Add(call); }
    }

    public List<RecordedCall> CallsAfter(long seq)
    {
        lock (_gate) { return _calls.Where(c => c.Seq > seq).ToList(); }
    }

    public void Reset()
    {
        lock (_gate)
        {
            _updates.Clear();
            _calls.Clear();
        }
    }
}
