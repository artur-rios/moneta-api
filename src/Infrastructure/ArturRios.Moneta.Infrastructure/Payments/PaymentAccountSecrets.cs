using ArturRios.Moneta.Data.Configuration;
using ArturRios.Moneta.Shared.Secrets;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Infrastructure.Payments;

/// <summary>
///     The payment accounts' credentials as a stored secret set (IR-08): every account not under the current master key
///     is decrypted and encrypted again under it, removed accounts included, since their payments are kept.
/// </summary>
public sealed class PaymentAccountSecrets(AppDbContext context) : IStoredSecretSet
{
    public async Task<SecretRotationReport> RotateAsync(ISecretProtector protector, CancellationToken cancellationToken)
    {
        var stale = await context.PaymentAccounts
            .Where(x => x.KeyVersion != protector.CurrentVersion)
            .ToListAsync(cancellationToken);
        var remaining = 0;

        foreach (var account in stale)
        {
            try
            {
                account.StoreCredentials(protector.Protect(protector.Unprotect(account.Credentials)),
                    protector.CurrentVersion);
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
