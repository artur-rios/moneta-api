using ArturRios.Moneta.Command.Handlers;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Identity;
using ArturRios.Moneta.Shared.Outbound;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;
using Moq;

namespace ArturRios.Moneta.Command.Tests.Handlers;

public class MemberProfilesTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);

    private readonly AsyncFakeRepository<Member, long> _members = new();
    private readonly Mock<IHeimdallClient> _heimdall = new();
    private readonly Guid _person = Guid.NewGuid();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private MemberProfiles Profiles() => new(_members, _heimdall.Object);

    private async Task<Member> MemberAsync(Guid identity, string seller = "Shop")
    {
        var member = Member.Create(Seller.Create(seller, "BR", s_now), identity, "Ada", "ada@example.com",
            MemberRole.Owner, s_now);
        await _members.CreateAsync(member, Token);

        return member;
    }

    private void Heimdall(int status, string? name, string? email) =>
        _heimdall.Setup(x => x.GetPersonAsync(_person, "token", It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceResult<HeimdallAnswer<HeimdallPerson>>.Answer(status,
                new HeimdallAnswer<HeimdallPerson>(new HeimdallPerson(_person, name, email), [], [])));

    [UnitFact]
    public async Task GivenAPersonInTwoSellers_WhenTheySignIn_ThenBothMembershipsTakeHeimdallsNameAndEmail()
    {
        // Given
        var first = await MemberAsync(_person);
        var second = await MemberAsync(_person, "Other");
        var someoneElse = await MemberAsync(Guid.NewGuid());
        Heimdall(200, "Ada Lovelace", "Ada.L@Example.com");

        // When
        await Profiles().CopyAsync(_person, "token", Token);

        // Then
        Assert.All([first, second], member =>
        {
            Assert.Equal("Ada Lovelace", member.Name);
            Assert.Equal("ada.l@example.com", member.Email);
        });
        Assert.Equal("Ada", someoneElse.Name);
    }

    [UnitFact]
    public async Task GivenAPersonInNoSeller_WhenTheySignIn_ThenHeimdallIsNotAsked()
    {
        // When
        await Profiles().CopyAsync(_person, "token", Token);

        // Then
        _heimdall.Verify(x => x.GetPersonAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [UnitTheory]
    [InlineData(503, "Ada Lovelace", "new@example.com")]
    [InlineData(200, "Ada Lovelace", null)]
    public async Task GivenHeimdallNotAnswering_WhenTheySignIn_ThenTheCopyIsKeptAsItWas(int status, string? name,
        string? email)
    {
        // Given
        var member = await MemberAsync(_person);
        Heimdall(status, name, email);

        // When
        await Profiles().CopyAsync(_person, "token", Token);

        // Then
        Assert.Equal("Ada", member.Name);
        Assert.Equal("ada@example.com", member.Email);
    }
}
