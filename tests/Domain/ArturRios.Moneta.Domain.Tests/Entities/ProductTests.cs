using System.Text.Json;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Domain.Tests.Entities;

public class ProductTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_admin = Guid.NewGuid();
    private readonly Seller _seller = Seller.Create("Shop", "BR", s_now);

    [UnitFact]
    public void GivenANameAndKind_WhenAProductIsCreated_ThenItIsActiveTrimmedAndRecorded()
    {
        // When
        var product = Product.Create(_seller, "  Pro plan ", "  Everything ", ProductKind.Plan, s_admin, s_now);

        // Then
        Assert.Equal(("Pro plan", "Everything", ProductKind.Plan), (product.Name, product.Description, product.Kind));
        Assert.Null(product.ArchivedAt);
        Assert.Same(_seller, product.Seller);
        var entry = Assert.Single(_seller.Changes);
        Assert.Equal((ChangeRecordKind.Product, product.PublicId, s_admin), (entry.RecordKind, entry.RecordId, entry.Actor));
        Assert.Null(entry.Before);
        var after = JsonDocument.Parse(entry.After!).RootElement;
        Assert.Equal("Plan", after.GetProperty("kind").GetString());
        Assert.Equal("Pro plan", after.GetProperty("name").GetString());
    }

    [UnitFact]
    public void GivenABlankDescription_WhenAProductIsCreated_ThenItHasNone()
    {
        // When
        var product = Product.Create(_seller, "Book", "   ", ProductKind.OneOff, s_admin, s_now);

        // Then
        Assert.Null(product.Description);
    }

    [UnitFact]
    public void GivenAProduct_WhenItsNameChanges_ThenItIsRecordedBeforeAndAfter()
    {
        // Given
        var product = Product.Create(_seller, "Pro", null, ProductKind.Plan, s_admin, s_now);

        // When
        var changed = product.Change("Pro plus", "More", s_admin, s_now.AddDays(1));

        // Then
        Assert.True(changed);
        Assert.Equal(("Pro plus", "More"), (product.Name, product.Description));
        var entry = _seller.Changes.Last();
        Assert.Equal("Pro", JsonDocument.Parse(entry.Before!).RootElement.GetProperty("name").GetString());
        Assert.Equal("Pro plus", JsonDocument.Parse(entry.After!).RootElement.GetProperty("name").GetString());
    }

    [UnitFact]
    public void GivenAProduct_WhenItIsChangedToWhatItIs_ThenNothingIsRecorded()
    {
        // Given
        var product = Product.Create(_seller, "Pro", "All", ProductKind.Plan, s_admin, s_now);

        // When
        var changed = product.Change(" Pro ", "All ", s_admin, s_now);

        // Then
        Assert.False(changed);
        Assert.Single(_seller.Changes);
    }

    [UnitFact]
    public void GivenAProduct_WhenItIsArchivedTwice_ThenItIsArchivedOnceAndRecordedOnce()
    {
        // Given
        var product = Product.Create(_seller, "Pro", null, ProductKind.Plan, s_admin, s_now);
        var later = s_now.AddDays(2);

        // When
        var first = product.Archive(s_admin, later);
        var second = product.Archive(s_admin, later.AddDays(1));

        // Then
        Assert.True(first);
        Assert.False(second);
        Assert.Equal(later, product.ArchivedAt);
        Assert.Equal(2, _seller.Changes.Count);
        Assert.Equal(later, JsonDocument.Parse(_seller.Changes.Last().After!).RootElement.GetProperty("archivedAt")
            .GetDateTimeOffset());
    }
}
