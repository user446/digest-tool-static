using System.Globalization;
using System.Text.Json;

namespace DigestTool.Core.Networking;

public static class JsonFields
{
    public static JsonElement Field(this JsonElement value, string name)
    {
        return value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out var field) ? field : default;
    }

    public static string String(this JsonElement value, string name)
    {
        var field = value.Field(name);
        return field.ValueKind == JsonValueKind.String ? field.GetString() ?? "" : "";
    }

    public static bool True(this JsonElement value, string name)
    {
        return value.Field(name).ValueKind == JsonValueKind.True;
    }

    public static IEnumerable<JsonElement> List(this JsonElement value)
    {
        return value.ValueKind == JsonValueKind.Array ? value.EnumerateArray() : [];
    }

    public static DateTimeOffset? Timestamp(this JsonElement value, string name)
    {
        return DateTimeOffset.TryParse(value.String(name), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal,
            out var date) ? date : null;
    }

    public static DateTimeOffset? UnixTime(this JsonElement value, string name)
    {
        var field = value.Field(name);
        return field.ValueKind == JsonValueKind.Number && field.TryGetDouble(out var seconds) &&
            seconds >= 0 && seconds < 253402300799
            ? DateTimeOffset.FromUnixTimeSeconds((long)seconds) : null;
    }
}
