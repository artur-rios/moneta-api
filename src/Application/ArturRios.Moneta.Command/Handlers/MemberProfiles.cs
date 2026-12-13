using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Shared.Identity;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Command.Handlers;

/// <summary>
///     A member's name and email are Heimdall's, copied at each sign-in (System Requirements Document §4.4), so the
///     seller's team list and Moneta's emails follow a change made in Heimdall.
/// </summary>
public class MemberProfiles(IAsyncRepository<Member, long> members, IHeimdallClient heimdall)
{
    /// <summary>
    ///     Copies the person's record onto each of their memberships. Best effort: a sign-in never fails for it, and the
    ///     last copy stands when Heimdall does not answer.
    /// </summary>
    public async Task CopyAsync(Guid identityId, string accessToken, CancellationToken cancellationToken)
    {
        var memberships = await members.Query()
            .Where(x => x.HeimdallIdentityId == identityId)
            .ToListAsync(cancellationToken);

        if (memberships.Count == 0)
        {
            return;
        }

        var person = await heimdall.GetPersonAsync(identityId, accessToken, cancellationToken);

        if (!person.IsSuccessStatus || person.Body?.Data is not { Email: { } email } profile)
        {
            return;
        }

        foreach (var member in memberships.Where(member => member.CopyProfile(profile.Name, email)))
        {
            await members.UpdateAsync(member, cancellationToken);
        }
    }
}
