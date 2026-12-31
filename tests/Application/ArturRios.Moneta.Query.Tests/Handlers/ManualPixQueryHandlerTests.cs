using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Query.Handlers;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;

namespace ArturRios.Moneta.Query.Tests.Handlers;

public class ManualPixQueryHandlerTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);

    private readonly AsyncFakeRepository<Member, long> _members = new();
    private readonly AsyncFakeRepository<ManualPix, long> _manualPixes = new();
    private readonly Guid _person = Guid.NewGuid();
    private readonly Seller _seller = Seller.Create("Alpha", "BR", s_now);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private GetManualPixQueryHandler Handler() =>
        new(new SellerAccess(_members, new AsyncFakeRepository<FormerMember, long>()), _manualPixes);

    private async Task MemberAsync(MemberRole role) =>
        await _members.CreateAsync(Member.Create(_seller, _person, "Ada", "ada@example.com", role, s_now), Token);

    private async Task<ManualPix> TurnedOnAsync(Seller seller, string pixKey = "529.982.247-25")
    {
        var manualPix = ManualPix.TurnOnFor(seller, pixKey, "Ada Lovelace", "Sao Paulo", Guid.NewGuid(), s_now);
        await _manualPixes.CreateAsync(manualPix, Token);

        return manualPix;
    }

    private GetManualPixQuery Query() => new() { SellerId = _seller.PublicId, IdentityId = _person };

    [UnitTheory]
    [InlineData(MemberRole.Owner)]
    [InlineData(MemberRole.Admin)]
    [InlineData(MemberRole.Viewer)]
    public async Task GivenManualPixOn_WhenAnyMemberReadsIt_ThenItIsAnsweredOnWithItsKeyNameAndCity(MemberRole role)
    {
        // Given
        await MemberAsync(role);
        await TurnedOnAsync(Seller.Create("Beta", "BR", s_now), "loja@example.com");
        await TurnedOnAsync(_seller);

        // When
        var result = await Handler().HandleAsync(Query(), Token);

        // Then
        Assert.True(result.Success, string.Join(", ", result.Errors));
        Assert.Equal([ManualPixMessages.Retrieved], result.Messages);
        Assert.Equal((true, "52998224725", "Ada Lovelace", "Sao Paulo"),
            (result.Data!.On, result.Data.PixKey, result.Data.ReceiverName, result.Data.ReceiverCity));
    }

    [UnitFact]
    public async Task GivenManualPixTurnedOff_WhenAMemberReadsIt_ThenItIsAnsweredOffWithWhatItKeeps()
    {
        // Given
        await MemberAsync(MemberRole.Viewer);
        var manualPix = await TurnedOnAsync(_seller);
        manualPix.TurnOff(Guid.NewGuid(), s_now.AddDays(1));

        // When
        var result = await Handler().HandleAsync(Query(), Token);

        // Then
        Assert.True(result.Success, string.Join(", ", result.Errors));
        Assert.Equal((false, "52998224725", "Ada Lovelace", "Sao Paulo"),
            (result.Data!.On, result.Data.PixKey, result.Data.ReceiverName, result.Data.ReceiverCity));
    }

    [UnitFact]
    public async Task GivenASellerThatNeverHadManualPix_WhenAMemberReadsIt_ThenItIsAnsweredOffWithNothing()
    {
        // Given
        await MemberAsync(MemberRole.Admin);
        await TurnedOnAsync(Seller.Create("Beta", "BR", s_now));

        // When
        var result = await Handler().HandleAsync(Query(), Token);

        // Then
        Assert.True(result.Success, string.Join(", ", result.Errors));
        Assert.Equal([ManualPixMessages.Retrieved], result.Messages);
        Assert.Equal((false, null, null, null),
            (result.Data!.On, result.Data.PixKey, result.Data.ReceiverName, result.Data.ReceiverCity));
    }

    [UnitFact]
    public async Task GivenASuspendedSeller_WhenAMemberReadsItsManualPix_ThenTheyMay()
    {
        // Given
        _seller.State = SellerState.Suspended;
        await MemberAsync(MemberRole.Viewer);
        await TurnedOnAsync(_seller);

        // When
        var result = await Handler().HandleAsync(Query(), Token);

        // Then
        Assert.True(result.Success, string.Join(", ", result.Errors));
        Assert.True(result.Data!.On);
    }

    [UnitFact]
    public async Task GivenSomeoneWhoIsNotAMember_WhenTheyReadASellersManualPix_ThenTheSellerDoesNotExistForThem()
    {
        // Given
        await TurnedOnAsync(_seller);

        // When
        var result = await Handler().HandleAsync(Query(), Token);

        // Then
        Assert.Equal([SellerAccessMessages.NotFound], result.Errors);
        Assert.Null(result.Data);
    }
}
