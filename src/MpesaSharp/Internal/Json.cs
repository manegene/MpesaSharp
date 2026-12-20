using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace MpesaSharp.Internal;

/// <summary>
/// Lenient reading of Daraja JSON. Safaricom mixes key casing, sends the same field as a string in one API
/// and a number in another, and swaps arrays for single objects, so nothing here assumes one shape.
/// </summary>
internal static class Json
{
    /// <summary>Keeps characters such as '+' in base64 values readable instead of \u002B.</summary>
    public static readonly JsonSerializerOptions WriteOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static JsonElement Parse(string json)
    {
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true });
        return document.RootElement.Clone();
    }

    // Classic extension methods, because params in an extension block gives false nullability warnings in C# 14.
    /// <summary>Finds a property by name, ignoring case. Returns null when it is absent or null.</summary>
    public static JsonElement? Find(this JsonElement element, params string[] names)
    {
        if (element.ValueKind is not JsonValueKind.Object)
            return null;

        foreach (var name in names)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase)
                    && property.Value.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
                    return property.Value;
            }
        }

        return null;
    }

    /// <summary>Reads a string, number or boolean property as text.</summary>
    public static string? Text(this JsonElement element, params string[] names) => element.Find(names)?.AsText();

    public static decimal? Number(this JsonElement element, params string[] names) => ParseNumber(element.Text(names));

    public static string? AsText(this JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.String => element.GetString(),
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        _ => element.GetRawText(),
    };

    /// <summary>Enumerates an array, or treats a single object as an array of one.</summary>
    public static IEnumerable<JsonElement> Items(this JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Array => element.EnumerateArray(),
        JsonValueKind.Object => [element],
        _ => [],
    };

    public static decimal? ParseNumber(string? text) =>
        decimal.TryParse(text, NumberStyles.Number | NumberStyles.AllowExponent, CultureInfo.InvariantCulture, out var value) ? value : null;
}
