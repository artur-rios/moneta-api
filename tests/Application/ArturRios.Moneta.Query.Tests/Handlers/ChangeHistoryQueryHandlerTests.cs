using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Query.Handlers;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;

namespace ArturRios.Moneta.Query.Tests.Handlers;

/// <summary>UC-44: members review who changed what in the seller, and when (FR-RP-05).</summary>
public class ChangeHistoryQueryHandlerTests
{
    private static readonly DateTimeOffset s_now = new(2027, 3, 10, 12, 0, 0, TimeSpan.Zero);

    private readonly AsyncFakeRepository<Member, long> _members = new();
    private readonly AsyncFakeRepository<ChangeEntry, long> _entries = new();
    private readonly Guid _viewer = Guid.NewGuid();
    private readonly Guid _admin = Guid.NewGuid();
    private readonly Guid _platformAdmin = Guid.NewGuid();
    private readonly Seller _seller = Seller.Create("Alpha", "BR", s_now.AddYears(-1));
    private readonly Seller _other = Seller.Create("Beta", "BR", s_now.AddYears(-1));
    private long _nextId;

    public ChangeHistoryQueryHandlerTests()
    {
        _members.CreateAsync(Member.Create(_seller, _viewer, "Vera", "vera@example.com", MemberRole.Viewer,
            s_now)).GetAwaiter().GetResult();
        _members.CreateAsync(Member.Create(_seller, _admin, null, "adam@example.com", MemberRole.Admin, s_now))
            .GetAwaiter().GetResult();
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private ChangeHistoryQueryHandler Handler() =>
        new(new SellerAccess(_members, new AsyncFakeRepository<FormerMember, long>()), _entries, _members);

    private async Task<ChangeEntry> EntryAsync(Guid actor, ChangeRecordKind kind, DateTimeOffset at,
        Seller? seller = null)
    {
        var entry = new ChangeEntry
        {
            Id = ++_nextId,
            Seller = seller ?? _seller,
            SellerId = (seller ?? _seller).Id,
            Actor = actor,
            RecordKind = kind,
            RecordId = Guid.NewGuid(),
            Before = "{\"name\":\"Old\"}",
            After = "{\"name\":\"New\"}",
            At = at
        };
        await _entries.CreateAsync(entry, Token);

        return entry;
    }

    private Task<ArturRios.Output.DataOutput<ArturRios.Moneta.Query.Output.ChangeHistoryQueryOutput?>> AskAsync(
        string? kind = null, Guid? member = null, DateOnly? from = null, DateOnly? to = null, Guid? identity = null) =>
        Handler().HandleAsync(new ChangeHistoryQuery
        {
            SellerId = _seller.PublicId,
            IdentityId = identity ?? _viewer,
            Kind = kind,
            Member = member,
            From = from,
            To = to
        }, Token);

    [UnitFact]
    public async Task GivenEntries_WhenAViewerOpensTheHistory_ThenTheSellersAreListedNewestFirstWithWhoMadeThem()
    {
        // Steps 2 and 4
        var older = await EntryAsync(_admin, ChangeRecordKind.Product, s_now.AddDays(-3));
        var newer = await EntryAsync(_platformAdmin, ChangeRecordKind.SellerState, s_now.AddDays(-1));
        await EntryAsync(_admin, ChangeRecordKind.Product, s_now.AddDays(-2), _other);

        var output = await AskAsync();

        Assert.Equal([ChangeHistoryMessages.Retrieved], output.Messages);
        var entries = output.Data!.Entries;
        Assert.Equal([newer.RecordId, older.RecordId], entries.Select(x => x.RecordId));
        Assert.Equal((ChangeRecordKind.SellerState, _platformAdmin, null, null),
            (entries[0].RecordKind, entries[0].Actor, entries[0].ActorName, entries[0].ActorEmail));
        Assert.Equal(("adam@example.com", "{\"name\":\"Old\"}", "{\"name\":\"New\"}"),
            (entries[1].ActorEmail, entries[1].Before, entries[1].After));
    }

    [UnitFact]
    public async Task GivenEntries_WhenFilteredByKindMemberAndPeriod_ThenOnlyTheMatchingAreListed()
    {
        // Step 3
        var match = await EntryAsync(_admin, ChangeRecordKind.Coupon, s_now.AddDays(-2));
        await EntryAsync(_viewer, ChangeRecordKind.Coupon, s_now.AddDays(-2));
        await EntryAsync(_admin, ChangeRecordKind.Price, s_now.AddDays(-2));
        await EntryAsync(_admin, ChangeRecordKind.Coupon, s_now.AddDays(-9));

        var output = await AskAsync("coupon", _admin, new DateOnly(2027, 3, 5), new DateOnly(2027, 3, 8));

        Assert.Equal(match.RecordId, Assert.Single(output.Data!.Entries).RecordId);
    }

    [UnitFact]
    public async Task GivenAnUnknownKindOrAPeriodEndingBeforeItStarts_WhenAsked_ThenItIsRefused()
    {
        // AF-02
        var unknown = await AskAsync("Invoice");
        var number = await AskAsync("3");
        var backwards = await AskAsync(from: new DateOnly(2027, 3, 8), to: new DateOnly(2027, 3, 5));

        Assert.Equal([ChangeHistoryMessages.KindUnknown], unknown.Errors);
        Assert.Equal([ChangeHistoryMessages.KindUnknown], number.Errors);
        Assert.Equal([ChangeHistoryMessages.PeriodInvalid], backwards.Errors);
    }

    [UnitFact]
    public async Task GivenSomeoneOutsideTheSeller_WhenTheyAsk_ThenTheSellerIsNotFound()
    {
        // AF-01
        var output = await AskAsync(identity: Guid.NewGuid());

        Assert.Equal([SellerAccessMessages.NotFound], output.Errors);
    }

    [UnitFact]
    public async Task GivenMoreEntriesThanTheLimit_WhenAsked_ThenTheNewestAreListedAndItSaysThereIsMore()
    {
        for (var i = 0; i < ChangeHistoryQueryHandler.Limit + 1; i++)
        {
            await EntryAsync(_admin, ChangeRecordKind.Product, s_now.AddMinutes(-i));
        }

        var output = await AskAsync();

        Assert.Equal(ChangeHistoryQueryHandler.Limit, output.Data!.Entries.Count);
        Assert.True(output.Data.More);
        Assert.Equal(s_now, output.Data.Entries[0].At);
    }
}
