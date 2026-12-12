using ArturRios.Moneta.Infrastructure.Configuration;
using ArturRios.Moneta.Infrastructure.Secrets;
using ArturRios.Moneta.Shared.Secrets;
using Microsoft.Extensions.DependencyInjection;

namespace ArturRios.Moneta.Infrastructure.Registration;

public static class InfrastructureRegistration
{
    /// <summary>Registers what the infrastructure provides, from settings already checked.</summary>
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, ServerSettings settings)
    {
        services.AddSingleton(settings.Secrets);
        services.AddSingleton<AesGcmSecretProtector>();
        services.AddSingleton<ISecretProtector>(provider => provider.GetRequiredService<AesGcmSecretProtector>());
        services.AddScoped<SecretRotation>();

        return services;
    }
}
