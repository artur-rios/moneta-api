using ArturRios.Moneta.Data.Configuration;
using ArturRios.Moneta.Shared.Secrets;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Infrastructure.Apps;

/// <summary>
///     The integrations' signing secrets as a stored secret set (IR-08): every endpoint not under the current master key
///     is decrypted and encrypted again under it.
/// </summary>
public sealed class WebhookEndpointSecrets(AppDbContext context) : IStoredSecretSet
{
    public async Task<SecretRotationReport> RotateAsync(ISecretProtector protector, CancellationToken cancellationToken)
    {
        var stale = await context.WebhookEndpoints
            .Where(x => x.KeyVersion != protector.CurrentVersion)
            .ToListAsync(cancellationToken);
        var remaining = 0;

        foreach (var endpoint in stale)
        {
            try
            {
                endpoint.StoreSecret(protector.Protect(protector.Unprotect(endpoint.Secret)), protector.CurrentVersion);
            }
            catch (SecretUnreadableException)
            {
                remaining++;
            }
        }

        await context.SaveChangesAsync(cancellationToken);

        return new SecretRotationReport(stale.Count - remaining, remaining);
    }
}
