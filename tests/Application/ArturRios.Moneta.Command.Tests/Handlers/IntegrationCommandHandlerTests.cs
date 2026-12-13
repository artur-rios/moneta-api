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

public class IntegrationCommandHandlerTests
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero));
    private readonly AsyncFakeRepository<Member, long> _members = new();
    private readonly AsyncFakeRepository<Integration, long> _integrations = new();
    private readonly Guid _person = Guid.NewGuid();
    private readonly Seller _seller;

    public IntegrationCommandHandlerTests() => _seller = Seller.Create("Alpha", "BR", _clock.GetUtcNow().AddDays(-30));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private SellerAccess Access() => new(_members, new AsyncFakeRepository<FormerMember, long>());

    private CreateIntegrationCommandHandler Creator() =>
        new(Access(), _integrations, new CreateIntegrationCommandValidator(), _clock);

    private DeleteIntegrationCommandHandler Deleter() => new(Access(), _integrations, _clock);

    private CreateApiKeyCommandHandler KeyCreator() => new(Access(), _integrations, _clock);

    private RevokeApiKeyCommandHandler KeyRevoker() => new(Access(), _integrations, _clock);

    private async Task MemberAsync(MemberRole role = MemberRole.Admin) =>
        await _members.CreateAsync(Member.Create(_seller, _person, "Ada", "ada@example.com", role,
            _clock.GetUtcNow()), Token);

    private CreateIntegrationCommand Create(string? name = "Heimdall") =>
        new() { Name = name, SellerId = _seller.PublicId, ActingIdentityId = _person };

    private async Task<Integration> IntegrationAsync(string name = "Heimdall", Seller? seller = null)
    {
        var integration = Integration.Create(seller ?? _seller, name, _person, _clock.GetUtcNow());
        await _integrations.CreateAsync(integration, Token);

        return integration;
    }

    private CreateApiKeyCommand NewKey(Guid integrationId) =>
        new() { SellerId = _seller.PublicId, IntegrationId = integrationId, ActingIdentityId = _person };

    private RevokeApiKeyCommand Revoke(Guid integrationId, Guid keyId) => new()
    {
        SellerId = _seller.PublicId,
        IntegrationId = integrationId,
        KeyId = keyId,
        ActingIdentityId = _person
    };

    private DeleteIntegrationCommand Delete(Guid integrationId) =>
        new() { SellerId = _seller.PublicId, IntegrationId = integrationId, ActingIdentityId = _person };

    [UnitTheory]
    [InlineData(MemberRole.Owner)]
    [InlineData(MemberRole.Admin)]
    public async Task GivenAnOwnerOrAdmin_WhenTheyCreateAnIntegration_ThenItIsSavedAndRecorded(MemberRole role)
    {
        // Given
        await MemberAsync(role);

        // When
        var result = await Creator().HandleAsync(Create(" Heimdall "), Token);

        // Then
        Assert.True(result.Success, string.Join(", ", result.Errors));
        Assert.Equal([IntegrationMessages.Created], result.Messages);
        var integration = Assert.Single(_integrations.Query());
        Assert.Equal("Heimdall", integration.Name);
        Assert.Equal((integration.PublicId, "Heimdall"), (result.Data!.Integration!.Id, result.Data.Integration.Name));
        Assert.Empty(result.Data.Integration.Keys);
        Assert.Equal(ChangeRecordKind.Integration, _seller.Changes.Last().RecordKind);
    }

    [UnitTheory]
    [InlineData(null)]
    [InlineData("  ")]
    public async Task GivenNoName_WhenAnAdminCreatesAnIntegration_ThenItIsABadRequest(string? name)
    {
        // Given
        await MemberAsync();

        // When
        var result = await Creator().HandleAsync(Create(name), Token);

        // Then
        Assert.Equal([IntegrationMessages.NameRequired], result.Errors);
        Assert.Empty(_integrations.Query());
    }

    [UnitFact]
    public async Task GivenANameOver100Characters_WhenAnAdminCreatesAnIntegration_ThenItIsABadRequest()
    {
        // Given
        await MemberAsync();

        // When
        var result = await Creator().HandleAsync(Create(new string('a', 101)), Token);

        // Then
        Assert.Equal([IntegrationMessages.NameTooLong], result.Errors);
    }

    [UnitFact]
    public async Task GivenANameTakenInAnotherCase_WhenAnAdminCreatesIt_ThenItIsAConflictUnlessTheOtherIsDeleted()
    {
        // Given
        await MemberAsync();
        await IntegrationAsync("Heimdall");
        var deleted = await IntegrationAsync("Old app");
        deleted.Delete(_person, _clock.GetUtcNow());
        await IntegrationAsync("Elsewhere", Seller.Create("Beta", "BR", _clock.GetUtcNow()));

        // When
        var taken = await Creator().HandleAsync(Create("HEIMDALL"), Token);
        var reused = await Creator().HandleAsync(Create("old app"), Token);
        var elsewhere = await Creator().HandleAsync(Create("elsewhere"), Token);

        // Then
        Assert.Equal([IntegrationMessages.NameTaken], taken.Errors);
        Assert.True(reused.Success, string.Join(", ", reused.Errors));
        Assert.True(elsewhere.Success, string.Join(", ", elsewhere.Errors));
    }

    [UnitFact]
    public async Task GivenAViewer_WhenTheyChangeIntegrationsOrKeys_ThenEachIsRefused()
    {
        // Given
        await MemberAsync(MemberRole.Viewer);
        var integration = await IntegrationAsync();
        var (key, _) = integration.IssueKey(_person, _clock.GetUtcNow());

        // When
        var results = new[]
        {
            (await Creator().HandleAsync(Create("Other"), Token)).Errors,
            (await KeyCreator().HandleAsync(NewKey(integration.PublicId), Token)).Errors,
            (await KeyRevoker().HandleAsync(Revoke(integration.PublicId, key.PublicId), Token)).Errors,
            (await Deleter().HandleAsync(Delete(integration.PublicId), Token)).Errors
        };

        // Then
        Assert.All(results, errors => Assert.Equal([SellerAccessMessages.RoleForbids], errors));
        Assert.True(key.IsActive);
        Assert.Null(integration.DeletedAt);
    }

    [UnitFact]
    public async Task GivenASuspendedSeller_WhenAnAdminCreatesAKey_ThenTheyAreRefused()
    {
        // Given
        await MemberAsync();
        var integration = await IntegrationAsync();
        _seller.State = SellerState.Suspended;

        // When
        var result = await KeyCreator().HandleAsync(NewKey(integration.PublicId), Token);

        // Then
        Assert.Equal([SellerAccessMessages.Suspended], result.Errors);
        Assert.Empty(integration.ApiKeys);
    }

    [UnitFact]
    public async Task GivenAnIntegration_WhenAnAdminCreatesTwoKeys_ThenEachIsShownOnceAndBothStayActive()
    {
        // Given
        await MemberAsync();
        var integration = await IntegrationAsync();

        // When
        var first = await KeyCreator().HandleAsync(NewKey(integration.PublicId), Token);
        var second = await KeyCreator().HandleAsync(NewKey(integration.PublicId), Token);

        // Then
        Assert.Equal([IntegrationMessages.KeyCreated], first.Messages);
        Assert.StartsWith(ApiKey.KeyStart, first.Data!.Secret);
        Assert.NotEqual(first.Data.Secret, second.Data!.Secret);
        Assert.Equal(first.Data.Secret![..ApiKey.PrefixLength], first.Data.Key!.Prefix);
        Assert.Equal(2, integration.ActiveKeys.Count());
        Assert.Equal(ApiKey.HashOf(first.Data.Secret), integration.ApiKeys[0].Hash);
    }

    [UnitFact]
    public async Task GivenAnActiveKey_WhenAnAdminRevokesItTwice_ThenItIsRevokedOnceAndTheSecondIsFine()
    {
        // Given
        await MemberAsync();
        var integration = await IntegrationAsync();
        var (key, _) = integration.IssueKey(_person, _clock.GetUtcNow());
        var changes = _seller.Changes.Count;

        // When
        var first = await KeyRevoker().HandleAsync(Revoke(integration.PublicId, key.PublicId), Token);
        _clock.Advance(TimeSpan.FromHours(1));
        var second = await KeyRevoker().HandleAsync(Revoke(integration.PublicId, key.PublicId), Token);

        // Then
        Assert.Equal([IntegrationMessages.KeyRevoked], first.Messages);
        Assert.True(second.Success, string.Join(", ", second.Errors));
        Assert.Equal(_clock.GetUtcNow().AddHours(-1), key.RevokedAt);
        Assert.Equal(key.RevokedAt, second.Data!.Key!.RevokedAt);
        Assert.Equal(changes + 1, _seller.Changes.Count);
    }

    [UnitFact]
    public async Task GivenAnIntegrationWithKeys_WhenAnAdminDeletesIt_ThenItsKeysAreRevokedAndItIsGoneAfterwards()
    {
        // Given
        await MemberAsync();
        var integration = await IntegrationAsync();
        var (key, _) = integration.IssueKey(_person, _clock.GetUtcNow());

        // When
        var deleted = await Deleter().HandleAsync(Delete(integration.PublicId), Token);
        var again = await Deleter().HandleAsync(Delete(integration.PublicId), Token);
        var newKey = await KeyCreator().HandleAsync(NewKey(integration.PublicId), Token);
        var revoke = await KeyRevoker().HandleAsync(Revoke(integration.PublicId, key.PublicId), Token);

        // Then
        Assert.Equal([IntegrationMessages.Deleted], deleted.Messages);
        Assert.NotNull(deleted.Data!.Integration!.DeletedAt);
        Assert.False(key.IsActive);
        Assert.Equal([IntegrationMessages.NotFound], again.Errors);
        Assert.Equal([IntegrationMessages.NotFound], newKey.Errors);
        Assert.Equal([IntegrationMessages.NotFound], revoke.Errors);
    }

    [UnitFact]
    public async Task GivenAnotherSellersIntegrationOrAnUnknownKey_WhenAnAdminActsOnThem_ThenTheyAreNotFound()
    {
        // Given
        await MemberAsync();
        var mine = await IntegrationAsync();
        var theirs = await IntegrationAsync("Theirs", Seller.Create("Beta", "BR", _clock.GetUtcNow()));
        var (theirKey, _) = theirs.IssueKey(_person, _clock.GetUtcNow());

        // When
        var newKey = await KeyCreator().HandleAsync(NewKey(theirs.PublicId), Token);
        var deleted = await Deleter().HandleAsync(Delete(theirs.PublicId), Token);
        var foreignKey = await KeyRevoker().HandleAsync(Revoke(mine.PublicId, theirKey.PublicId), Token);
        var unknownKey = await KeyRevoker().HandleAsync(Revoke(mine.PublicId, Guid.NewGuid()), Token);

        // Then
        Assert.Equal([IntegrationMessages.NotFound], newKey.Errors);
        Assert.Equal([IntegrationMessages.NotFound], deleted.Errors);
        Assert.Equal([IntegrationMessages.KeyNotFound], foreignKey.Errors);
        Assert.Equal([IntegrationMessages.KeyNotFound], unknownKey.Errors);
        Assert.True(theirKey.IsActive);
        Assert.Null(theirs.DeletedAt);
    }
}
