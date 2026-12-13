using System.Text.Json;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Domain.Tests.Entities;

public class PaymentOrdersTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_owner = Guid.NewGuid();
    private readonly Seller _seller = Seller.Create("Shop", "BR", s_now);

    private PaymentAccount Connect(string company, params string[] currencies) =>
        PaymentAccount.Connect(_seller, company, "v1:protected", 1, new Dictionary<string, string>(),
            [PaymentMethodKind.Card], currencies, s_owner, s_now);

    [UnitFact]
    public void GivenEveryAccountThatServesAnOrder_WhenItIsCheckedInAnotherOrder_ThenThereIsNoProblem()
    {
        // Given
        var stripe = Connect("stripe", "BRL", "USD");
        var other = Connect("other", "BRL");

        // When
        var problems = PaymentOrders.Check(PaymentMethodKind.Card, "BRL", [other.PublicId, stripe.PublicId],
            [stripe, other]);

        // Then
        Assert.Empty(problems);
    }

    [UnitFact]
    public void GivenAnOrder_WhenItNamesAnAccountTwiceAnUnknownOneAndOneThatCannotServeIt_ThenEachIsAProblem()
    {
        // Given
        var stripe = Connect("stripe", "BRL", "USD");
        var brazilian = Connect("pagarme", "BRL");
        var unknown = Guid.NewGuid();

        // When
        var problems = PaymentOrders.Check(PaymentMethodKind.Card, "USD",
            [stripe.PublicId, stripe.PublicId, unknown, brazilian.PublicId], [stripe, brazilian]);

        // Then
        Assert.Equal(
        [
            new PaymentOrderProblem(PaymentOrderProblemKind.Repeated, stripe.PublicId, "stripe"),
            new PaymentOrderProblem(PaymentOrderProblemKind.Unknown, unknown, null),
            new PaymentOrderProblem(PaymentOrderProblemKind.CannotServe, brazilian.PublicId, "pagarme")
        ], problems);
    }

    [UnitFact]
    public void GivenAnOrder_WhenItLeavesOutAnAccountThatServesIt_ThenThatIsAProblem()
    {
        // Given
        var stripe = Connect("stripe", "BRL");
        var other = Connect("other", "BRL");

        // When
        var problems = PaymentOrders.Check(PaymentMethodKind.Card, "BRL", [stripe.PublicId], [stripe, other]);

        // Then
        Assert.Equal([new PaymentOrderProblem(PaymentOrderProblemKind.LeftOut, other.PublicId, "other")], problems);
    }

    [UnitFact]
    public void GivenAccountsInTheOwnersOrder_WhenTheyArePlaced_ThenTheirPositionsCountFromOne()
    {
        // Given
        var stripe = Connect("stripe", "BRL");
        var other = Connect("other", "BRL");

        // When
        var entries = PaymentOrders.Place(7, PaymentMethodKind.Card, "BRL", [other, stripe]);

        // Then
        Assert.Collection(entries,
            entry =>
            {
                Assert.Same(other, entry.PaymentAccount);
                Assert.Equal((7L, PaymentMethodKind.Card, "BRL", 1), (entry.SellerId, entry.Method, entry.Currency,
                    entry.Position));
            },
            entry => Assert.Equal((stripe, 2), (entry.PaymentAccount, entry.Position)));
    }

    [UnitFact]
    public void GivenAnOrderThatChanged_WhenItIsRecorded_ThenTheHistoryHoldsItBeforeAndAfter()
    {
        // Given
        var stripe = Connect("stripe", "BRL");
        var other = Connect("other", "BRL");

        // When
        var entry = PaymentOrders.Record(_seller, PaymentMethodKind.Card, "BRL", [stripe, other], [other, stripe],
            s_owner, s_now);

        // Then
        Assert.NotNull(entry);
        Assert.Equal((ChangeRecordKind.PaymentAccount, _seller.PublicId, s_owner, s_now),
            (entry.RecordKind, entry.RecordId, entry.Actor, entry.At));
        var before = JsonDocument.Parse(entry.Before!).RootElement;
        var after = JsonDocument.Parse(entry.After!).RootElement;
        Assert.Equal("Card", after.GetProperty("method").GetString());
        Assert.Equal("BRL", after.GetProperty("currency").GetString());
        Assert.Equal(["stripe", "other"],
            before.GetProperty("accounts").EnumerateArray().Select(a => a.GetProperty("company").GetString()));
        Assert.Equal([other.PublicId, stripe.PublicId],
            after.GetProperty("accounts").EnumerateArray().Select(a => a.GetProperty("id").GetGuid()));
    }

    [UnitFact]
    public void GivenAnOrderThatDidNotChange_WhenItIsRecorded_ThenNothingIsRecorded()
    {
        // Given
        var stripe = Connect("stripe", "BRL");

        // When
        var entry = PaymentOrders.Record(_seller, PaymentMethodKind.Card, "BRL", [stripe], [stripe], s_owner, s_now);

        // Then
        Assert.Null(entry);
    }
}
