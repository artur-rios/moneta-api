using System.Text.RegularExpressions;

namespace ArturRios.Moneta.Domain;

/// <summary>
///     Pix keys (FR-PA-14, UC-11 step 3), in the five kinds the Pix standard has, each written the way the standard's
///     directory and the BR Code write it:
///     <list type="bullet">
///         <item>a CPF, its 11 digits, or a CNPJ, its 14 characters, with valid check digits (<see cref="TaxNumbers" />);</item>
///         <item>an email address, in lower case, of at most 77 characters;</item>
///         <item>a phone, as a plus sign, the country and the number, digits only: <c>+5511987654321</c>;</item>
///         <item>a random key, a UUID in lower case with its dashes.</item>
///     </list>
///     A key is taken with the punctuation people write it with, a CPF's and CNPJ's dots, slash and dash, a phone's
///     spaces, brackets and dashes, and in any case, and is kept without them, as a seller's tax number is. A phone
///     always carries its plus sign and country: eleven digits alone are a CPF, which is how the standard tells them
///     apart. Whether the key exists in the directory is not checked: only the seller's bank could say.
/// </summary>
public static partial class PixKeys
{
    /// <summary>The longest email the Pix directory takes as a key.</summary>
    public const int EmailMaxLength = 77;

    public static bool IsValid(string? key) => Normalize(key) is not null;

    /// <summary>The key as the Pix standard writes it, or null when it is none of the five kinds.</summary>
    public static string? Normalize(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return null;
        }

        var trimmed = key.Trim();

        if (trimmed[0] == '+')
        {
            var phone = new string([.. trimmed.Where(c => c is not (' ' or '(' or ')' or '-' or '.'))]);

            return Phone().IsMatch(phone) ? phone : null;
        }

        if (trimmed.Contains('@'))
        {
            var email = trimmed.ToLowerInvariant();

            return email.Length <= EmailMaxLength && Email().IsMatch(email) ? email : null;
        }

        if (RandomKey().IsMatch(trimmed))
        {
            return trimmed.ToLowerInvariant();
        }

        return TaxNumbers.IsValidBrazilian(trimmed) ? TaxNumbers.Normalize(trimmed, "BR") : null;
    }

    /// <summary>E.164: the country, which never starts with zero, and the number, 3 to 15 digits in all.</summary>
    [GeneratedRegex(@"^\+[1-9][0-9]{2,14}\z", RegexOptions.CultureInvariant)]
    private static partial Regex Phone();

    /// <summary>The form HTML gives an email address, which the Pix directory follows, with a dotted domain.</summary>
    [GeneratedRegex(
        @"^[a-z0-9.!#$%&'*+/=?^_`{|}~-]+@[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?(?:\.[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?)+\z",
        RegexOptions.CultureInvariant)]
    private static partial Regex Email();

    [GeneratedRegex(@"^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\z",
        RegexOptions.CultureInvariant)]
    private static partial Regex RandomKey();
}
