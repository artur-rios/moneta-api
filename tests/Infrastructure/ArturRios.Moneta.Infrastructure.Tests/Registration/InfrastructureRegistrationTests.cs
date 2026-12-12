using ArturRios.Moneta.Infrastructure.Registration;
using ArturRios.Moneta.Infrastructure.Secrets;
using ArturRios.Moneta.Infrastructure.Tests.Support;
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
        var services = new ServiceCollection();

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
}
