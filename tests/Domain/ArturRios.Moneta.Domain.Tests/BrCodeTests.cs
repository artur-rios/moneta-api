using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Domain.Tests;

public class BrCodeTests
{
    private const string RandomKey = "123e4567-e12b-12d1-a456-426655440000";

    /// <summary>The static BR Code Banco Central's manual gives as its example: no amount, no reference.</summary>
    private const string ManualExample =
        "00020126580014br.gov.bcb.pix0136123e4567-e12b-12d1-a456-426655440000" +
        "5204000053039865802BR5913Fulano de Tal6008BRASILIA62070503***63041D3D";

    [UnitFact]
    public void GivenTheManualsExample_WhenBuilt_ThenItIsTheManualsCodeToTheLastCharacter()
    {
        // When
        var code = BrCode.Build(RandomKey, "Fulano de Tal", "BRASILIA", null, null);

        // Then
        Assert.Equal(ManualExample, code);
    }

    [UnitTheory]
    // CRC-16/CCITT-FALSE's published check value.
    [InlineData("123456789", "29B1")]
    // The manual's example, up to and including the CRC's own identifier and length.
    [InlineData("00020126580014br.gov.bcb.pix0136123e4567-e12b-12d1-a456-426655440000" +
                "5204000053039865802BR5913Fulano de Tal6008BRASILIA62070503***6304", "1D3D")]
    // Leading zeros are kept: the field is always four characters.
    [InlineData("00020126360014br.gov.bcb.pix0114+551198765432152040000530398654040.055802BR5904Loja6003Rio" +
                "62060502A16304", "AF10")]
    public void GivenAPayload_WhenItsCrcIsComputed_ThenItIsCrc16CcittInFourUpperCaseHexDigits(string payload,
        string crc) =>
        Assert.Equal(crc, BrCode.Crc16(payload));

