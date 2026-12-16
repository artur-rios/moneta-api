using ArturRios.Moneta.Shared.Secrets;

namespace ArturRios.Moneta.Infrastructure.Secrets;

/// <summary>
///     <c>--rotate-secrets</c> (IR-08): re-encrypts every stored secret under the current master key, set by set, and
///     reports how many it re-encrypted and how many remain under older versions.
/// </summary>
public sealed class SecretRotation(IEnumerable<IStoredSecretSet> sets, ISecretProtector protector)
{
    public async Task<SecretRotationReport> RunAsync(CancellationToken cancellationToken)
    {
        var report = new SecretRotationReport(0, 0);

        foreach (var set in sets)
        {
            report += await set.RotateAsync(protector, cancellationToken);
        }

        return report;
    }
}
