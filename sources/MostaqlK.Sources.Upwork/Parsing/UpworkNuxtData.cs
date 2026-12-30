using System.Text.Json;

namespace MostaqlK.Sources.Upwork.Parsing;

/// <summary>
/// Reads the SSR <c>__NUXT_DATA__</c> payload embedded in Upwork's Nuxt job pages.
/// The payload is a flat devalue array: every object property and array element is
/// an integer index into the same array, and leaf slots hold the primitives
/// (strings, numbers, booleans, null). Wrapper slots such as
/// <c>["ShallowReactive", n]</c> or <c>["Date", n]</c> defer to slot <c>n</c>.
/// This resolver expands that graph into plain CLR values once per page.
/// </summary>
internal static class UpworkNuxtData
{
    /// <summary>Resolved payload root, or null when the page carries no Nuxt data block.</summary>
    public static IReadOnlyDictionary<string, object?>? TryLoad(string html)
    {
        var script = ExtractScriptJson(html);
        if (script is null)
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(script);
            var resolver = new DevalueResolver(document.RootElement);
            return resolver.ResolveRoot() as IReadOnlyDictionary<string, object?>;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? ExtractScriptJson(string html)
    {
        const string marker = "__NUXT_DATA__";
        var markerIndex = html.IndexOf(marker, StringComparison.Ordinal);
        if (markerIndex < 0)
        {
            return null;
        }

        var open = html.IndexOf('>', markerIndex);
        var close = html.IndexOf("</script>", open < 0 ? markerIndex : open, StringComparison.OrdinalIgnoreCase);
        if (open < 0 || close < 0 || close <= open + 1)
        {
            return null;
        }

        return html[(open + 1)..close];
    }

    /// <summary>Navigates a resolved dictionary by dotted path; returns null on any miss.</summary>
    public static object? At(IReadOnlyDictionary<string, object?>? root, string path)
    {
        object? current = root;
        foreach (var segment in path.Split('.'))
        {
            if (current is not IReadOnlyDictionary<string, object?> map
                || !map.TryGetValue(segment, out current))
            {
                return null;
            }
        }

        return current;
    }

    public static string? Str(object? value) => value as string;

    public static bool Bool(object? value) => value is true;

    public static double? Num(object? value) => value switch
    {
        long l => l,
        double d => d,
        int i => i,
        _ => null,
    };

    public static long? Int64(object? value) => value switch
    {
        long l => l,
        int i => i,
        // Live payloads sometimes serialize counts as 5.0; accept integral doubles.
        double d when IsIntegralDouble(d) => (long)d,
        _ => null,
    };

    public static IReadOnlyDictionary<string, object?>? Map(object? value) =>
        value as IReadOnlyDictionary<string, object?>;

    public static IReadOnlyList<object?>? List(object? value) => value as IReadOnlyList<object?>;

    private static bool IsIntegralDouble(double value) =>
        value is >= -9007199254740992.0 and <= 9007199254740992.0
        && decimal.Truncate((decimal)value) == (decimal)value;

    private sealed class DevalueResolver
    {
        private static readonly HashSet<string> WrapperTags = new(StringComparer.Ordinal)
        {
            "ShallowReactive", "Reactive", "Ref", "ShallowRef",
            "EmptyRef", "EmptyShallowRef", "CustomRef", "Date",
        };

        private readonly JsonElement _slots;

        public DevalueResolver(JsonElement root)
        {
            _slots = root;
        }

        public object? ResolveRoot()
        {
            if (_slots.ValueKind != JsonValueKind.Array || _slots.GetArrayLength() == 0)
            {
                return null;
            }

            return ResolveSlot(_slots[0]);
        }

        private object? ResolveIndex(JsonElement index)
        {
            if (index.ValueKind != JsonValueKind.Number
                || !index.TryGetInt32(out var slot)
                || slot < 0
                || slot >= _slots.GetArrayLength())
            {
                return null;
            }

            return ResolveSlot(_slots[slot]);
        }

        private object? ResolveSlot(JsonElement element)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.Array:
                    return ResolveArray(element);
                case JsonValueKind.Object:
                    {
                        var map = new Dictionary<string, object?>(StringComparer.Ordinal);
                        foreach (var property in element.EnumerateObject())
                        {
                            map[property.Name] = ResolveIndex(property.Value);
                        }

                        return map;
                    }
                case JsonValueKind.String:
                    return element.GetString();
                case JsonValueKind.Number:
                    // if/else, not a ternary: `cond ? long : double` unifies to double
                    // and silently boxes every integer leaf as a double.
                    if (element.TryGetInt64(out var l))
                    {
                        return l;
                    }

                    return element.GetDouble();
                case JsonValueKind.True:
                    return true;
                case JsonValueKind.False:
                    return false;
                default:
                    return null;
            }
        }

        private object? ResolveArray(JsonElement array)
        {
            var length = array.GetArrayLength();
            if (length == 0)
            {
                return new List<object?>();
            }

            // Wrapper slot: ["ShallowReactive", n] — first element is a string tag.
            if (array[0].ValueKind == JsonValueKind.String
                && WrapperTags.Contains(array[0].GetString() ?? string.Empty)
                && length == 2)
            {
                return ResolveIndex(array[1]);
            }

            var list = new List<object?>(length);
            foreach (var item in array.EnumerateArray())
            {
                list.Add(item.ValueKind == JsonValueKind.Number ? ResolveIndex(item) : ResolveSlot(item));
            }

            return list;
        }
    }
}
