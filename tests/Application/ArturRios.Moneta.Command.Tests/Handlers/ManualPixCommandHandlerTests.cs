using ArturRios.Moneta.Command.Handlers;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Validation;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;
using Microsoft.Extensions.Time.Testing;

namespace ArturRios.Moneta.Command.Tests.Handlers;

public class ManualPixCommandHandlerTests
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.Zero));
    private readonly AsyncFakeRepository<Member, long> _members = new();
    private readonly AsyncFakeRepository<ManualPix, long> _manualPix = new();
    private readonly Guid _person = Guid.NewGuid();
    private readonly Seller _seller;

    public ManualPixCommandHandlerTests() =>
        _seller = Seller.Create("Alpha", "BR", _clock.GetUtcNow().AddDays(-30));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private SellerAccess Access() => new(_members, new AsyncFakeRepository<FormerMember, long>());

    private TurnManualPixOnCommandHandler OnHandler() =>
        new(Access(), _manualPix, new TurnManualPixOnCommandValidator(), _clock);

    private TurnManualPixOffCommandHandler OffHandler() => new(Access(), _manualPix, _clock);

    private async Task MemberAsync(MemberRole role = MemberRole.Owner) =>
        await _members.CreateAsync(Member.Create(_seller, _person, "Ada", "ada@example.com", role,
            _clock.GetUtcNow()), Token);

    private TurnManualPixOnCommand On(string? pixKey = "529.982.247-25", string? receiverName = "Ada Lovelace",
        string? receiverCity = "Sao Paulo") => new()
        {
            PixKey = pixKey,
            ReceiverName = receiverName,
            ReceiverCity = receiverCity,
            SellerId = _seller.PublicId,
            ActingIdentityId = _person
        };

    private TurnManualPixOffCommand Off() => new() { SellerId = _seller.PublicId, ActingIdentityId = _person };

    [UnitFact]
    public async Task GivenAnOwner_WhenTheyTurnManualPixOn_ThenItIsSavedOnWithItsKeyAndRecorded()
    {
        // Given
        await MemberAsync();

        // When
        var result = await OnHandler().HandleAsync(On(), Token);

        // Then
        Assert.True(result.Success, string.Join(", ", result.Errors));
        Assert.Equal([ManualPixMessages.TurnedOn], result.Messages);
        Assert.Equal((true, "52998224725", "Ada Lovelace", "Sao Paulo"),
            (result.Data!.On, result.Data.PixKey, result.Data.ReceiverName, result.Data.ReceiverCity));
        var saved = Assert.Single(_manualPix.Query());
        Assert.True(saved.On);
        Assert.Equal("52998224725", saved.PixKey);
        Assert.Same(_seller, saved.Seller);
        Assert.Equal(_person, Assert.Single(_seller.Changes).Actor);
    }

    [UnitTheory]
    [InlineData(MemberRole.Admin)]
    [InlineData(MemberRole.Viewer)]
    public async Task GivenAnAdminOrViewer_WhenTheyTurnManualPixOnOrOff_ThenTheyAreRefused(MemberRole role)
    {
        // Given
        await MemberAsync(role);

        // When
        var on = await OnHandler().HandleAsync(On(), Token);
        var off = await OffHandler().HandleAsync(Off(), Token);

        // Then (AF-01)
        Assert.Equal([SellerAccessMessages.RoleForbids], on.Errors);
        Assert.Equal([SellerAccessMessages.RoleForbids], off.Errors);
        Assert.Empty(_manualPix.Query());
        Assert.Empty(_seller.Changes);
    }

    [UnitFact]
    public async Task GivenASuspendedSeller_WhenItsOwnerTurnsManualPixOnOrOff_ThenTheyAreRefused()
    {
        // Given
        await MemberAsync();
        await OnHandler().HandleAsync(On(), Token);
        _seller.State = SellerState.Suspended;

        // When
        var on = await OnHandler().HandleAsync(On(pixKey: "loja@example.com"), Token);
        var off = await OffHandler().HandleAsync(Off(), Token);

        // Then (AF-04)
        Assert.Equal([SellerAccessMessages.Suspended], on.Errors);
        Assert.Equal([SellerAccessMessages.Suspended], off.Errors);
        var kept = Assert.Single(_manualPix.Query());
        Assert.Equal((true, "52998224725"), (kept.On, kept.PixKey));
    }

    [UnitFact]
    public async Task GivenSomeoneWhoIsNotAMember_WhenTheyTurnManualPixOnOrOff_ThenTheSellerDoesNotExistForThem()
    {
        // When
        var on = await OnHandler().HandleAsync(On(), Token);
        var off = await OffHandler().HandleAsync(Off(), Token);

        // Then
        Assert.Equal([SellerAccessMessages.NotFound], on.Errors);
        Assert.Equal([SellerAccessMessages.NotFound], off.Errors);
    }

    [UnitFact]
    public async Task GivenNoKeyNameOrCity_WhenAnOwnerTurnsManualPixOn_ThenEachFieldIsNamedAndNothingIsSaved()
    {
        // Given
        await MemberAsync();

        // When
        var result = await OnHandler().HandleAsync(On(pixKey: " ", receiverName: null, receiverCity: ""), Token);

        // Then (AF-02)
        Assert.Equal(
            [
                ManualPixMessages.PixKeyRequired, ManualPixMessages.ReceiverNameRequired,
                ManualPixMessages.ReceiverCityRequired
            ],
            result.Errors);
        Assert.Empty(_manualPix.Query());
        Assert.Empty(_seller.Changes);
    }

    [UnitTheory]
    [InlineData("529.982.247-24")]
    [InlineData("11987654321")]
    [InlineData("loja@")]
    [InlineData("123e4567e89b12d3a456426655440000")]
    public async Task GivenSomethingThatIsNotAPixKey_WhenAnOwnerTurnsManualPixOn_ThenTheKeyIsRefused(string pixKey)
    {
        // Given
        await MemberAsync();

        // When
        var result = await OnHandler().HandleAsync(On(pixKey: pixKey), Token);

        // Then (AF-02)
        Assert.Equal([ManualPixMessages.PixKeyInvalid], result.Errors);
        Assert.Empty(_manualPix.Query());
    }

    [UnitFact]
    public async Task GivenANameAndACityLongerThanABrCodeCarries_WhenAnOwnerTurnsManualPixOn_ThenBothAreRefused()
    {
        // Given
        await MemberAsync();

        // When
        var result = await OnHandler().HandleAsync(
            On(receiverName: new string('n', 26), receiverCity: new string('c', 16)), Token);
        var longest = await OnHandler().HandleAsync(
            On(receiverName: $" {new string('n', 25)} ", receiverCity: $" {new string('c', 15)} "), Token);

        // Then
        Assert.Equal([ManualPixMessages.ReceiverNameTooLong, ManualPixMessages.ReceiverCityTooLong], result.Errors);
        Assert.Contains($" {ManualPix.ReceiverNameMaxLength} ", ManualPixMessages.ReceiverNameTooLong);
        Assert.Contains($" {ManualPix.ReceiverCityMaxLength} ", ManualPixMessages.ReceiverCityTooLong);
        Assert.True(longest.Success, string.Join(", ", longest.Errors));
    }

    [UnitFact]
    public async Task GivenManualPixOn_WhenTheOwnerTurnsItOnWithAnotherKey_ThenTheSameRowChangesAndIsRecordedOnce()
    {
        // Given
        await MemberAsync();
        await OnHandler().HandleAsync(On(), Token);

        // When
        var changed = await OnHandler().HandleAsync(On(pixKey: "+55 (11) 98765-4321", receiverCity: "Campinas"), Token);
        var again = await OnHandler().HandleAsync(On(pixKey: "+5511987654321", receiverCity: "Campinas"), Token);

        // Then
        Assert.True(changed.Success, string.Join(", ", changed.Errors));
        Assert.True(again.Success, string.Join(", ", again.Errors));
        Assert.Equal([ManualPixMessages.TurnedOn], again.Messages);
        var saved = Assert.Single(_manualPix.Query());
        Assert.Equal((true, "+5511987654321", "Campinas"), (saved.On, saved.PixKey, saved.ReceiverCity));
        Assert.Equal("+5511987654321", again.Data!.PixKey);
        Assert.Equal(2, _seller.Changes.Count);
    }

    [UnitFact]
    public async Task GivenManualPixOn_WhenTheOwnerTurnsItOff_ThenItIsOffAndItsRowAndKeyStay()
    {
        // Given
        await MemberAsync();
        await OnHandler().HandleAsync(On(), Token);

        // When
        var off = await OffHandler().HandleAsync(Off(), Token);
        var again = await OffHandler().HandleAsync(Off(), Token);

        // Then (AF-03: nothing is deleted, so nothing that refers to the seller's manual Pix can be orphaned)
        Assert.True(off.Success, string.Join(", ", off.Errors));
        Assert.Equal([ManualPixMessages.TurnedOff], off.Messages);
        Assert.Equal((false, "52998224725", "Ada Lovelace", "Sao Paulo"),
            (off.Data!.On, off.Data.PixKey, off.Data.ReceiverName, off.Data.ReceiverCity));
        var kept = Assert.Single(_manualPix.Query());
        Assert.Equal((false, "52998224725"), (kept.On, kept.PixKey));
        Assert.True(again.Success);
        Assert.False(again.Data!.On);
        Assert.Equal(2, _seller.Changes.Count);
    }

    [UnitFact]
    public async Task GivenASellerThatNeverHadManualPix_WhenItsOwnerTurnsItOff_ThenItIsAnsweredOffAndNothingIsSaved()
    {
        // Given
        await MemberAsync();

        // When
        var result = await OffHandler().HandleAsync(Off(), Token);

        // Then
        Assert.True(result.Success, string.Join(", ", result.Errors));
        Assert.Equal([ManualPixMessages.TurnedOff], result.Messages);
        Assert.Equal((false, null, null, null),
            (result.Data!.On, result.Data.PixKey, result.Data.ReceiverName, result.Data.ReceiverCity));
        Assert.Empty(_manualPix.Query());
        Assert.Empty(_seller.Changes);
    }

    [UnitFact]
    public async Task GivenManualPixTurnedOff_WhenTheOwnerTurnsItOnAgain_ThenTheSameRowIsOn()
    {
        // Given
        await MemberAsync();
        await OnHandler().HandleAsync(On(), Token);
        await OffHandler().HandleAsync(Off(), Token);

        // When
        var result = await OnHandler().HandleAsync(On(), Token);

        // Then
        Assert.True(result.Success, string.Join(", ", result.Errors));
        Assert.True(Assert.Single(_manualPix.Query()).On);
        Assert.Equal(3, _seller.Changes.Count);
    }

    [UnitFact]
    public async Task GivenAnotherSellersManualPix_WhenAnOwnerTurnsTheirsOn_ThenTheOtherIsNotTouched()
    {
        // Given
        await MemberAsync();
        var other = Seller.Create("Beta", "BR", _clock.GetUtcNow());
        await _manualPix.CreateAsync(
            ManualPix.TurnOnFor(other, "loja@example.com", "Beta", "Recife", Guid.NewGuid(), _clock.GetUtcNow()), Token);

        // When
        await OnHandler().HandleAsync(On(), Token);
        await OffHandler().HandleAsync(Off(), Token);

        // Then
        Assert.Equal(2, _manualPix.Query().Count());
        var others = _manualPix.Query().Single(x => x.Seller == other);
        Assert.Equal((true, "loja@example.com"), (others.On, others.PixKey));
    }
}
