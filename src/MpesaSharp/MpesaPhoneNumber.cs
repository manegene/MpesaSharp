namespace MpesaSharp;

/// <summary>Turns the ways Kenyans write a mobile number into the form Daraja needs.</summary>
public static class MpesaPhoneNumber
{
    /// <summary>
    /// Converts <c>0712345678</c>, <c>0110 123 456</c>, <c>+254 712-345-678</c> or <c>712345678</c>
    /// to <c>254712345678</c>.
    /// </summary>
    /// <exception cref="MpesaValidationException">The text is not a Kenyan mobile number.</exception>
    public static string Normalize(string? phoneNumber) => TryNormalize(phoneNumber, out var normalized)
        ? normalized
        : throw new MpesaValidationException($"'{phoneNumber}' is not a Kenyan mobile number. Use a form such as 0712345678 or 254712345678.");

    /// <summary>Same as <see cref="Normalize"/>, but returns false instead of throwing.</summary>
    public static bool TryNormalize(string? phoneNumber, out string normalized)
    {
        normalized = "";
        if (phoneNumber is null)
            return false;

        Span<char> digits = stackalloc char[12];
        var count = 0;
        foreach (var c in phoneNumber.AsSpan().Trim())
        {
            if (char.IsAsciiDigit(c))
            {
                if (count == digits.Length)
                    return false;
                digits[count++] = c;
            }
            else if (c is not (' ' or '-' or '(' or ')' or '.') && !(c is '+' && count == 0))
            {
                return false;
            }
        }

        ReadOnlySpan<char> number = digits[..count];
        ReadOnlySpan<char> subscriber = number switch
        {
            ['2', '5', '4', .. var rest] when rest.Length == 9 => rest,
            ['0', .. var rest] when rest.Length == 9 => rest,
            _ when number.Length == 9 => number,
            _ => default,
        };

        if (subscriber is not ['7' or '1', ..])
            return false;

        normalized = $"254{subscriber}";
        return true;
    }
}
