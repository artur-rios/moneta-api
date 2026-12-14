using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Messages;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Shared.Apps;

public sealed record AppAccessResult(Integration? Integration, IReadOnlyList<string> Errors)
{
    public bool Allowed => Errors.Count == 0;
}

/// <summary>
///     Who an App API request acts for: the integration of its API key, and through it the seller (FR-AU-06,
///     FR-AU-08). A suspended seller's apps are refused every request (FR-PL-12).
/// </summary>
public class AppAccess(IAsyncReadOnlyRepository<Integration, long> integrations)
{
    public async Task<AppAccessResult> CheckAsync(Guid integrationId, CancellationToken cancellationToken = default)
    {
        var integration = await integrations.Query().Include(x => x.Seller)
            .FirstOrDefaultAsync(x => x.PublicId == integrationId && x.DeletedAt == null, cancellationToken);

        if (integration is null)
        {
            return new AppAccessResult(null, [AppMessages.KeyRefused]);
        }

        return integration.Seller.State == SellerState.Suspended
            ? new AppAccessResult(integration, [AppMessages.SellerSuspended])
            : new AppAccessResult(integration, []);
    }
}
