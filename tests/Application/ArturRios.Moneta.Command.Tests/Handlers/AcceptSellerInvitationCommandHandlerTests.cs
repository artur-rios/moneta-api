using ArturRios.Moneta.Command.Handlers;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Validation;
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

public class AcceptSellerInvitationCommandHandlerTests
{
    private const string AccessToken = "person-token";

    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero));
    private readonly AsyncFakeRepository<SellerInvitation, long> _invitations = new();
    private readonly Mock<IHeimdallClient> _heimdall = new();
    private readonly Mock<ISellerInvitationAcceptance> _acceptance = new();
    private readonly AsyncFakeRepository<MemberInvitation, long> _memberInvitations = new();
    private readonly Mock<IMemberInvitationAcceptance> _joining = new();
    private readonly Guid _identity = Guid.NewGuid();
    private Seller? _accepted;

    public AcceptSellerInvitationCommandHandlerTests()
    {
        Person("Ada Lovelace", "ada@example.com");
        _acceptance
            .Setup(x => x.TryAcceptAsync(It.IsAny<SellerInvitation>(), It.IsAny<Seller>(), It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()))
            .Callback<SellerInvitation, Seller, DateTimeOffset, CancellationToken>((_, seller, _, _) => _accepted = seller)
            .ReturnsAsync(true);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private AcceptSellerInvitationCommandHandler Handler() =>
        new(_invitations, _heimdall.Object, _acceptance.Object, new AcceptSellerInvitationCommandValidator(),
            new AcceptMemberInvitation(_memberInvitations, _heimdall.Object, _joining.Object, _clock), _clock);

    private void Person(string? name, string? email, int status = 200) =>
        _heimdall.Setup(x => x.GetPersonAsync(_identity, AccessToken, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceResult<HeimdallAnswer<HeimdallPerson>>.Answer(status,
                new HeimdallAnswer<HeimdallPerson>(new HeimdallPerson(_identity, name, email), [], [])));

    private async Task<string> StoredAsync(string email = "ada@example.com", DateTimeOffset? createdAt = null)
    {
        var token = InvitationTokens.New();
        await _invitations.CreateAsync(SellerInvitation.Create(email, InvitationTokens.Hash(token),
            HeimdallInvitationResult.Sent, Guid.NewGuid(), createdAt ?? _clock.GetUtcNow().AddDays(-1)), Token);

        return token;
    }

    private AcceptSellerInvitationCommand Command(string token, string? name = " Ada's Shop ", string? country = "br") =>
        new() { Token = token, Name = name, Country = country, ActingIdentityId = _identity, AccessToken = AccessToken };

    private void AssertNothingCreated() =>
        _acceptance.Verify(x => x.TryAcceptAsync(It.IsAny<SellerInvitation>(), It.IsAny<Seller>(),
            It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);

    [UnitFact]
    public async Task GivenAnOpenInvitationToThePersonsAddress_WhenAccepted_ThenTheSellerIsCreatedWithThemAsItsFirstOwner()
    {
        // Given
        var token = await StoredAsync();

        // When
        var result = await Handler().HandleAsync(Command(token), Token);

        // Then
        Assert.True(result.Success);
        Assert.Equal([InvitationMessages.SellerCreated], result.Messages);
        Assert.NotNull(_accepted);
        Assert.Equal("Ada's Shop", _accepted.Name);
        Assert.Equal("BR", _accepted.Country);
        Assert.Equal(SellerState.Active, _accepted.State);
        var owner = Assert.Single(_accepted.Members);
        Assert.Equal(_identity, owner.HeimdallIdentityId);
        Assert.Equal(MemberRole.Owner, owner.Role);
        Assert.Equal("Ada Lovelace", owner.Name);
        Assert.Equal("ada@example.com", owner.Email);
        Assert.Equal(_accepted.PublicId, result.Data!.SellerId);
        Assert.Equal("Ada's Shop", result.Data.Name);
        Assert.Equal("BR", result.Data.Country);
        Assert.Equal(MemberRole.Owner, result.Data.Role);
        _acceptance.Verify(x => x.TryAcceptAsync(It.Is<SellerInvitation>(i => i.Email == "ada@example.com"),
            It.IsAny<Seller>(), _clock.GetUtcNow(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [UnitFact]
    public async Task GivenHeimdallsAddressInAnotherCase_WhenAccepted_ThenItMatches()
    {
        // Given
        var token = await StoredAsync();
        Person("Ada", " Ada@Example.COM ");

        // When
        var result = await Handler().HandleAsync(Command(token), Token);

        // Then
        Assert.True(result.Success);
    }

    [UnitTheory]
    [InlineData("unknown-but-well-formed")]
    [InlineData("not a token")]
    [InlineData("")]
    public async Task GivenATokenNoInvitationHas_WhenAccepted_ThenItIsNotFound(string token)
    {
        // Given
        await StoredAsync();

        // When
        var result = await Handler().HandleAsync(Command(token), Token);

        // Then
        Assert.False(result.Success);
        Assert.Equal([InvitationMessages.NotFound], result.Errors);
        AssertNothingCreated();
    }

    [UnitFact]
    public async Task GivenAnInvitationPastItsSevenDays_WhenAccepted_ThenItIsRefusedAsExpired()
    {
        // Given
        var token = await StoredAsync(createdAt: _clock.GetUtcNow().AddDays(-7));

        // When
        var result = await Handler().HandleAsync(Command(token), Token);

        // Then
        Assert.Equal([SellerInvitationMessages.AlreadyExpired], result.Errors);
        AssertNothingCreated();
    }

    [UnitTheory]
    [InlineData(InvitationState.Accepted, SellerInvitationMessages.AlreadyAccepted)]
    [InlineData(InvitationState.Revoked, SellerInvitationMessages.AlreadyRevoked)]
    public async Task GivenAnInvitationNoLongerOpen_WhenAccepted_ThenItSaysWhich(InvitationState state, string error)
    {
        // Given
        var token = await StoredAsync();
        var invitation = _invitations.Query().Single();
        if (state == InvitationState.Accepted)
        {
            invitation.Accept(_clock.GetUtcNow());
        }
        else
        {
            invitation.Revoke(_clock.GetUtcNow());
        }

        // When
        var result = await Handler().HandleAsync(Command(token), Token);

        // Then
        Assert.Equal([error], result.Errors);
        AssertNothingCreated();
    }

    [UnitTheory]
    [InlineData(null, "BR", InvitationMessages.NameRequired)]
    [InlineData("  ", "BR", InvitationMessages.NameRequired)]
    [InlineData("101", "BR", InvitationMessages.NameTooLong)]
    [InlineData("Shop", null, InvitationMessages.CountryRequired)]
    [InlineData("Shop", "XX", InvitationMessages.CountryUnknown)]
    [InlineData("Shop", "BRA", InvitationMessages.CountryUnknown)]
    public async Task GivenAMissingOrInvalidField_WhenAccepted_ThenNothingIsCreated(string? name, string? country,
        string error)
    {
        // Given
        var token = await StoredAsync();
        var given = name == "101" ? new string('a', 101) : name;

        // When
        var result = await Handler().HandleAsync(Command(token, given, country), Token);

        // Then
        Assert.Contains(error, result.Errors);
        AssertNothingCreated();
    }

    [UnitFact]
    public async Task GivenANameOf100Characters_WhenAccepted_ThenItIsTaken()
    {
        // Given
        var token = await StoredAsync();

        // When
        var result = await Handler().HandleAsync(Command(token, new string('a', 100)), Token);

        // Then
        Assert.True(result.Success);
    }

    [UnitFact]
    public async Task GivenAPersonWithAnotherAddress_WhenAccepted_ThenItIsRefused()
    {
        // Given
        var token = await StoredAsync();
        Person("Grace", "grace@example.com");

        // When
        var result = await Handler().HandleAsync(Command(token), Token);

        // Then
        Assert.Equal([InvitationMessages.OtherAddress], result.Errors);
        AssertNothingCreated();
    }

    [UnitTheory]
    [InlineData(503, "ada@example.com")]
    [InlineData(404, "ada@example.com")]
    [InlineData(200, null)]
    public async Task GivenHeimdallNotShowingThePersonsAddress_WhenAccepted_ThenItIsUnavailableAndTheInvitationStaysOpen(
        int status, string? email)
    {
        // Given
        var token = await StoredAsync();
        Person("Ada", email, status);

        // When
        var result = await Handler().HandleAsync(Command(token), Token);

        // Then
        Assert.Equal([InvitationMessages.HeimdallUnavailable], result.Errors);
        AssertNothingCreated();
    }

    [UnitFact]
    public async Task GivenHeimdallUnreachable_WhenAccepted_ThenItIsUnavailable()
    {
        // Given
        var token = await StoredAsync();
        _heimdall.Setup(x => x.GetPersonAsync(_identity, AccessToken, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceResult<HeimdallAnswer<HeimdallPerson>>.Failed(ServiceFailure.Unavailable));

        // When
        var result = await Handler().HandleAsync(Command(token), Token);

        // Then
        Assert.Equal([InvitationMessages.HeimdallUnavailable], result.Errors);
    }

    [UnitFact]
    public async Task GivenAnotherRequestUsedItFirst_WhenAccepted_ThenItIsRefusedAsUsed()
    {
        // Given
        var token = await StoredAsync();
        _acceptance.Setup(x => x.TryAcceptAsync(It.IsAny<SellerInvitation>(), It.IsAny<Seller>(),
            It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);

        // When
        var result = await Handler().HandleAsync(Command(token), Token);

        // Then
        Assert.Equal([SellerInvitationMessages.AlreadyAccepted], result.Errors);
    }

    [UnitFact]
    public async Task GivenAMemberInvitationsLink_WhenAcceptedWithoutNameOrCountry_ThenThePersonJoinsItsSeller()
    {
        // Given
        var token = InvitationTokens.New();
        var seller = Seller.Create("Olga's Shop", "BR", _clock.GetUtcNow().AddDays(-30));
        await _memberInvitations.CreateAsync(MemberInvitation.Create(seller, "ada@example.com", MemberRole.Admin,
            InvitationTokens.Hash(token), HeimdallInvitationResult.Sent, Guid.NewGuid(), _clock.GetUtcNow()), Token);
        _joining.Setup(x => x.TryAcceptAsync(It.IsAny<MemberInvitation>(), It.IsAny<Member>(),
            It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);

        // When
        var result = await Handler().HandleAsync(Command(token, null, null), Token);

        // Then
        Assert.True(result.Success);
        Assert.Equal([InvitationMessages.SellerJoined], result.Messages);
        Assert.Equal(seller.PublicId, result.Data!.SellerId);
        Assert.Equal(MemberRole.Admin, result.Data.Role);
        AssertNothingCreated();
    }
}
