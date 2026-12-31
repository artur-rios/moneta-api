using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Domain.Tests;

public class PixKeysTests
{
    [UnitTheory]
    // A CPF, with or without its punctuation.
    [InlineData("529.982.247-25", "52998224725")]
    [InlineData(" 52998224725 ", "52998224725")]
    // A CNPJ, numeric or alphanumeric.
    [InlineData("11.222.333/0001-81", "11222333000181")]
    [InlineData("11222333000181", "11222333000181")]
    [InlineData("12.abc.345/01de-35", "12ABC34501DE35")]
    // An email, in lower case.
    [InlineData("loja@example.com", "loja@example.com")]
    [InlineData(" Loja.Pix+1@Example.COM ", "loja.pix+1@example.com")]
    // A phone, as the Pix standard writes it: a plus sign, the country and the number.
    [InlineData("+5511987654321", "+5511987654321")]
    [InlineData("+55 (11) 98765-4321", "+5511987654321")]
    [InlineData("+351 912 345 678", "+351912345678")]
    // A random key, in lower case.
    [InlineData("123e4567-e89b-12d3-a456-426655440000", "123e4567-e89b-12d3-a456-426655440000")]
    [InlineData("123E4567-E89B-12D3-A456-426655440000", "123e4567-e89b-12d3-a456-426655440000")]
    public void GivenAPixKey_WhenNormalized_ThenItIsWrittenAsThePixStandardWritesIt(string key, string normalized)
    {
        // When
        var result = PixKeys.Normalize(key);

        // Then
        Assert.Equal(normalized, result);
        Assert.True(PixKeys.IsValid(key));
    }

    [UnitTheory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    // A CPF or CNPJ whose check digits are wrong, or of one repeated digit.
    [InlineData("529.982.247-24")]
    [InlineData("11.222.333/0001-80")]
    [InlineData("11111111111")]
    // A phone without its plus sign and country is read as a CPF, which it is not.
    [InlineData("11987654321")]
    [InlineData("5511987654321")]
    [InlineData("(11) 98765-4321")]
    // A phone whose country starts with zero, with a letter, too short or too long.
    [InlineData("+0511987654321")]
    [InlineData("+55 11 98765-432a")]
    [InlineData("+55")]
    [InlineData("+5511987654321000")]
    [InlineData("+55+11987654321")]
    // Not an email address.
    [InlineData("loja@")]
    [InlineData("@example.com")]
    [InlineData("lo ja@example.com")]
    [InlineData("loja@example..com")]
    [InlineData("loja@@example.com")]
    [InlineData("Loja <loja@example.com>")]
    // A random key without its dashes, with a letter that is not hexadecimal, or in braces.
    [InlineData("123e4567e89b12d3a456426655440000")]
    [InlineData("123e4567-e89b-12d3-a456-42665544000g")]
    [InlineData("{123e4567-e89b-12d3-a456-426655440000}")]
    [InlineData("just some words")]
    public void GivenSomethingElse_WhenNormalized_ThenItIsNotAPixKey(string? key)
    {
        // When
        var result = PixKeys.Normalize(key);

        // Then
        Assert.Null(result);
        Assert.False(PixKeys.IsValid(key));
    }

    [UnitFact]
    public void GivenAnEmailOfSeventySevenCharacters_WhenOneMoreIsAdded_ThenItIsNoLongerAPixKey()
    {
        // Given
        var longest = $"{new string('a', 65)}@example.com";

        // When
        var kept = PixKeys.Normalize(longest);
        var refused = PixKeys.Normalize($"a{longest}");

        // Then
        Assert.Equal(PixKeys.EmailMaxLength, longest.Length);
        Assert.Equal(longest, kept);
        Assert.Null(refused);
    }
}
