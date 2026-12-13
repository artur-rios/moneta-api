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

public class ProductCommandHandlerTests
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero));
    private readonly AsyncFakeRepository<Member, long> _members = new();
    private readonly AsyncFakeRepository<Product, long> _products = new();
    private readonly Guid _person = Guid.NewGuid();
    private readonly Seller _seller;

    public ProductCommandHandlerTests() => _seller = Seller.Create("Alpha", "BR", _clock.GetUtcNow().AddDays(-30));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private SellerAccess Access() => new(_members, new AsyncFakeRepository<FormerMember, long>());

    private CreateProductCommandHandler Creator() =>
        new(Access(), _products, new CreateProductCommandValidator(), _clock);

    private UpdateProductCommandHandler Updater() =>
        new(Access(), _products, new UpdateProductCommandValidator(), _clock);

    private ArchiveProductCommandHandler Archiver() => new(Access(), _products, _clock);

    private async Task MemberAsync(MemberRole role = MemberRole.Admin) =>
        await _members.CreateAsync(Member.Create(_seller, _person, "Ada", "ada@example.com", role,
            _clock.GetUtcNow()), Token);

    private CreateProductCommand Create(string? name = "Pro plan", string? kind = "Plan",
        string? description = "Everything") => new()
        {
            Name = name,
            Description = description,
            Kind = kind,
            SellerId = _seller.PublicId,
            ActingIdentityId = _person
        };

    private async Task<Product> ProductAsync(Seller? seller = null, ProductKind kind = ProductKind.Plan)
    {
        var product = Product.Create(seller ?? _seller, "Pro", null, kind, _person, _clock.GetUtcNow());
        await _products.CreateAsync(product, Token);

        return product;
    }

    [UnitTheory]
    [InlineData(MemberRole.Owner, "Plan", ProductKind.Plan)]
    [InlineData(MemberRole.Admin, "oneoff", ProductKind.OneOff)]
    public async Task GivenAnOwnerOrAdmin_WhenTheyCreateAProduct_ThenItIsSavedWithItsKindAndRecorded(MemberRole role,
        string kind, ProductKind expected)
    {
        // Given
        await MemberAsync(role);

        // When
        var result = await Creator().HandleAsync(Create(kind: kind), Token);

        // Then
        Assert.True(result.Success, string.Join(", ", result.Errors));
        Assert.Equal([ProductMessages.Created], result.Messages);
        var product = Assert.Single(_products.Query());
        Assert.Equal(("Pro plan", "Everything", expected), (product.Name, product.Description, product.Kind));
        Assert.Equal(product.PublicId, result.Data!.Id);
        Assert.Equal(ChangeRecordKind.Product, Assert.Single(_seller.Changes).RecordKind);
    }

    [UnitFact]
    public async Task GivenAViewer_WhenTheyCreateChangeOrArchiveAProduct_ThenTheyAreRefused()
    {
        // Given
        await MemberAsync(MemberRole.Viewer);
        var product = await ProductAsync();

        // When
        var created = await Creator().HandleAsync(Create(), Token);
        var updated = await Updater().HandleAsync(new UpdateProductCommand
        {
            Name = "New",
            SellerId = _seller.PublicId,
            ProductId = product.PublicId,
            ActingIdentityId = _person
        }, Token);
        var archived = await Archiver().HandleAsync(new ArchiveProductCommand
        {
            SellerId = _seller.PublicId,
            ProductId = product.PublicId,
            ActingIdentityId = _person
        }, Token);

        // Then
        Assert.Equal([SellerAccessMessages.RoleForbids], created.Errors);
        Assert.Equal([SellerAccessMessages.RoleForbids], updated.Errors);
        Assert.Equal([SellerAccessMessages.RoleForbids], archived.Errors);
        Assert.Equal(("Pro", null), (product.Name, product.ArchivedAt));
    }

    [UnitFact]
    public async Task GivenASuspendedSeller_WhenAnAdminCreatesAProduct_ThenTheyAreRefused()
    {
        // Given
        _seller.State = SellerState.Suspended;
        await MemberAsync();

        // When
        var result = await Creator().HandleAsync(Create(), Token);

        // Then
        Assert.Equal([SellerAccessMessages.Suspended], result.Errors);
    }

    [UnitFact]
    public async Task GivenNoNameATooLongDescriptionAndAnUnknownKind_WhenAnAdminCreatesAProduct_ThenEachIsRefused()
    {
        // Given
        await MemberAsync();

        // When
        var result = await Creator().HandleAsync(Create(" ", "Bundle", new string('d', 2001)), Token);
        var tooLong = await Creator().HandleAsync(Create(new string('n', 201)), Token);
        var noKind = await Creator().HandleAsync(Create(kind: null), Token);

        // Then
        Assert.Equal([ProductMessages.NameRequired, ProductMessages.DescriptionTooLong, ProductMessages.KindInvalid],
            result.Errors);
        Assert.Equal([ProductMessages.NameTooLong], tooLong.Errors);
        Assert.Equal([ProductMessages.KindInvalid], noKind.Errors);
        Assert.Empty(_products.Query());
    }

    [UnitFact]
    public async Task GivenAProduct_WhenAnAdminRenamesItGivingItsKind_ThenItIsSaved()
    {
        // Given
        await MemberAsync();
        var product = await ProductAsync();

        // When
        var result = await Updater().HandleAsync(new UpdateProductCommand
        {
            Name = "Pro plus",
            Description = "More",
            Kind = "Plan",
            SellerId = _seller.PublicId,
            ProductId = product.PublicId,
            ActingIdentityId = _person
        }, Token);

        // Then
        Assert.True(result.Success, string.Join(", ", result.Errors));
        Assert.Equal([ProductMessages.Saved], result.Messages);
        Assert.Equal(("Pro plus", "More"), (product.Name, product.Description));
        Assert.Equal(2, _seller.Changes.Count);
    }

    [UnitFact]
    public async Task GivenAPlan_WhenAnAdminTriesToMakeItOneOff_ThenTheKindCannotChange()
    {
        // Given
        await MemberAsync();
        var product = await ProductAsync();

        // When
        var result = await Updater().HandleAsync(new UpdateProductCommand
        {
            Name = "Pro",
            Kind = "OneOff",
            SellerId = _seller.PublicId,
            ProductId = product.PublicId,
            ActingIdentityId = _person
        }, Token);

        // Then
        Assert.Equal([ProductMessages.KindUnchangeable], result.Errors);
        Assert.Equal(ProductKind.Plan, product.Kind);
    }

    [UnitFact]
    public async Task GivenAnUnknownProductAndAnotherSellers_WhenAnAdminChangesOrArchivesThem_ThenTheyAreNotFound()
    {
        // Given
        await MemberAsync();
        var elsewhere = await ProductAsync(Seller.Create("Beta", "BR", _clock.GetUtcNow()));

        foreach (var id in new[] { Guid.NewGuid(), elsewhere.PublicId })
        {
            // When
            var updated = await Updater().HandleAsync(new UpdateProductCommand
            {
                Name = "New",
                SellerId = _seller.PublicId,
                ProductId = id,
                ActingIdentityId = _person
            }, Token);
            var archived = await Archiver().HandleAsync(new ArchiveProductCommand
            {
                SellerId = _seller.PublicId,
                ProductId = id,
                ActingIdentityId = _person
            }, Token);

            // Then
            Assert.Equal([ProductMessages.NotFound], updated.Errors);
            Assert.Equal([ProductMessages.NotFound], archived.Errors);
        }

        Assert.Equal("Pro", elsewhere.Name);
    }

    [UnitFact]
    public async Task GivenAProduct_WhenAnAdminArchivesItTwice_ThenItIsArchivedOnceAndBothSucceed()
    {
        // Given
        await MemberAsync();
        var product = await ProductAsync();
        var command = new ArchiveProductCommand
        {
            SellerId = _seller.PublicId,
            ProductId = product.PublicId,
            ActingIdentityId = _person
        };

        // When
        var first = await Archiver().HandleAsync(command, Token);
        _clock.Advance(TimeSpan.FromDays(1));
        var second = await Archiver().HandleAsync(command, Token);

        // Then
        Assert.Equal([ProductMessages.Archived], first.Messages);
        Assert.Equal([ProductMessages.Archived], second.Messages);
        Assert.Equal(_clock.GetUtcNow().AddDays(-1), product.ArchivedAt);
        Assert.Equal(product.ArchivedAt, second.Data!.ArchivedAt);
        Assert.Equal(2, _seller.Changes.Count);
    }
}
