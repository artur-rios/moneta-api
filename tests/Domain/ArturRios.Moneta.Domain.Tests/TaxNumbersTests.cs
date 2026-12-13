using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Domain.Tests;

public class TaxNumbersTests
{
    [UnitTheory]
    [InlineData("529.982.247-25", "52998224725")]
    [InlineData("52998224725", "52998224725")]
    [InlineData("11.222.333/0001-81", "11222333000181")]
    [InlineData(" 11222333000181 ", "11222333000181")]
    [InlineData("12.ABC.345/01DE-35", "12ABC34501DE35")]
    [InlineData("12.abc.345/01de-35", "12ABC34501DE35")]
    public void GivenAValidCpfOrCnpj_WhenCheckedAsBrazilian_ThenItIsValidAndNormalized(string number, string normalized)
    {
        // When
        var valid = TaxNumbers.IsValidBrazilian(number);

        // Then
        Assert.True(valid);
        Assert.Equal(normalized, TaxNumbers.Normalize(number, "BR"));
    }

    [UnitTheory]
    [InlineData("529.982.247-24")]
    [InlineData("11.222.333/0001-80")]
    [InlineData("12.ABC.345/01DE-36")]
    [InlineData("12.ABC.345/01DE-3A")]
    [InlineData("00000000000")]
    [InlineData("11111111111111")]
    [InlineData("5299822472")]
    [InlineData("529982247255")]
    [InlineData("52998224725x")]
    [InlineData("")]
    public void GivenSomethingElse_WhenCheckedAsBrazilian_ThenItIsNotValid(string number)
    {
        Assert.False(TaxNumbers.IsValidBrazilian(number));
    }

    [UnitFact]
    public void GivenAnotherCountrysNumber_WhenNormalized_ThenOnlyItsEdgesAreTrimmed()
    {
        Assert.Equal("DE 123/456", TaxNumbers.Normalize("  DE 123/456 ", "DE"));
    }
}
