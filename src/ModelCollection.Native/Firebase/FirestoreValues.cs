using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ModelCollection.Native.Firebase;

/// <summary>
/// Converts between plain JSON and Firestore's REST "typed value" format, matching how the web
/// app's Firebase JS SDK stores the same records (whole numbers as integers, other numbers as doubles),
/// so the web app and the phone app read and write identical documents.
/// </summary>
internal static class FirestoreValues
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>A record's Firestore "fields" map, from its camelCase JSON.</summary>
    public static JsonObject ToFields<T>(T value)
    {
        var element = JsonSerializer.SerializeToElement(value, Json);
        var fields = new JsonObject();
        foreach (var property in element.EnumerateObject())
        {
            fields[property.Name] = ToValue(property.Value);
        }

        return fields;
    }

    /// <summary>A record read back from a Firestore "fields" map. Timestamps become epoch milliseconds.</summary>
    public static T FromFields<T>(JsonElement fields) =>
        PlainObject(fields).Deserialize<T>(Json)!;

    public static JsonObject PlainObject(JsonElement fields)
    {
        var result = new JsonObject();
        foreach (var property in fields.EnumerateObject())
        {
            result[property.Name] = FromValue(property.Value);
        }

        return result;
    }

    public static JsonObject ToValue(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => new JsonObject { ["stringValue"] = value.GetString() },
        JsonValueKind.True or JsonValueKind.False => new JsonObject { ["booleanValue"] = value.GetBoolean() },
        JsonValueKind.Null or JsonValueKind.Undefined => new JsonObject { ["nullValue"] = null },
        JsonValueKind.Number => NumberValue(value),
        JsonValueKind.Array => new JsonObject
        {
            ["arrayValue"] = new JsonObject { ["values"] = new JsonArray(value.EnumerateArray().Select(v => (JsonNode)ToValue(v)).ToArray()) },
        },
        JsonValueKind.Object => new JsonObject
        {
            ["mapValue"] = new JsonObject
            {
                ["fields"] = new JsonObject(value.EnumerateObject().Select(p => KeyValuePair.Create(p.Name, (JsonNode?)ToValue(p.Value)))),
            },
        },
        _ => throw new NotSupportedException($"Unsupported JSON value {value.ValueKind}"),
    };

    private static JsonObject NumberValue(JsonElement value)
    {
        // Same rule as the JS SDK: safe integers are stored as integerValue (a string in REST JSON).
        const long maxSafe = 9007199254740991;
        if (value.TryGetInt64(out var whole) && Math.Abs(whole) <= maxSafe)
        {
            return new JsonObject { ["integerValue"] = whole.ToString(CultureInfo.InvariantCulture) };
        }

        var d = value.GetDouble();
        if (d == Math.Floor(d) && Math.Abs(d) <= maxSafe)
        {
            return new JsonObject { ["integerValue"] = ((long)d).ToString(CultureInfo.InvariantCulture) };
        }

        return new JsonObject { ["doubleValue"] = d };
    }

    public static JsonNode? FromValue(JsonElement value)
    {
        foreach (var property in value.EnumerateObject())
        {
            switch (property.Name)
            {
                case "stringValue":
                case "referenceValue":
                    return JsonValue.Create(property.Value.GetString());
                case "booleanValue":
                    return JsonValue.Create(property.Value.GetBoolean());
                case "nullValue":
                    return null;
                case "integerValue":
                    return JsonValue.Create(long.Parse(property.Value.GetString()!, CultureInfo.InvariantCulture));
                case "doubleValue":
                    return property.Value.ValueKind == JsonValueKind.String
                        ? JsonValue.Create(double.Parse(property.Value.GetString()!, CultureInfo.InvariantCulture)) // "NaN"/"Infinity"
                        : JsonValue.Create(property.Value.GetDouble());
                case "timestampValue":
                    return JsonValue.Create(TimestampMillis(property.Value.GetString()!));
                case "arrayValue":
                    return property.Value.TryGetProperty("values", out var values)
                        ? new JsonArray(values.EnumerateArray().Select(FromValue).ToArray())
                        : new JsonArray();
                case "mapValue":
                    return property.Value.TryGetProperty("fields", out var fields) ? PlainObject(fields) : new JsonObject();
            }
        }

        return null;
    }

    public static long TimestampMillis(string timestamp) =>
        DateTimeOffset.Parse(timestamp, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal).ToUnixTimeMilliseconds();

    public static string Timestamp(long millis) =>
        DateTimeOffset.FromUnixTimeMilliseconds(millis).UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
}
