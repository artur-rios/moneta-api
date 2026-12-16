using ArturRios.Moneta.WebApi.Security;
using ArturRios.Util.Test.Attributes;
using Microsoft.AspNetCore.Http;

namespace ArturRios.Moneta.WebApi.Tests.Security;

public class ApiSurfacesTests
{
    [UnitTheory]
    [InlineData("/api/v1/checkouts", ApiSurface.AppApi)]
    [InlineData("/API/V1/customers/1", ApiSurface.AppApi)]
    [InlineData("/api/v1", ApiSurface.AppApi)]
    [InlineData("/api/sellers", ApiSurface.UiApi)]
    [InlineData("/api/v10/sellers", ApiSurface.UiApi)]
    [InlineData("/api/about", ApiSurface.UiApi)]
    [InlineData("/webhooks/stripe/8d4a6f3e", ApiSurface.Webhooks)]
    [InlineData("/healthcheck", ApiSurface.None)]
    [InlineData("/apiv1", ApiSurface.None)]
    public void GivenAPath_WhenItsSurfaceIsAsked_ThenItIsTheOneItsPrefixNames(string path, ApiSurface expected)
    {
        // Act
        var surface = ApiSurfaces.Of(new PathString(path));

        // Assert
        Assert.Equal(expected, surface);
    }
}
