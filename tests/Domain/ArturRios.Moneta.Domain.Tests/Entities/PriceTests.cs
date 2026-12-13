using System.Text.Json;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Domain.Tests.Entities;

public class PriceTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_admin = Guid.NewGuid();
    private readonly Product _plan;

    public PriceTests() =>
        _plan = Product.Create(Seller.Create("Shop", "BR", s_now), "Pro", null, ProductKind.Plan, s_admin, s_now);

    private Price Monthly() =>
        Price.Create(_plan, new PriceTerms(4990, 999, PriceInterval.Monthly, 14, true), s_admin, s_now);

    [UnitFact]
    public void GivenAPlan_WhenAPriceIsCreated_ThenItKeepsItsTermsAndIsRecordedAgainstTheSeller()
    {
        // When
        var price = Monthly();

        // Then
        Assert.Equal(new PriceTerms(4990, 999, PriceInterval.Monthly, 14, true), price.Terms);
        Assert.Same(_plan, price.Product);
        Assert.Null(price.UsedAt);
        Assert.Null(price.ArchivedAt);
        var entry = _plan.Seller.Changes.Last();
        Assert.Equal((ChangeRecordKind.Price, price.PublicId, s_admin), (entry.RecordKind, entry.RecordId, entry.Actor));
        Assert.Null(entry.Before);
        var after = JsonDocument.Parse(entry.After!).RootElement;
        Assert.Equal(_plan.PublicId, after.GetProperty("productId").GetGuid());
        Assert.Equal((4990, "Monthly", true), (after.GetProperty("amountBrl").GetInt64(),
            after.GetProperty("interval").GetString(), after.GetProperty("perSeat").GetBoolean()));
    }

    [UnitFact]
    public void GivenAnUnusedPrice_WhenItsTermsChange_ThenTheyAreSavedAndRecordedBeforeAndAfter()
    {
        // Given
        var price = Monthly();
        var changes = _plan.Seller.Changes.Count;
        var terms = new PriceTerms(5990, null, PriceInterval.Yearly, null, false);

        // When
        var changed = price.Change(terms, s_admin, s_now);

        // Then
        Assert.True(changed);
        Assert.Equal(terms, price.Terms);
        var entry = _plan.Seller.Changes.Last();
        Assert.Equal(changes + 1, _plan.Seller.Changes.Count);
        Assert.Equal(4990, JsonDocument.Parse(entry.Before!).RootElement.GetProperty("amountBrl").GetInt64());
        Assert.Equal(JsonValueKind.Null, JsonDocument.Parse(entry.After!).RootElement.GetProperty("amountUsd").ValueKind);
    }

    [UnitFact]
    public void GivenAPrice_WhenItIsChangedToTheSameTerms_ThenNothingIsRecorded()
    {
        // Given
        var price = Monthly();
        var changes = _plan.Seller.Changes.Count;

        // When
        var changed = price.Change(price.Terms, s_admin, s_now);

        // Then
        Assert.False(changed);
        Assert.Equal(changes, _plan.Seller.Changes.Count);
    }

    [UnitFact]
    public void GivenAPrice_WhenACheckoutUsesItTwice_ThenItIsFrozenFromTheFirstUse()
    {
        // Given
        var price = Monthly();

        // When
        price.MarkUsed(s_now);
        price.MarkUsed(s_now.AddDays(1));

        // Then
        Assert.Equal(s_now, price.UsedAt);
        Assert.True(price.Frozen);
    }

    [UnitFact]
    public void GivenAPrice_WhenItIsArchivedTwice_ThenItIsArchivedAndRecordedOnce()
    {
        // Given
        var price = Monthly();
        var changes = _plan.Seller.Changes.Count;

        // When
        var first = price.Archive(s_admin, s_now);
        var second = price.Archive(s_admin, s_now.AddDays(1));

        // Then
        Assert.Equal((true, false), (first, second));
        Assert.Equal(s_now, price.ArchivedAt);
        Assert.Equal(changes + 1, _plan.Seller.Changes.Count);
        Assert.Equal(s_now, JsonDocument.Parse(_plan.Seller.Changes.Last().After!).RootElement
            .GetProperty("archivedAt").GetDateTimeOffset());
    }
}
