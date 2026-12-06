using System.Text;
using System.Text.Json;

namespace ServiceLib.Services;

/// <summary>Checks an explicitly supplied JSON document; does not launch or contact a core.</summary>
public static class OfflineConfigStructureCheck
{
    public const int MaxUtf8Bytes = 256 * 1024;
    public const int MaxDepth = 32;

    public enum Core { Xray, SingBox }
    public enum Result
    {
        StructureMatched, CoreRequired, TooLarge, InvalidJson, DuplicateProperty, TopLevelObjectRequired,
        NonemptyOutboundsRequired, InboundsArrayRequired, InvalidEntry, WrongCore, DuplicateTag,
    }

    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public static Result Check(string? input, Core? selectedCore)
    {
        if (selectedCore is not (Core.Xray or Core.SingBox)) return Result.CoreRequired;
        if (string.IsNullOrEmpty(input)) return Result.InvalidJson;
        // A valid UTF-8 encoding cannot be shorter than its UTF-16 code-unit count.
        if (input.Length > MaxUtf8Bytes) return Result.TooLarge;
        try
        {
            if (StrictUtf8.GetByteCount(input) > MaxUtf8Bytes) return Result.TooLarge;
            using var document = JsonDocument.Parse(input, new JsonDocumentOptions
            {
                MaxDepth = MaxDepth,
                AllowTrailingCommas = false,
                CommentHandling = JsonCommentHandling.Disallow,
            });
            var root = document.RootElement;
            if (HasDuplicateProperties(root)) return Result.DuplicateProperty;
            if (root.ValueKind != JsonValueKind.Object) return Result.TopLevelObjectRequired;
            if (!root.TryGetProperty("outbounds", out var outbounds)
                || outbounds.ValueKind != JsonValueKind.Array || outbounds.GetArrayLength() == 0)
                return Result.NonemptyOutboundsRequired;
            var expected = selectedCore == Core.Xray ? "protocol" : "type";
            var other = selectedCore == Core.Xray ? "type" : "protocol";
            var result = CheckEntries(outbounds, expected, other);
            if (result != Result.StructureMatched) return result;
            if (!root.TryGetProperty("inbounds", out var inbounds)) return Result.StructureMatched;
            return inbounds.ValueKind == JsonValueKind.Array
                ? CheckEntries(inbounds, expected, other)
                : Result.InboundsArrayRequired;
        }
        catch (Exception ex) when (ex is JsonException or EncoderFallbackException or DecoderFallbackException or InvalidOperationException)
        {
            // Diagnostics may contain pasted secrets. Deliberately never return exception text.
            return Result.InvalidJson;
        }
    }

    private static Result CheckEntries(JsonElement array, string expected, string other)
    {
        var tags = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in array.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object) return Result.InvalidEntry;
            if (!IsNonblankString(row, expected))
                return IsNonblankString(row, other) ? Result.WrongCore : Result.InvalidEntry;
            if (!row.TryGetProperty("tag", out var tag)) continue;
            if (tag.ValueKind != JsonValueKind.String) return Result.InvalidEntry;
            var value = tag.GetString();
            if (!string.IsNullOrWhiteSpace(value) && !tags.Add(value)) return Result.DuplicateTag;
        }
        return Result.StructureMatched;
    }

    private static bool IsNonblankString(JsonElement row, string name) =>
        row.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String &&
        !string.IsNullOrWhiteSpace(value.GetString());

    private static bool HasDuplicateProperties(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
                if (!names.Add(property.Name) || HasDuplicateProperties(property.Value)) return true;
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
                if (HasDuplicateProperties(item)) return true;
        }
        else if (element.ValueKind == JsonValueKind.String)
        {
            // Parsing alone does not decode unknown strings. Decode them here so
            // malformed escaped Unicode is rejected even in unused metadata.
            _ = element.GetString();
        }
        return false;
    }
}
