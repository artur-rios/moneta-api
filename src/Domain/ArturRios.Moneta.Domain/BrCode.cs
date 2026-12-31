using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace ArturRios.Moneta.Domain;

/// <summary>
///     The BR Code of a manual Pix payment (FR-CK-19, BR-15): the text a customer copies into their bank's app, and the
///     content of the QR code the checkout shows. It is the static Pix code of Banco Central's <i>Manual de Padrões para
///     Iniciação do Pix</i>, an EMV merchant-presented code: fields of a two-digit identifier, a two-digit length and a
///     value, closed by a CRC.
///     <list type="bullet">
///         <item><c>00</c> the format, <c>01</c>;</item>
///         <item>
///             <c>26</c> the Pix account: <c>00</c> the arrangement, <c>br.gov.bcb.pix</c>, and <c>01</c> the key, as
///             <see cref="PixKeys.Normalize" /> writes it (99 characters at most, which the longest email key fills);
///         </item>
///         <item><c>52</c> the category, <c>0000</c>; <c>53</c> the currency, <c>986</c> (BRL);</item>
///         <item><c>54</c> the amount, in reais with a point and two decimal places;</item>
///         <item><c>58</c> the country, <c>BR</c>; <c>59</c> the receiver's name, 25 characters at most; <c>60</c> the city, 15;</item>
///         <item><c>62</c> the additional data: <c>05</c> the reference, up to 25 letters and digits, or <c>***</c> for none;</item>
///         <item><c>63</c> the CRC-16/CCITT-FALSE of everything before it and its own <c>6304</c>, in four hexadecimal digits.</item>
///     </list>
///     The point of initiation (<c>01</c>) is left out, as the manual's own example of a static code leaves it. Nothing
///     here calls a bank: the code is text computed from the seller's setting.
/// </summary>
public static class BrCode
{
    /// <summary>The longest reference a static code carries (its field 62-05).</summary>
    public const int ReferenceMaxLength = 25;

    /// <summary>The length of the references Moneta generates: short enough to read off a bank statement.</summary>
    public const int ReferenceLength = 10;

    /// <summary>What the standard writes when a code has no reference.</summary>
    public const string NoReference = "***";

    /// <summary>The name written when nothing of the receiver's can be: the field is mandatory.</summary>
    public const string NameFallback = "RECEBEDOR";

    /// <summary>The city written when nothing of the receiver's can be: the field is mandatory.</summary>
    public const string CityFallback = "BRASIL";

    private const int NameMaxLength = 25;
    private const int CityMaxLength = 15;

    /// <summary>Digits and capital letters without 0, O, 1 and I, which a person mistakes for one another.</summary>
    private const string ReferenceAlphabet = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ";

    /// <summary>Latin letters Unicode does not decompose into a plain letter and a mark, as they are usually written.</summary>
    private static readonly Dictionary<char, string> s_spellings = new()
    {
        ['ß'] = "ss",
        ['ẞ'] = "SS",
        ['Æ'] = "AE",
        ['æ'] = "ae",
        ['Œ'] = "OE",
        ['œ'] = "oe",
        ['Ø'] = "O",
        ['ø'] = "o",
        ['Đ'] = "D",
        ['đ'] = "d",
        ['Ð'] = "D",
        ['ð'] = "d",
        ['Ł'] = "L",
        ['ł'] = "l",
        ['Þ'] = "Th",
        ['þ'] = "th"
    };

    /// <summary>
    ///     The code for <paramref name="amount" />, in centavos, to <paramref name="pixKey" />, under
    ///     <paramref name="reference" />. The name and the city are written as <see cref="Plain" /> writes them. No
    ///     amount leaves the payer to type one, and no reference is written <see cref="NoReference" />.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The amount is zero or less.</exception>
    /// <exception cref="ArgumentException">The reference is not 1 to 25 ASCII letters and digits.</exception>
    public static string Build(string pixKey, string receiverName, string receiverCity, long? amount, string? reference)
    {
        if (amount is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(amount), amount, "A Pix payment is of more than zero.");
        }

        if (reference is not null && !IsReference(reference))
        {
            throw new ArgumentException("A reference is 1 to 25 letters and digits.", nameof(reference));
        }

        var payload = new StringBuilder()
            .Append(Field("00", "01"))
            .Append(Field("26", Field("00", "br.gov.bcb.pix") + Field("01", pixKey)))
            .Append(Field("52", "0000"))
            .Append(Field("53", "986"));

        if (amount is { } centavos)
        {
            payload.Append(Field("54", string.Create(CultureInfo.InvariantCulture, $"{centavos / 100}.{centavos % 100:00}")));
        }

        payload
            .Append(Field("58", "BR"))
            .Append(Field("59", Plain(receiverName, NameMaxLength, NameFallback)))
            .Append(Field("60", Plain(receiverCity, CityMaxLength, CityFallback)))
            .Append(Field("62", Field("05", reference ?? NoReference)))
            .Append("6304");

        return payload.Append(Crc16(payload.ToString())).ToString();
    }

    /// <summary>
    ///     CRC-16/CCITT-FALSE (polynomial <c>0x1021</c>, initial value <c>0xFFFF</c>) of <paramref name="payload" />,
    ///     in four upper-case hexadecimal digits.
    /// </summary>
    public static string Crc16(string payload)
    {
        var crc = 0xFFFF;

        foreach (var octet in Encoding.UTF8.GetBytes(payload))
        {
            crc ^= octet << 8;

            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 0x8000) != 0 ? ((crc << 1) ^ 0x1021) & 0xFFFF : (crc << 1) & 0xFFFF;
            }
        }

        return crc.ToString("X4", CultureInfo.InvariantCulture);
    }

    /// <summary>
    ///     A reference for one payment (FR-CK-19): <see cref="ReferenceLength" /> random characters of an alphabet with
    ///     no two alike, which the seller finds beside the amount in their bank statement.
    /// </summary>
    public static string NewReference() => RandomNumberGenerator.GetString(ReferenceAlphabet, ReferenceLength);

    /// <summary>Whether <paramref name="reference" /> is 1 to 25 ASCII letters and digits, all a static code's reference takes.</summary>
    public static bool IsReference(string reference) =>
        reference.Length is > 0 and <= ReferenceMaxLength && reference.All(char.IsAsciiLetterOrDigit);

    /// <summary>
    ///     <paramref name="text" /> in the printable ASCII a code's fields are read as, at most
    ///     <paramref name="maxLength" /> characters: an accented letter loses its accent (<c>São</c> is written
    ///     <c>Sao</c>), a letter with a usual spelling takes it (<c>ß</c> is <c>ss</c>), any other character outside the
    ///     set is left out, and spaces, tabs and line breaks become single spaces. The case is kept. Text with nothing
    ///     left is written <paramref name="fallback" />.
    /// </summary>
    public static string Plain(string text, int maxLength, string fallback)
    {
        var plain = new StringBuilder(text.Length);

        foreach (var character in text.Normalize(NormalizationForm.FormD))
        {
            if (s_spellings.TryGetValue(character, out var spelling))
            {
                plain.Append(spelling);
            }
            else if (char.IsWhiteSpace(character))
            {
                plain.Append(' ');
            }
            else if (character is > ' ' and <= '~')
            {
                plain.Append(character);
            }
        }

        var words = plain.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var written = string.Join(' ', words);

        if (written.Length > maxLength)
        {
            written = written[..maxLength].TrimEnd();
        }

        return written.Length == 0 ? fallback : written;
    }

    private static string Field(string id, string value) =>
        string.Create(CultureInfo.InvariantCulture, $"{id}{value.Length:00}{value}");
}
