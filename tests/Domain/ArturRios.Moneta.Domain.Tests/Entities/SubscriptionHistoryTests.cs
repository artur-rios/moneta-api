using System.Text.Json;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Domain.Tests.Entities;

/// <summary>UC-44 step 1 (FR-RP-04): a member's change to a subscription goes into the seller's change history.</summary>
public class SubscriptionHistoryTests
{
    private static readonly DateTimeOffset s_start = new(2027, 3, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_admin = Guid.NewGuid();
    private readonly Seller _seller = Seller.Create("Shop", "BR", s_start.AddYears(-1));

    private Subscription Start()
    {
        var product = Product.Create(_seller, "Pro", null, ProductKind.Plan, s_admin, s_start);
        var price = Price.Create(product, new PriceTerms(5_000, null, PriceInterval.Monthly, null, false), s_admin,
            s_start);
        var checkout = Checkout.Open(Integration.Create(_seller, "App", s_admin, s_start), new CheckoutTerms(price, 1,
            null, null, "ada@example.com", null, new Dictionary<string, string>(), "https://app.example.com/ok",
            "https://app.example.com/back", s_start.AddHours(2)), s_start);
        checkout.SetCustomerDetails("ada@example.com", "Ada", "BR", null);
        var customer = Customer.Create(_seller, "ada@example.com", "Ada", "BR", null, s_start);

        return Subscription.Start(checkout, customer, null, false, s_start);
    }

    private IEnumerable<ChangeEntry> SubscriptionEntries =>
        _seller.Changes.Where(x => x.RecordKind == ChangeRecordKind.Subscription);

    [UnitFact]
    public void GivenAMemberCancelingAtPeriodEnd_WhenRecorded_ThenTheEntryHoldsTheTermsBeforeAndAfter()
    {
        var subscription = Start();
        var before = subscription.HistoryJson();
        subscription.SetCancelAtPeriodEnd(true);

        subscription.Record(s_admin, before, null, s_start.AddDays(2));

        var entry = Assert.Single(SubscriptionEntries);
        Assert.Equal((s_admin, subscription.PublicId, s_start.AddDays(2)), (entry.Actor, entry.RecordId, entry.At));
        Assert.False(JsonDocument.Parse(entry.Before!).RootElement.GetProperty("cancelAtPeriodEnd").GetBoolean());
        var after = JsonDocument.Parse(entry.After!).RootElement;
        Assert.True(after.GetProperty("cancelAtPeriodEnd").GetBoolean());
        Assert.Equal(("Active", 1), (after.GetProperty("state").GetString(), after.GetProperty("quantity").GetInt32()));
        Assert.False(after.TryGetProperty("bill", out _));
    }

    [UnitFact]
    public void GivenAChangeThatChargedABill_WhenRecorded_ThenTheEntryNamesTheBill()
    {
        var subscription = Start();
        var bill = Guid.NewGuid();

        subscription.Record(s_admin, subscription.HistoryJson(), bill, s_start.AddDays(2));

        Assert.Equal(bill,
            JsonDocument.Parse(Assert.Single(SubscriptionEntries).After!).RootElement.GetProperty("bill")
                .GetGuid());
    }
}
