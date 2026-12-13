using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Everywhere.Chat;
using Everywhere.Prompting;

namespace Posyra.ContextInsight.Core;

/// <summary>
/// Counts tokens with the host tokenizer and remembers the answer per source object.
/// Entries are weakly keyed, so a closed conversation releases its counts with its messages.
/// </summary>
internal sealed class TokenCounter
{
    // Most tool outputs are already bounded by the host. Count their complete visible text.
    // Only pathological unbounded content is sampled, at distributed positions rather than just the ends.
    internal const int ExactLimit = 2_000_000;
    private const int SampleLength = 32_768, Samples = 12;
    private sealed class Entry { public long? Stamp; public int Tokens; }
    private readonly ConditionalWeakTable<object, Entry> _cache = new();

    public static int Count(string? text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        if (text.Length <= ExactLimit) return TokenHelper.EstimateTokenCount(text);
        var total = 0L;
        for (var i = 0; i < Samples; i++)
        {
            var start = (int)((long)(text.Length - SampleLength) * i / (Samples - 1));
            if (start > 0 && char.IsLowSurrogate(text[start])) start--;
            var length = char.IsHighSurrogate(text[start + SampleLength - 1]) ? SampleLength - 1 : SampleLength;
            total += TokenHelper.EstimateTokenCount(text.AsSpan(start, length));
        }
        return (int)Math.Min(int.MaxValue, Math.Ceiling((double)total / (Samples * SampleLength) * text.Length));
    }

    /// <summary>Counts an immutable or versioned source once per stamp.</summary>
    public int Count(object key, long stamp, Func<string?> text)
    {
        var entry = _cache.GetOrCreateValue(key);
        lock (entry)
        {
            if (entry.Stamp == stamp) return entry.Tokens;
            entry.Tokens = Count(text());
            entry.Stamp = stamp;
            return entry.Tokens;
        }
    }

    public int Count(ChatTextBuffer buffer) => buffer.Length == 0 ? 0 : Count(buffer, buffer.Version, () => buffer.CaptureSnapshot().Text);

    public int CountText(object key, string? text) => string.IsNullOrEmpty(text) ? 0 : Count(key, ((long)text.Length << 32) | (uint)StringComparer.Ordinal.GetHashCode(text), () => text);

    /// <summary>Compact JSON of tool arguments, written without the shared serializer cache.</summary>
    public static string Json(IReadOnlyDictionary<string, object?>? arguments)
    {
        if (arguments is null || arguments.Count == 0) return "{}";
        return JsonValue(arguments);
    }

    public static string JsonValue(object? value)
    {
        var sb = new StringBuilder(128);
        Write(sb, value, 0);
        return sb.ToString();
    }

    private static void Write(StringBuilder sb, object? value, int depth)
    {
        switch (value)
        {
            case null: sb.Append("null"); break;
            case string s: Quote(sb, s); break;
            case bool b: sb.Append(b ? "true" : "false"); break;
            case JsonElement e:
                try { sb.Append(e.ValueKind == JsonValueKind.Undefined ? "null" : e.GetRawText()); }
                catch (ObjectDisposedException) { sb.Append("null"); }
                break;
            case double d when !double.IsFinite(d):
            case float f when !float.IsFinite(f): sb.Append("null"); break;
            case sbyte or byte or short or ushort or int or uint or long or ulong or float or double or decimal:
                sb.Append(((IFormattable)value).ToString(null, System.Globalization.CultureInfo.InvariantCulture)); break;
            case IEnumerable<KeyValuePair<string, object?>> map when depth < 16:
                sb.Append('{');
                var first = true;
                foreach (var (k, v) in map)
                {
                    if (!first) sb.Append(',');
                    first = false; Quote(sb, k); sb.Append(':'); Write(sb, v, depth + 1);
                }
                sb.Append('}'); break;
            case System.Collections.IEnumerable list when depth < 16:
                sb.Append('[');
                var head = true;
                foreach (var item in list)
                {
                    if (!head) sb.Append(',');
                    head = false; Write(sb, item, depth + 1);
                }
                sb.Append(']'); break;
            default: Quote(sb, Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty); break;
        }
    }

    private static void Quote(StringBuilder sb, string s)
    {
        sb.Append('"');
        foreach (var ch in s)
        {
            switch (ch)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default: if (ch < ' ') sb.Append("\\u").Append(((int)ch).ToString("x4")); else sb.Append(ch); break;
            }
        }
        sb.Append('"');
    }
}
