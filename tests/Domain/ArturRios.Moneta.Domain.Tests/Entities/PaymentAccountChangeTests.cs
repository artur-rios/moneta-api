using System.Text.Json;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Domain.Tests.Entities;

public class PaymentAccountChangeTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_owner = Guid.NewGuid();
    private readonly Seller _seller = Seller.Create("Shop", "BR", s_now);

    private PaymentAccount Connect(string company, params string[] currencies) =>
        PaymentAccount.Connect(_seller, company, "v1:old", 1, new Dictionary<string, string> { ["api_key"] = "1111" },
            [PaymentMethodKind.Card], currencies, s_owner, s_now);

    [UnitFact]
    public void GivenAnAccount_WhenItsCredentialsAreReplaced_ThenTheyAndWhatItServesChangeAndAreRecordedWithoutValues()
    {
        // Given
        var account = Connect("stripe", "BRL", "USD");
        var later = s_now.AddDays(1);

        // When
        account.ReplaceCredentials("v2:new", 2, new Dictionary<string, string> { ["api_key"] = "9999" },
            [PaymentMethodKind.Card], ["BRL"], s_owner, later);

        // Then
        Assert.Equal(("v2:new", 2, "9999"), (account.Credentials, account.KeyVersion, account.CredentialHints["api_key"]));
        Assert.Equal(["BRL"], account.Currencies);
        var entry = _seller.Changes.Last();
        Assert.Equal((ChangeRecordKind.PaymentAccount, account.PublicId, s_owner, later),
            (entry.RecordKind, entry.RecordId, entry.Actor, entry.At));
        Assert.Equal(["BRL", "USD"], JsonDocument.Parse(entry.Before!).RootElement.GetProperty("currencies")
            .EnumerateArray().Select(x => x.GetString()));
        var after = JsonDocument.Parse(entry.After!).RootElement;
        Assert.Equal("replaced", after.GetProperty("credentials").GetString());
        Assert.Equal(["BRL"], after.GetProperty("currencies").EnumerateArray().Select(x => x.GetString()));
        Assert.DoesNotContain("9999", entry.After);
        Assert.DoesNotContain("1111", entry.Before);
    }

    [UnitFact]
    public void GivenAnAccount_WhenItIsRemoved_ThenItIsRemovedAndRecordedBeforeOnly()
    {
        // Given
        var account = Connect("stripe", "BRL");

        // When
        account.Remove(s_owner, s_now.AddDays(1));

        // Then
        Assert.Equal(PaymentAccountState.Removed, account.State);
        var entry = _seller.Changes.Last();
        Assert.Equal((ChangeRecordKind.PaymentAccount, account.PublicId), (entry.RecordKind, entry.RecordId));
        Assert.Equal("Active", JsonDocument.Parse(entry.Before!).RootElement.GetProperty("state").GetString());
        Assert.Null(entry.After);
    }

    [UnitFact]
    public void GivenAnAccountThatNowServesUsdOnly_WhenItsOrdersFollow_ThenItLeavesBrlAndGoesLastInUsd()
    {
        // Given
        var other = Connect("other", "BRL", "USD");
        var account = Connect("stripe", "BRL");
        List<PaymentOrderEntry> existing = [.. PaymentOrders.Append(other, []), .. PaymentOrders.Append(account,
            PaymentOrders.Append(other, []))];
        account.ReplaceCredentials("v2:new", 2, new Dictionary<string, string>(), [PaymentMethodKind.Card], ["USD"],
            s_owner, s_now);

        // When
        var (stale, added) = PaymentOrders.Follow(account, existing);

        // Then
        var gone = Assert.Single(stale);
        Assert.Equal((account, "BRL"), (gone.PaymentAccount, gone.Currency));
        var placed = Assert.Single(added);
        Assert.Equal((account, PaymentMethodKind.Card, "USD", 2),
            (placed.PaymentAccount, placed.Method, placed.Currency, placed.Position));
    }

    [UnitFact]
    public void GivenAnAccountWhoseServiceDidNotChange_WhenItsOrdersFollow_ThenNothingMoves()
    {
        // Given
        var account = Connect("stripe", "BRL", "USD");
        var existing = PaymentOrders.Append(account, []);

        // When
        var (stale, added) = PaymentOrders.Follow(account, existing);

        // Then
        Assert.Empty(stale);
        Assert.Empty(added);
    }
}
