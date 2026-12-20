using System.Globalization;

namespace MpesaSharp.Internal;

/// <summary>Formatting and checking of values that go on the wire.</summary>
internal static class Format
{
    /// <summary>Kenya has no daylight saving, so a fixed offset is exact and needs no time zone data.</summary>
    public static readonly TimeSpan NairobiOffset = TimeSpan.FromHours(3);

    private static readonly string[] DateFormats =
    [
        "yyyyMMddHHmmss", "dd.MM.yyyy HH:mm:ss", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm:ss.ff", "yyyy-MM-dd HH:mm",
        "yyyy-MM-dd'T'HH:mm:ss", "dd-MM-yyyy HH:mm", "dd-MM-yyyy", "yyyy-MM-dd", "yyyyMMdd",
    ];

    public static string Timestamp(DateTimeOffset moment) => Nairobi(moment, "yyyyMMddHHmmss");

    public static string Nairobi(DateTimeOffset moment, string format) =>
        moment.ToOffset(NairobiOffset).ToString(format, CultureInfo.InvariantCulture);

    /// <summary>Parses the date formats Daraja uses. They are all Nairobi time unless they say otherwise.</summary>
    public static DateTimeOffset? ParseDate(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        if (DateTime.TryParseExact(text.Trim(), DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var local))
            return new DateTimeOffset(local, NairobiOffset);

        return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var moment)
            ? moment.ToOffset(NairobiOffset)
            : null;
    }

    public static string Amount(decimal amount) => amount > 0
        ? amount.ToString("0.##", CultureInfo.InvariantCulture) is var text && decimal.Parse(text, CultureInfo.InvariantCulture) == amount
            ? text
            : throw new MpesaValidationException($"Amount {amount} has more than two decimal places.")
        : throw new MpesaValidationException($"Amount must be more than zero, but was {amount}.");

    /// <summary>For APIs that only take whole shillings. Refuses cents instead of silently rounding a customer's bill.</summary>
    public static string WholeAmount(decimal amount) => decimal.IsInteger(amount)
        ? Amount(amount)
        : throw new MpesaValidationException($"This API only takes whole shillings, but the amount was {amount}. Round it before you send it.");

    public static string Required(string? value, string name) => string.IsNullOrWhiteSpace(value)
        ? throw new MpesaValidationException($"{name} is required.")
        : value.Trim();

    /// <summary>For values that matter for reconciliation, where cutting the end off would lose information.</summary>
    public static string Limited(string? value, string name, int max) => Required(value, name) is var text && text.Length <= max
        ? text
        : throw new MpesaValidationException($"{name} can be at most {max} characters, but '{value}' has {value!.Trim().Length}.");

    /// <summary>For free text that nobody reconciles on.</summary>
    public static string Cut(string? value, string fallback, int max)
    {
        var text = string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
        return text.Length <= max ? text : text[..max];
    }
}
