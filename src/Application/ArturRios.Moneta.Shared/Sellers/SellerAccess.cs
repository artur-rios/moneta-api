using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Messages;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Shared.Sellers;

/// <summary>The caller's membership of the seller when it allows what they ask, or why not.</summary>
public sealed record SellerAccessResult(Member? Member, IReadOnlyList<string> Errors)
{
    public bool Allowed => Errors.Count == 0;

    public static SellerAccessResult Granted(Member member) => new(member, []);

    public static SellerAccessResult Refused(string error, Member? member = null) => new(member, [error]);
}

/// <summary>
///     Every seller-area request goes through here (FR-AU-05, FR-AU-06): the seller is the one the member acts in, and
///     only if they are a member of it, else it is answered as if it did not exist; their role must allow the operation
///     (§7); and a suspended seller may be read, not changed (FR-PL-14).
/// </summary>
public class SellerAccess(IAsyncReadOnlyRepository<Member, long> members)
{
    public async Task<SellerAccessResult> CheckAsync(Guid sellerId, Guid identityId, SellerPermission permission,
        CancellationToken cancellationToken = default)
    {
        var member = await members.Query()
            .Include(x => x.Seller)
            .FirstOrDefaultAsync(x => x.Seller.PublicId == sellerId && x.HeimdallIdentityId == identityId,
                cancellationToken);

        if (member is null)
        {
            return SellerAccessResult.Refused(SellerAccessMessages.NotFound);
        }

        if (!Allows(member.Role, permission))
        {
            return SellerAccessResult.Refused(SellerAccessMessages.RoleForbids, member);
        }

        return permission != SellerPermission.Read && member.Seller.State == SellerState.Suspended
            ? SellerAccessResult.Refused(SellerAccessMessages.Suspended, member)
            : SellerAccessResult.Granted(member);
    }

    private static bool Allows(MemberRole role, SellerPermission permission) => permission switch
    {
        SellerPermission.Read => true,
        SellerPermission.ManageMembers => role == MemberRole.Owner,
        _ => false
    };
}
