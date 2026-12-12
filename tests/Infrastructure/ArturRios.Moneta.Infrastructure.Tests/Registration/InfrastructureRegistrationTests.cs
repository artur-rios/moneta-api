using ArturRios.Billing.Gateway;
using ArturRios.Moneta.Infrastructure.Heimdall;
using ArturRios.Moneta.Infrastructure.Hermes;
using ArturRios.Moneta.Infrastructure.Registration;
using ArturRios.Moneta.Infrastructure.Secrets;
using ArturRios.Moneta.Infrastructure.Tests.Support;
using ArturRios.Moneta.Shared.Email;
using ArturRios.Moneta.Shared.Identity;
using ArturRios.Moneta.Shared.Payments;
using ArturRios.Moneta.Shared.Secrets;
using ArturRios.Util.Test.Attributes;
using Microsoft.Extensions.DependencyInjection;

namespace ArturRios.Moneta.Infrastructure.Tests.Registration;

public class InfrastructureRegistrationTests
{
    [UnitFact]
    public void GivenValidSettings_WhenTheInfrastructureIsAdded_ThenSecretsAreProtectedUnderTheConfiguredKey()
    {
        // Arrange
        var services = new ServiceCollection().AddLogging();

        // Act
        services.AddInfrastructure(TestSettings.Read(TestSettings.Valid()));
        using var provider = services.BuildServiceProvider();

        // Assert
        var protector = provider.GetRequiredService<ISecretProtector>();
        Assert.IsType<AesGcmSecretProtector>(protector);
        Assert.Equal(2, protector.CurrentVersion);
        Assert.Same(protector, provider.GetRequiredService<ISecretProtector>());
        Assert.NotNull(provider.CreateScope().ServiceProvider.GetRequiredService<SecretRotation>());
    }

    [UnitFact]
    public void GivenValidSettings_WhenTheInfrastructureIsAdded_ThenHeimdallAndHermesHaveTheirTypedClients()
    {
        // Arrange
        var services = new ServiceCollection().AddLogging();

        // Act
        services.AddInfrastructure(TestSettings.Read(TestSettings.Valid()));
        using var provider = services.BuildServiceProvider();

        // Assert
        Assert.IsType<HeimdallClient>(provider.GetRequiredService<IHeimdallClient>());
        Assert.IsType<HermesClient>(provider.GetRequiredService<IHermesClient>());
    }

    [UnitFact]
    public void GivenValidSettings_WhenTheInfrastructureIsAdded_ThenStripeIsTheOnePaymentCompany()
    {
        // Arrange
        var services = new ServiceCollection().AddLogging();

        // Act
        services.AddInfrastructure(TestSettings.Read(TestSettings.Valid()));
        using var provider = services.BuildServiceProvider();

        // Assert
        var catalog = provider.GetRequiredService<IPaymentGatewayCatalog>();
        Assert.Equal(["stripe"], catalog.Companies);
        Assert.Equal("stripe", catalog.Find("stripe")?.Company);
        Assert.Single(provider.GetServices<IPaymentGatewayFactory>());
    }
}
