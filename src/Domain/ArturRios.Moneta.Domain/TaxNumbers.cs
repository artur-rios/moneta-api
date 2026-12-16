namespace ArturRios.Moneta.Domain;

/// <summary>
///     Brazilian tax numbers (FR-ST-02): an 11-digit CPF, or a 14-character CNPJ, numeric or, since July 2026,
///     alphanumeric (12 characters of 0–9 and A–Z, then two check digits). The check digits are modulo 11 over each
///     character's ASCII code minus 48, which for digits is their value.
/// </summary>
public static class TaxNumbers
{
    /// <summary>The longest tax number accepted, for any country.</summary>
    public const int MaxLength = 32;

    /// <summary>
    ///     A Brazilian number without its punctuation, letters in upper case; any other country's trimmed.
    /// </summary>
    public static string Normalize(string number, string? country) => country == "BR"
        ? new string([.. number.Where(char.IsAsciiLetterOrDigit).Select(char.ToUpperInvariant)])
        : number.Trim();

    public static bool IsValidBrazilian(string number)
    {
        if (number.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('.' or '/' or '-' or ' ')))
        {
            return false;
        }

        var normalized = Normalize(number, "BR");

        return normalized.Length switch
        {
            11 => normalized.All(char.IsAsciiDigit) && Checks(normalized, 9, [10, 9, 8, 7, 6, 5, 4, 3, 2]),
            14 => normalized[12..].All(char.IsAsciiDigit) &&
                  Checks(normalized, 12, [5, 4, 3, 2, 9, 8, 7, 6, 5, 4, 3, 2]),
            _ => false
        };
    }

    private static bool Checks(string number, int body, int[] weights)
    {
        // A number of one repeated character passes the arithmetic but is never issued.
        if (number.All(c => c == number[0]))
        {
            return false;
        }

        return Digit(number, body, weights) == number[body] - '0' &&
               Digit(number, body + 1, [weights[0] + 1, .. weights]) == number[body + 1] - '0';
    }

    private static int Digit(string number, int length, int[] weights)
    {
        var sum = 0;

        for (var i = 0; i < length; i++)
        {
            sum += (number[i] - '0') * weights[i];
        }

        var remainder = sum % 11;

        return remainder < 2 ? 0 : 11 - remainder;
    }
}
