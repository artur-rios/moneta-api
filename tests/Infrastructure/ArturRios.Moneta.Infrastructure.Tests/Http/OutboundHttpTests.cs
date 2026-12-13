using ArturRios.Moneta.Infrastructure.Configuration;
using ArturRios.Moneta.Infrastructure.Http;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Infrastructure.Tests.Http;

public class OutboundHttpTests
{
    [UnitFact]
    public void GivenTheOutboundBounds_WhenAHandlerIsMade_ThenItFollowsNoRedirectAndBoundsTheConnection()
    {
        // Arrange
        var settings = new OutboundHttpSettings(TimeSpan.FromSeconds(7), 4096);

        // Act
        using var handler = OutboundHttp.CreateHandler(settings);

        // Assert
        Assert.False(handler.AllowAutoRedirect);
        Assert.Equal(TimeSpan.FromSeconds(7), handler.ConnectTimeout);
        Assert.False(handler.UseCookies);
    }
}
