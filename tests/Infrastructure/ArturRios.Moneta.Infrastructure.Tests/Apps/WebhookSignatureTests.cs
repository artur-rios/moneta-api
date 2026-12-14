using System.Net;
using ArturRios.Moneta.Infrastructure.Apps;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Infrastructure.Tests.Apps;

public class WebhookSignatureTests
{
    [UnitFact]
    public void GivenStandardWebhooksTestVector_WhenItIsSigned_ThenTheSignatureMatchesTheSpecification()
    {
        // When
        var signature = WebhookSignature.Sign("whsec_MfKQ9r8GKYqrTwjUPD8ILPZIo2LaLaSw", "msg_p5jXN8AQM9LWM0D4loKWxJek",
            1614265330, """{"test": 2432232314}""");

        // Then
        Assert.Equal("v1,g0hM9SsE+OTPJTGt/tmIKtSyZlE3uFJELVlNIOLJ1OE=", signature);
    }

    [UnitTheory]
    [InlineData("127.0.0.1")]
    [InlineData("10.1.2.3")]
    [InlineData("172.16.0.1")]
    [InlineData("172.31.255.255")]
    [InlineData("192.168.1.1")]
    [InlineData("169.254.169.254")]
    [InlineData("100.64.0.1")]
    [InlineData("0.0.0.0")]
    [InlineData("224.0.0.1")]
    [InlineData("255.255.255.255")]
    [InlineData("::1")]
    [InlineData("::")]
    [InlineData("fe80::1")]
    [InlineData("fc00::1")]
    [InlineData("fd12:3456::1")]
    [InlineData("ff02::1")]
    [InlineData("::ffff:10.0.0.1")]
    [InlineData("::ffff:127.0.0.1")]
    public void GivenANonPublicAddress_WhenItIsChecked_ThenItIsRefused(string address) =>
        Assert.False(PublicAddresses.IsPublic(IPAddress.Parse(address)));

    [UnitTheory]
    [InlineData("93.184.216.34")]
    [InlineData("172.32.0.1")]
    [InlineData("100.128.0.1")]
    [InlineData("2606:2800:220:1:248:1893:25c8:1946")]
    [InlineData("::ffff:93.184.216.34")]
    public void GivenAPublicAddress_WhenItIsChecked_ThenItIsAllowed(string address) =>
        Assert.True(PublicAddresses.IsPublic(IPAddress.Parse(address)));
}
