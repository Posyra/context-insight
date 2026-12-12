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
    /// <summary>Longer texts are sampled; their density is extrapolated to the full length.</summary>
    internal const int ExactLimit = 240_000;
    private const int SampleLength = 48_000;
    private sealed class Entry { public long Stamp; public int Tokens; }
    private readonly ConditionalWeakTable<object, Entry> _cache = new();

    public static int Count(string? text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        if (text.Length <= ExactLimit) return TokenHelper.EstimateTokenCount(text);
        // Head and tail samples bound the cost for megabyte tool outputs.
        var head = TokenHelper.EstimateTokenCount(text.AsSpan(0, SampleLength));
        var tail = TokenHelper.EstimateTokenCount(text.AsSpan(text.Length - SampleLength));
        return (int)Math.Min(int.MaxValue, (long)Math.Ceiling((head + tail) / (2d * SampleLength) * text.Length));
    }

    /// <summary>Counts an immutable or versioned source once per stamp.</summary>
    public int Count(object key, long stamp, Func<string?> text)
    {
        var entry = _cache.GetOrCreateValue(key);
        lock (entry)
        {
            if (entry.Stamp == stamp + 1) return entry.Tokens;
            entry.Tokens = Count(text());
            entry.Stamp = stamp + 1; // zero means never counted
            return entry.Tokens;
        }
    }

    public int Count(ChatTextBuffer buffer) => buffer.Length == 0 ? 0 : Count(buffer, buffer.Version, () => buffer.CaptureSnapshot().Text);

    public int CountText(object key, string? text) => string.IsNullOrEmpty(text) ? 0 : Count(key, text.Length, () => text);

    /// <summary>Compact JSON of tool arguments, written without the shared serializer cache.</summary>
    public static string Json(IReadOnlyDictionary<string, object?>? arguments)
    {
        if (arguments is null || arguments.Count == 0) return "{}";
        var sb = new StringBuilder(128);
        Write(sb, arguments, 0);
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