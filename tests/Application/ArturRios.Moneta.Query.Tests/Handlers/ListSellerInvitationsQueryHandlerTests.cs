using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Query.Handlers;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Query.Validation;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;
using Microsoft.Extensions.Time.Testing;

namespace ArturRios.Moneta.Query.Tests.Handlers;

public class ListSellerInvitationsQueryHandlerTests
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero));
    private readonly AsyncFakeRepository<SellerInvitation, long> _invitations = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private ListSellerInvitationsQueryHandler Handler() =>
        new(_invitations, new ListSellerInvitationsQueryValidator(), _clock);

    private async Task<SellerInvitation> StoredAsync(string email, double daysAgo, Action<SellerInvitation>? change = null)
    {
        var invitation = SellerInvitation.Create(email, Guid.NewGuid().ToByteArray(), HeimdallInvitationResult.Sent,
            Guid.NewGuid(), _clock.GetUtcNow().AddDays(-daysAgo));
        invitation.OutgoingEmail = OutgoingEmail.Create(email, null, "v1:sealed", invitation.CreatedAt);
        change?.Invoke(invitation);
        await _invitations.CreateAsync(invitation, Token);

        return invitation;
    }

    private async Task SeedAsync()
    {
        await StoredAsync("open@example.com", 1);
        await StoredAsync("expired@example.com", 8);
        await StoredAsync("revoked@example.com", 2, invitation => invitation.Revoke(_clock.GetUtcNow().AddDays(-1)));
        await StoredAsync("accepted@example.com", 3, invitation => invitation.Accept(_clock.GetUtcNow().AddDays(-2)));
    }

    [UnitFact]
    public async Task GivenInvitations_WhenListed_ThenTheyComeNewestFirstWithTheirStateAtNow()
    {
        // Given
        await SeedAsync();

        // When
        var result = await Handler().HandleAsync(new ListSellerInvitationsQuery(), Token);

        // Then
        Assert.True(result.Success);
        Assert.Equal([SellerInvitationMessages.Retrieved], result.Messages);
        Assert.Equal(4, result.TotalItems);
        Assert.Equal(["open@example.com", "revoked@example.com", "accepted@example.com", "expired@example.com"],
            result.Data!.Select(invitation => invitation.Email));
        Assert.Equal([InvitationState.Open, InvitationState.Revoked, InvitationState.Accepted, InvitationState.Expired],
            result.Data!.Select(invitation => invitation.State));
        Assert.All(result.Data!, invitation => Assert.Equal(OutgoingEmailState.Pending, invitation.EmailState));
    }

    [UnitTheory]
    [InlineData("Open", "open@example.com")]
    [InlineData("expired", "expired@example.com")]
    [InlineData("Revoked", "revoked@example.com")]
    [InlineData("Accepted", "accepted@example.com")]
    public async Task GivenAState_WhenListed_ThenOnlyInvitationsInItAreListed(string state, string email)
    {
        // Given
        await SeedAsync();

        // When
        var result = await Handler().HandleAsync(new ListSellerInvitationsQuery { State = state }, Token);

        // Then
        Assert.Equal(email, Assert.Single(result.Data!).Email);
    }

    [UnitFact]
    public async Task GivenAWrittenExpiredInvitation_WhenListedAsExpired_ThenItIsListed()
    {
        // Given
        await StoredAsync("old@example.com", 9, invitation => invitation.Expire(_clock.GetUtcNow()));

        // When
        var result = await Handler().HandleAsync(new ListSellerInvitationsQuery { State = "Expired" }, Token);

        // Then
        Assert.Equal("old@example.com", Assert.Single(result.Data!).Email);
    }

    [UnitFact]
    public async Task GivenManyInvitations_WhenAPageIsAsked_ThenOnlyItIsReturned()
    {
        // Given
        for (var i = 0; i < 5; i++)
        {
            await StoredAsync($"seller{i}@example.com", i);
        }

        // When
        var result = await Handler().HandleAsync(new ListSellerInvitationsQuery { PageNumber = 2, PageSize = 2 }, Token);

        // Then
        Assert.Equal(["seller2@example.com", "seller3@example.com"], result.Data!.Select(invitation => invitation.Email));
        Assert.Equal(5, result.TotalItems);
    }

    [UnitTheory]
    [InlineData(0, 10, null, PaginationMessages.InvalidPageNumber)]
    [InlineData(1, 0, null, PaginationMessages.InvalidPageSize)]
    [InlineData(1, 101, null, PaginationMessages.InvalidPageSize)]
    [InlineData(1, 10, "Pending", SellerInvitationMessages.InvalidState)]
    public async Task GivenABadQuery_WhenListed_ThenItIsRefused(int page, int size, string? state, string message)
    {
        // When
        var result = await Handler().HandleAsync(
            new ListSellerInvitationsQuery { PageNumber = page, PageSize = size, State = state }, Token);

        // Then
        Assert.Equal([message], result.Errors);
    }
}
