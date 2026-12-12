using ArturRios.Moneta.WebApi.Documentation;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.WebApi.Tests.Documentation;

public class OpenApiSecurityTests
{
    [UnitTheory]
    [InlineData("/api/v1/checkouts", false, SwaggerConfiguration.ApiKeyScheme)]
    [InlineData("/api/sellers", false, SwaggerConfiguration.UiTokenScheme)]
    [InlineData("/api/customer/subscriptions", false, SwaggerConfiguration.UiTokenScheme)]
    [InlineData("/api/about", true, null)]
    [InlineData("/api/v1/checkouts", true, null)]
    [InlineData("/webhooks/stripe/{accountId}", true, null)]
    [InlineData("/healthcheck", true, null)]
    public void GivenAnOperation_WhenItsSecurityIsDocumented_ThenItIsTheSchemeItsSurfaceAccepts(
        string path, bool anonymous, string? expected)
    {
        // Act
        var scheme = SecurityDocumentFilter.SchemeFor(path, anonymous);

        // Assert
        Assert.Equal(expected, scheme);
    }
}
