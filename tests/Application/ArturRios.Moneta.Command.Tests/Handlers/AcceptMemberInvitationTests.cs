using ArturRios.Moneta.Command.Handlers;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Domain;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Identity;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Outbound;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace ArturRios.Moneta.Command.Tests.Handlers;

public class AcceptMemberInvitationTests
{
    private const string AccessToken = "person-token";

    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero));
    private readonly AsyncFakeRepository<MemberInvitation, long> _invitations = new();
    private readonly Mock<IHeimdallClient> _heimdall = new();
    private readonly Mock<IMemberInvitationAcceptance> _acceptance = new();
    private readonly Guid _identity = Guid.NewGuid();
    private readonly Seller _seller;
    private Member? _joined;

    public AcceptMemberInvitationTests()
    {
        _seller = Seller.Create("Olga's Shop", "BR", _clock.GetUtcNow().AddDays(-30));
        Member.Create(_seller, Guid.NewGuid(), "Olga", "olga@example.com", MemberRole.Owner, _seller.CreatedAt);
        Person("Ada Lovelace", "ada@example.com");
        _acceptance
            .Setup(x => x.TryAcceptAsync(It.IsAny<MemberInvitation>(), It.IsAny<Member>(), It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()))
            .Callback<MemberInvitation, Member, DateTimeOffset, CancellationToken>((_, member, _, _) => _joined = member)
            .ReturnsAsync(true);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private AcceptMemberInvitation Join() => new(_invitations, _heimdall.Object, _acceptance.Object, _clock);

    private void Person(string? name, string? email, int status = 200) =>
        _heimdall.Setup(x => x.GetPersonAsync(_identity, AccessToken, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceResult<HeimdallAnswer<HeimdallPerson>>.Answer(status,
                new HeimdallAnswer<HeimdallPerson>(new HeimdallPerson(_identity, name, email), [], [])));

    private async Task<string> StoredAsync(MemberRole role = MemberRole.Admin, string email = "ada@example.com",
        DateTimeOffset? createdAt = null, Action<MemberInvitation>? change = null)
    {
        var token = InvitationTokens.New();
        var invitation = MemberInvitation.Create(_seller, email, role, InvitationTokens.Hash(token),
            HeimdallInvitationResult.Sent, Guid.NewGuid(), createdAt ?? _clock.GetUtcNow().AddDays(-1));
        change?.Invoke(invitation);
        await _invitations.CreateAsync(invitation, Token);

        return token;
    }

    private AcceptSellerInvitationCommand Command(string token) =>
        new() { Token = token, ActingIdentityId = _identity, AccessToken = AccessToken };

    private void AssertNobodyJoined() =>
        _acceptance.Verify(x => x.TryAcceptAsync(It.IsAny<MemberInvitation>(), It.IsAny<Member>(),
            It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);

    [UnitTheory]
    [InlineData(MemberRole.Owner)]
    [InlineData(MemberRole.Admin)]
    [InlineData(MemberRole.Viewer)]
    public async Task GivenAnOpenInvitationToThePersonsAddress_WhenAccepted_ThenTheyJoinInItsRole(MemberRole role)
    {
        // Given
        var token = await StoredAsync(role);

        // When
        var result = await Join().HandleAsync(Command(token), Token);

        // Then
        Assert.True(result.Success);
        Assert.Equal([InvitationMessages.SellerJoined], result.Messages);
        Assert.NotNull(_joined);
        Assert.Same(_seller, _joined.Seller);
        Assert.Equal(_identity, _joined.HeimdallIdentityId);
        Assert.Equal(role, _joined.Role);
        Assert.Equal("Ada Lovelace", _joined.Name);
        Assert.Equal("ada@example.com", _joined.Email);
        Assert.Equal(_clock.GetUtcNow(), _joined.JoinedAt);
        Assert.Equal(_seller.PublicId, result.Data!.SellerId);
        Assert.Equal("Olga's Shop", result.Data.Name);
        Assert.Equal(role, result.Data.Role);
        _acceptance.Verify(x => x.TryAcceptAsync(It.Is<MemberInvitation>(i => i.Email == "ada@example.com"),
            It.IsAny<Member>(), _clock.GetUtcNow(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [UnitFact]
    public async Task GivenHeimdallsAddressInAnotherCase_WhenAccepted_ThenItMatches()
    {
        // Given
        var token = await StoredAsync();
        Person(null, " Ada@Example.COM ");

        // When
        var result = await Join().HandleAsync(Command(token), Token);

        // Then
        Assert.True(result.Success);
        Assert.Null(_joined!.Name);
    }

    [UnitFact]
    public async Task GivenASuspendedSeller_WhenAccepted_ThenThePersonJoinsItAnyway()
    {
        // Given
        _seller.State = SellerState.Suspended;
        var token = await StoredAsync();

        // When
        var result = await Join().HandleAsync(Command(token), Token);

        // Then
        Assert.True(result.Success);
        Assert.Equal(SellerState.Suspended, result.Data!.State);
    }

    [UnitTheory]
    [InlineData("unknown-but-well-formed")]
    [InlineData("not a token")]
    public async Task GivenATokenNoMemberInvitationHas_WhenAccepted_ThenItIsNotFound(string token)
    {
        // Given
        await StoredAsync();

        // When
        var result = await Join().HandleAsync(Command(token), Token);

        // Then
        Assert.False(result.Success);
        Assert.Equal([InvitationMessages.NotFound], result.Errors);
        AssertNobodyJoined();
    }

    [UnitFact]
    public async Task GivenAnInvitationPastItsSevenDays_WhenAccepted_ThenItIsRefusedAsExpired()
    {
        // Given
        var token = await StoredAsync(createdAt: _clock.GetUtcNow().AddDays(-7));

        // When
        var result = await Join().HandleAsync(Command(token), Token);

        // Then
        Assert.Equal([MemberInvitationMessages.AlreadyExpired], result.Errors);
        AssertNobodyJoined();
    }

    [UnitTheory]
    [InlineData(false, MemberInvitationMessages.AlreadyAccepted)]
    [InlineData(true, MemberInvitationMessages.AlreadyRevoked)]
    public async Task GivenAnInvitationNoLongerOpen_WhenAccepted_ThenItSaysWhich(bool revoked, string error)
    {
        // Given
        var token = await StoredAsync(change: invitation =>
        {
            if (revoked)
            {
                invitation.Revoke(_clock.GetUtcNow());
            }
            else
            {
                invitation.Accept(_clock.GetUtcNow());
            }
        });

        // When
        var result = await Join().HandleAsync(Command(token), Token);

        // Then
        Assert.Equal([error], result.Errors);
        AssertNobodyJoined();
    }

    [UnitFact]
    public async Task GivenAPersonWithAnotherAddress_WhenAccepted_ThenItIsRefused()
    {
        // Given
        var token = await StoredAsync();
        Person("Bob", "bob@example.com");

        // When
        var result = await Join().HandleAsync(Command(token), Token);

        // Then
        Assert.Equal([InvitationMessages.OtherAddress], result.Errors);
        AssertNobodyJoined();
    }

    [UnitTheory]
    [InlineData(503, "ada@example.com")]
    [InlineData(200, null)]
    public async Task GivenHeimdallNotShowingThePersonsAddress_WhenAccepted_ThenItIsUnavailable(int status,
        string? email)
    {
        // Given
        var token = await StoredAsync();
        Person("Ada", email, status);

        // When
        var result = await Join().HandleAsync(Command(token), Token);

        // Then
        Assert.Equal([InvitationMessages.HeimdallUnavailable], result.Errors);
        AssertNobodyJoined();
    }

    [UnitFact]
    public async Task GivenThePersonIsAlreadyAMember_WhenAccepted_ThenItIsRefusedAndNoSecondMembershipIsMade()
    {
        // Given
        Member.Create(_seller, _identity, "Ada", "ada.old@example.com", MemberRole.Viewer, _seller.CreatedAt);
        var token = await StoredAsync();

        // When
        var result = await Join().HandleAsync(Command(token), Token);

        // Then
        Assert.Equal([InvitationMessages.AlreadyMember], result.Errors);
        AssertNobodyJoined();
    }

    [UnitFact]
    public async Task GivenAnotherRequestUsedItFirst_WhenAccepted_ThenItIsRefusedAsUsed()
    {
        // Given
        var token = await StoredAsync();
        _acceptance
            .Setup(x => x.TryAcceptAsync(It.IsAny<MemberInvitation>(), It.IsAny<Member>(), It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        // When
        var result = await Join().HandleAsync(Command(token), Token);

        // Then
        Assert.Equal([MemberInvitationMessages.AlreadyAccepted], result.Errors);
        Assert.Single(_seller.Members);
    }
}
