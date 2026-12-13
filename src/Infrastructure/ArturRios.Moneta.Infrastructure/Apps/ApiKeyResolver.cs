using ArturRios.Moneta.Data.Configuration;
using ArturRios.Moneta.Shared.Apps;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Infrastructure.Apps;

/// <summary>
///     <see cref="IApiKeyResolver" /> on PostgreSQL: an active key of a live integration (FR-AU-09), whose last use it
///     records (FR-IN-07) at most once a minute, so that an app's requests do not each write. A suspended seller's
///     keys still resolve: each App API operation answers for the suspension itself (FR-PL-12).
/// </summary>
public sealed class ApiKeyResolver(AppDbContext context, TimeProvider clock) : IApiKeyResolver
{
    private static readonly TimeSpan s_lastUseGranularity = TimeSpan.FromMinutes(1);

    public async Task<ApiKeyOwner?> ResolveAsync(string keyHash, CancellationToken cancellationToken)
    {
        byte[] hash;

        try
        {
            hash = Convert.FromHexString(keyHash);
        }
        catch (FormatException)
        {
            return null;
        }

        var key = await context.ApiKeys.AsNoTracking()
            .Where(x => x.Hash == hash && x.RevokedAt == null && x.Integration.DeletedAt == null)
            .Select(x => new { x.Id, Integration = x.Integration.PublicId, Seller = x.Integration.Seller.PublicId })
            .FirstOrDefaultAsync(cancellationToken);

        if (key is null)
        {
            return null;
        }

        var now = clock.GetUtcNow();
        var stale = now - s_lastUseGranularity;
        await context.ApiKeys
            .Where(x => x.Id == key.Id && (x.LastUsedAt == null || x.LastUsedAt < stale))
            .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.LastUsedAt, now), cancellationToken);

        return new ApiKeyOwner(key.Integration, key.Seller);
    }
}
