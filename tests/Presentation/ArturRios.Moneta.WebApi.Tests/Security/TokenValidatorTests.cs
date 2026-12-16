using System.Security.Cryptography;
using System.Text;
using ArturRios.Moneta.Shared.Apps;
using ArturRios.Moneta.Shared.Customers;
using ArturRios.Moneta.Shared.Identity;
using ArturRios.Moneta.WebApi.Security;
using ArturRios.Util.Test.Attributes;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace ArturRios.Moneta.WebApi.Tests.Security;

public class TokenValidatorTests
{
    private static readonly Guid s_identity = Guid.Parse("11111111-2222-4333-8444-555555555555");

    /// <summary>A request to <paramref name="path" />, whose services hold <paramref name="resolvers" /> alone.</summary>
    private static HttpContext On(string path, params object[] resolvers)
    {
        var services = new ServiceCollection();

        foreach (var resolver in resolvers)
        {
            switch (resolver)
            {
                case IApiKeyResolver apiKeys:
                    services.AddSingleton(apiKeys);
                    break;
                case ICustomerSessionResolver sessions:
                    services.AddSingleton(sessions);
                    break;
            }
        }

        var context = new DefaultHttpContext { RequestServices = services.BuildServiceProvider() };
        context.Request.Path = path;

        return context;
    }

    private static HeimdallTokenValidator Heimdall(HeimdallTokenReading reading)
    {
        var reader = new Mock<IHeimdallTokenReader>();
        reader.Setup(r => r.ReadAsync("heimdall-token", It.IsAny<CancellationToken>())).ReturnsAsync(reading);

        return new HeimdallTokenValidator(reader.Object);
    }

    [UnitTheory]
    [InlineData(HeimdallRole.Member, CallerKind.Member)]
    [InlineData(HeimdallRole.ScopeAdmin, CallerKind.PlatformAdmin)]
    public async Task GivenATrustedHeimdallTokenOnTheUiApi_WhenValidated_ThenItIsTheMemberOrThePlatformAdmin(
        HeimdallRole role, CallerKind expected)
    {
        // Arrange
        var validator = Heimdall(HeimdallTokenReading.Trusted(new HeimdallIdentity(s_identity, role)));

        // Act
        var result = await validator.ValidateAsync("heimdall-token", On("/api/sellers"));

        // Assert
        var caller = Assert.IsType<MonetaCaller>(result.User);
        Assert.Equal(expected, caller.Kind);
        Assert.Equal(s_identity, caller.Id);
        Assert.Equal((int)expected, caller.RoleId);
    }

    [UnitTheory]
    [InlineData("/api/v1/checkouts")]
    [InlineData("/webhooks/stripe/x")]
    public async Task GivenATrustedHeimdallTokenOffTheUiApi_WhenValidated_ThenItIsRefused(string path)
    {
        // Arrange
        var validator = Heimdall(HeimdallTokenReading.Trusted(new HeimdallIdentity(s_identity, HeimdallRole.Member)));

        // Act
        var result = await validator.ValidateAsync("heimdall-token", On(path));

        // Assert
        Assert.Null(result.User);
    }

    [UnitFact]
    public async Task GivenAHeimdallTokenOutsideMonetasScope_WhenValidated_ThenItIsRefused()
    {
        // Act
        var result = await Heimdall(HeimdallTokenReading.OutsideScope).ValidateAsync("heimdall-token", On("/api/sellers"));

        // Assert
        Assert.Null(result.User);
        Assert.NotNull(result.Error);
    }

    [UnitFact]
    public async Task GivenAnApiKeyAResolverKnowsOnTheAppApi_WhenValidated_ThenItIsThatApp()
    {
        // Arrange
        const string key = "mnt_live_unit_tests_key";
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
        var integration = Guid.NewGuid();
        var resolver = new Mock<IApiKeyResolver>();
        resolver.Setup(r => r.ResolveAsync(hash, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ApiKeyOwner(integration, Guid.NewGuid()));

        // Act
        var result = await new ApiKeyValidator().ValidateAsync(key, On("/api/v1/checkouts", resolver.Object));

        // Assert
        var caller = Assert.IsType<MonetaCaller>(result.User);
        Assert.Equal(CallerKind.App, caller.Kind);
        Assert.Equal(integration, caller.Id);
    }

    [UnitFact]
    public async Task GivenNoApiKeyResolver_WhenAKeyIsValidated_ThenItIsRefused()
    {
        // Act
        var result = await new ApiKeyValidator().ValidateAsync("mnt_live_any", On("/api/v1/checkouts"));

        // Assert
        Assert.Null(result.User);
    }

    [UnitFact]
    public async Task GivenAnApiKeyOnTheUiApi_WhenValidated_ThenItIsRefusedWithoutAskingTheResolver()
    {
        // Arrange
        var resolver = new Mock<IApiKeyResolver>(MockBehavior.Strict);

        // Act
        var result = await new ApiKeyValidator().ValidateAsync("mnt_live_any", On("/api/sellers", resolver.Object));

        // Assert
        Assert.Null(result.User);
    }

    [UnitFact]
    public async Task GivenACustomerSessionTokenAResolverKnowsOnTheUiApi_WhenValidated_ThenItIsThatCustomer()
    {
        // Arrange
        var session = Guid.NewGuid();
        var resolver = new Mock<ICustomerSessionResolver>();
        resolver.Setup(r => r.ResolveAsync("session-token", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CustomerSessionOwner(session, Guid.NewGuid(), Guid.NewGuid()));

        // Act
        var result = await new CustomerSessionValidator()
            .ValidateAsync("session-token", On("/api/customer/subscriptions", resolver.Object));

        // Assert
        var caller = Assert.IsType<MonetaCaller>(result.User);
        Assert.Equal(CallerKind.Customer, caller.Kind);
        Assert.Equal(session, caller.Id);
    }

    [UnitTheory]
    [InlineData("/api/v1/checkouts")]
    [InlineData("/webhooks/stripe/x")]
    public async Task GivenACustomerSessionTokenOffTheUiApi_WhenValidated_ThenItIsRefused(string path)
    {
        // Arrange
        var resolver = new Mock<ICustomerSessionResolver>(MockBehavior.Strict);

        // Act
        var result = await new CustomerSessionValidator().ValidateAsync("session-token", On(path, resolver.Object));

        // Assert
        Assert.Null(result.User);
    }
}
