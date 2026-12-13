using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Mediator.Command.Interfaces;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Command.Validation;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Output;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Command.Handlers;

/// <summary>UC-06 step 2: an Owner gives a member another role, as long as the seller keeps an Owner.</summary>
public class ChangeMemberRoleCommandHandler(
    SellerAccess access,
    IAsyncReadOnlyRepository<Member, long> members,
    IMembershipChanges changes,
    IValidator<ChangeMemberRoleCommand> validator,
    TimeProvider clock) : ICommandHandlerAsync<ChangeMemberRoleCommand, MemberCommandOutput>
{
    public async Task<DataOutput<MemberCommandOutput?>> HandleAsync(ChangeMemberRoleCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<MemberCommandOutput?>.New;

        // AF-01, AF-07.
        var allowed = await access.CheckAsync(command.SellerId, command.ActingIdentityId,
            SellerPermission.ManageMembers, cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        // AF-04.
        var validation = await validator.ValidateAsync(command, cancellationToken);

        if (!validation.IsValid)
        {
            return output.WithErrors(validation.Errors.Select(failure => failure.ErrorMessage));
        }

        InviteMemberCommandValidator.TryParse(command.Role!, out var role);

        // AF-03.
        var member = await MemberChangeLookup.FindAsync(members, command.SellerId, command.MemberId, cancellationToken);

        if (member is null)
        {
            return output.WithError(MemberMessages.NotFound);
        }

        var outcome = await changes.ChangeRoleAsync(member, role, command.ActingIdentityId, clock.GetUtcNow(),
            cancellationToken);

        return MemberChangeLookup.Answer(output, outcome, member, MemberMessages.RoleChanged);
    }
}

/// <summary>UC-06 step 3: an Owner removes a member, as long as the seller keeps an Owner.</summary>
public class RemoveMemberCommandHandler(
    SellerAccess access,
    IAsyncReadOnlyRepository<Member, long> members,
    IMembershipChanges changes,
    TimeProvider clock) : ICommandHandlerAsync<RemoveMemberCommand, MemberCommandOutput>
{
    public async Task<DataOutput<MemberCommandOutput?>> HandleAsync(RemoveMemberCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<MemberCommandOutput?>.New;

        var allowed = await access.CheckAsync(command.SellerId, command.ActingIdentityId,
            SellerPermission.ManageMembers, cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        var member = await MemberChangeLookup.FindAsync(members, command.SellerId, command.MemberId, cancellationToken);

        if (member is null)
        {
            return output.WithError(MemberMessages.NotFound);
        }

        var outcome = await changes.EndAsync(member, command.ActingIdentityId, clock.GetUtcNow(), cancellationToken);

        return MemberChangeLookup.Answer(output, outcome, member, MemberMessages.Removed);
    }
}

/// <summary>UC-06 step 4: any member leaves, even a suspended seller (AF-07), as long as it keeps an Owner.</summary>
public class LeaveSellerCommandHandler(
    SellerAccess access,
    IMembershipChanges changes,
    TimeProvider clock) : ICommandHandlerAsync<LeaveSellerCommand, MemberCommandOutput>
{
    public async Task<DataOutput<MemberCommandOutput?>> HandleAsync(LeaveSellerCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<MemberCommandOutput?>.New;

        var allowed = await access.CheckAsync(command.SellerId, command.ActingIdentityId, SellerPermission.Leave,
            cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        var member = allowed.Member!;
        var outcome = await changes.EndAsync(member, command.ActingIdentityId, clock.GetUtcNow(), cancellationToken);

        return MemberChangeLookup.Answer(output, outcome, member, MemberMessages.Left);
    }
}

internal static class MemberChangeLookup
{
    public static Task<Member?> FindAsync(IAsyncReadOnlyRepository<Member, long> members, Guid sellerId,
        Guid memberId, CancellationToken cancellationToken) =>
        members.Query()
            .Include(x => x.Seller)
            .FirstOrDefaultAsync(x => x.PublicId == memberId && x.Seller.PublicId == sellerId, cancellationToken);

    public static DataOutput<MemberCommandOutput?> Answer(DataOutput<MemberCommandOutput?> output,
        MembershipChange outcome, Member member, string done) => outcome switch
        {
            MembershipChange.Done => output.WithData(MemberCommandOutput.From(member)).WithMessage(done),
            MembershipChange.LastOwner => output.WithError(MemberMessages.LastOwner),
            _ => output.WithError(MemberMessages.NotFound)
        };
}
