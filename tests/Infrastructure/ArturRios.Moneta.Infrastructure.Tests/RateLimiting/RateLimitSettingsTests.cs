using ArturRios.Moneta.Infrastructure.RateLimiting;
using ArturRios.Moneta.Infrastructure.Tests.Support;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Infrastructure.Tests.RateLimiting;

public class RateLimitSettingsTests
{
    [UnitFact]
    public void GivenNoRateLimitSetting_WhenRead_ThenTheDocumentedDefaultsApply()
    {
        // Act
        var limits = TestSettings.Read(TestSettings.Valid()).RateLimits;

        // Assert
        Assert.Equal(new RateLimitBudget(20, TimeSpan.FromSeconds(60)), limits.Address);
        Assert.Equal(new RateLimitBudget(5, TimeSpan.FromSeconds(300)), limits.Target);
    }

    [UnitFact]
    public void GivenEveryRateLimitSetting_WhenRead_ThenEachBudgetTakesItsOwn()
    {
        // Arrange
        var values = TestSettings.Valid();
        values["MONETA_RATE_LIMIT_ADDRESS_PERMIT_LIMIT"] = "40";
        values["MONETA_RATE_LIMIT_ADDRESS_WINDOW_SECONDS"] = "30";
        values["MONETA_RATE_LIMIT_TARGET_PERMIT_LIMIT"] = "3";
        values["MONETA_RATE_LIMIT_TARGET_WINDOW_SECONDS"] = "600";

        // Act
        var settings = TestSettings.Read(values);

        // Assert
        Assert.True(settings.IsValid, string.Join("; ", settings.Problems));
        Assert.Equal(new RateLimitBudget(40, TimeSpan.FromSeconds(30)), settings.RateLimits.Address);
        Assert.Equal(new RateLimitBudget(3, TimeSpan.FromSeconds(600)), settings.RateLimits.Target);
    }

    [UnitTheory]
    [InlineData("MONETA_RATE_LIMIT_ADDRESS_PERMIT_LIMIT", "0")]
    [InlineData("MONETA_RATE_LIMIT_TARGET_WINDOW_SECONDS", "0")]
    [InlineData("MONETA_RATE_LIMIT_TARGET_PERMIT_LIMIT", "many")]
    public void GivenABudgetThatAllowsNothingOrIsNotANumber_WhenRead_ThenItIsAProblem(string name, string value)
    {
        // Act
        var settings = TestSettings.Read(TestSettings.ValidWith(name, value));

        // Assert
        Assert.StartsWith($"{name} is not a whole number from ", Assert.Single(settings.Problems));
    }
}