    [UnitTheory]
    // A random key, with an amount and a reference.
    [InlineData(RandomKey, "Fulano de Tal", "BRASILIA", 12345L, "MP7K2M9QXT",
        "00020126580014br.gov.bcb.pix0136123e4567-e12b-12d1-a456-426655440000" +
        "5204000053039865406123.455802BR5913Fulano de Tal6008BRASILIA62140510MP7K2M9QXT6304D5C5")]
    // A CPF.
    [InlineData("52998224725", "Jose Conceicao Ltda", "Sao Paulo", 1000L, "AB12CD34EF",
        "00020126330014br.gov.bcb.pix011152998224725520400005303986540510.005802BR5919Jose Conceicao Ltda" +
        "6009Sao Paulo62140510AB12CD34EF630491C9")]
    // A phone, five centavos: the amount always has its two decimal places.
    [InlineData("+5511987654321", "Loja", "Rio", 5L, "A1",
        "00020126360014br.gov.bcb.pix0114+551198765432152040000530398654040.055802BR5904Loja6003Rio62060502A16304AF10")]
    // The longest email key fills the merchant account's 99 characters; the longest reference is 25.
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa@example.com", "Cafe & Cia", "Belem",
        123456789L, "ZZZZZZZZZZZZZZZZZZZZZZZZZ",
        "00020126990014br.gov.bcb.pix0177aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa@example.com" +
        "52040000530398654101234567.895802BR5910Cafe & Cia6005Belem62290525ZZZZZZZZZZZZZZZZZZZZZZZZZ6304EAB3")]
    public void GivenAKeyAnAmountAndAReference_WhenBuilt_ThenTheCodeCarriesThemAsTheStandardWritesThem(string key,
        string name, string city, long amount, string reference, string expected) =>
        Assert.Equal(expected, BrCode.Build(key, name, city, amount, reference));

    [UnitTheory]
    // Accents are written without them: a bank's app reads the fields as plain ASCII.
    [InlineData("José Conceição Ltda", "São Paulo", "Jose Conceicao Ltda", "Sao Paulo")]
    [InlineData("AÇÃO & ÊXITO ÀS ÓTICAS", "BELÉM", "ACAO & EXITO AS OTICAS", "BELEM")]
    // Letters that do not decompose have their usual spelling.
    [InlineData("Straße Øl Æther", "Łódź", "Strasse Ol AEther", "Lodz")]
    // What no ASCII letter stands for is left out, and the spaces it leaves are one.
    [InlineData("Café ☕  Central", "Rio – RJ", "Cafe Central", "Rio RJ")]
    // Line breaks and tabs are spaces.
    [InlineData("Loja\tda\nAna", " Natal ", "Loja da Ana", "Natal")]
    public void GivenANameAndACityOutsideTheCodesCharacters_WhenBuilt_ThenTheyAreWrittenInPlainAscii(string name,
        string city, string writtenName, string writtenCity)
    {
        // When
        var fields = Fields(BrCode.Build(RandomKey, name, city, 1000, "ABC"));

        // Then
        Assert.Equal(writtenName, fields["59"]);
        Assert.Equal(writtenCity, fields["60"]);
    }

    [UnitFact]
    public void GivenANameAndACityThatGrowPastTheirLengths_WhenBuilt_ThenTheyStopAtTwentyFiveAndFifteen()
    {
        // Given: 25 and 15 characters as typed, longer once the sharp s is written as two letters.
        var name = new string('ß', 25);
        var city = new string('ß', 15);

        // When
        var fields = Fields(BrCode.Build(RandomKey, name, city, 1000, "ABC"));

        // Then
        Assert.Equal(new string('s', 25), fields["59"]);
        Assert.Equal(new string('s', 15), fields["60"]);
    }

    [UnitFact]
    public void GivenANameAndACityWithNoCharacterTheCodeCarries_WhenBuilt_ThenTheFieldsAreStillThere()
    {
        // When: both fields are mandatory in the code, whatever the Owner typed.
        var fields = Fields(BrCode.Build(RandomKey, "日本語", "東京", 1000, "ABC"));

        // Then
        Assert.Equal(BrCode.NameFallback, fields["59"]);
        Assert.Equal(BrCode.CityFallback, fields["60"]);
    }

    [UnitFact]
    public void GivenACode_WhenReadFieldByField_ThenItHasTheStaticPixFieldsInOrderAndNothingElse()
    {
        // When
        var code = BrCode.Build("loja@example.com", "Loja da Ana", "Natal", 19990, "MP12345678");
        var fields = Fields(code);

        // Then
        Assert.Equal(["00", "26", "52", "53", "54", "58", "59", "60", "62", "63"], fields.Keys);
        Assert.Equal("01", fields["00"]);
        Assert.Equal("0014br.gov.bcb.pix0116loja@example.com", fields["26"]);
        Assert.Equal("0000", fields["52"]);
        Assert.Equal("986", fields["53"]);
        Assert.Equal("199.90", fields["54"]);
        Assert.Equal("BR", fields["58"]);
        Assert.Equal("Loja da Ana", fields["59"]);
        Assert.Equal("Natal", fields["60"]);
        Assert.Equal("0510MP12345678", fields["62"]);
        Assert.Equal(BrCode.Crc16(code[..^4]), fields["63"]);
    }

    [UnitTheory]
    [InlineData(0L)]
    [InlineData(-1L)]
    public void GivenAnAmountOfZeroOrLess_WhenBuilt_ThenItIsRefused(long amount) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => BrCode.Build(RandomKey, "Loja", "Natal", amount, "ABC"));

    [UnitTheory]
    [InlineData("")]
    [InlineData("AB-12")]
    [InlineData("AB 12")]
    [InlineData("ÁB12")]
    [InlineData("ABCDEFGHIJKLMNOPQRSTUVWXYZ")]
    public void GivenAReferenceThatIsNotUpToTwentyFiveLettersAndDigits_WhenBuilt_ThenItIsRefused(string reference) =>
        Assert.Throws<ArgumentException>(() => BrCode.Build(RandomKey, "Loja", "Natal", 1000, reference));

    [UnitFact]
    public void GivenNothing_WhenAReferenceIsGenerated_ThenItIsShortUnambiguousAndNeverTheSame()
    {
        // When
        var references = Enumerable.Range(0, 200).Select(_ => BrCode.NewReference()).ToList();

        // Then: letters and digits a person reads off a bank statement without mistaking one for another.
        Assert.All(references, reference =>
        {
            Assert.Equal(BrCode.ReferenceLength, reference.Length);
            Assert.True(reference.Length <= BrCode.ReferenceMaxLength);
            Assert.Matches("^[2-9A-HJ-NP-Z]+$", reference);
        });
        Assert.Equal(references.Count, references.Distinct().Count());
    }

    /// <summary>The code's top-level fields, read as the standard writes them: identifier, length, value.</summary>
    private static Dictionary<string, string> Fields(string code)
    {
        var fields = new Dictionary<string, string>();

        for (var at = 0; at < code.Length;)
        {
            var length = int.Parse(code.AsSpan(at + 2, 2), System.Globalization.CultureInfo.InvariantCulture);
            fields.Add(code.Substring(at, 2), code.Substring(at + 4, length));
            at += 4 + length;
        }

        return fields;
    }
}
