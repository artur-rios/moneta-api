using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Query.Handlers;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;

namespace ArturRios.Moneta.Query.Tests.Handlers;

public class IntegrationQueryHandlerTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);

    private readonly AsyncFakeRepository<Member, long> _members = new();
    private readonly AsyncFakeRepository<Integration, long> _integrations = new();
    private readonly Guid _person = Guid.NewGuid();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private ListIntegrationsQueryHandler Handler() =>
        new(new SellerAccess(_members, new AsyncFakeRepository<FormerMember, long>()), _integrations);

    [UnitFact]
    public async Task GivenAViewer_WhenTheyListIntegrations_ThenTheyGetTheSellersLiveOnesWithActiveKeysOnly()
    {
        // Given
        var seller = Seller.Create("Alpha", "BR", s_now);
        await _members.CreateAsync(Member.Create(seller, _person, "Ada", "ada@example.com", MemberRole.Viewer, s_now),
            Token);
        var first = Integration.Create(seller, "Heimdall", _person, s_now);
        var (revoked, _) = first.IssueKey(_person, s_now);
        var (active, _) = first.IssueKey(_person, s_now);
        first.RevokeKey(revoked, _person, s_now);
        active.LastUsedAt = s_now.AddMinutes(3);
        var second = Integration.Create(seller, "Shop", _person, s_now);
        var deleted = Integration.Create(seller, "Old", _person, s_now);
        deleted.Delete(_person, s_now);
        await _integrations.CreateAsync(first, Token);
        await _integrations.CreateAsync(second, Token);
        await _integrations.CreateAsync(deleted, Token);
        await _integrations.CreateAsync(Integration.Create(Seller.Create("Beta", "BR", s_now), "Other", _person,
            s_now), Token);

        // When
        var result = await Handler().HandleAsync(new ListIntegrationsQuery
        {
            SellerId = seller.PublicId,
            IdentityId = _person
        }, Token);

        // Then
        Assert.Equal([IntegrationMessages.Retrieved], result.Messages);
        var integrations = result.Data!.Integrations;
        Assert.Equal(["Heimdall", "Shop"], integrations.Select(x => x.Name));
        var key = Assert.Single(integrations[0].Keys);
        Assert.Equal((active.PublicId, active.Prefix, s_now, (DateTimeOffset?)s_now.AddMinutes(3)),
            (key.Id, key.Prefix, key.CreatedAt, key.LastUsedAt));
        Assert.Empty(integrations[1].Keys);
    }

    [UnitFact]
    public async Task GivenSomeoneOutsideTheSeller_WhenTheyListIntegrations_ThenTheSellerIsNotFound()
    {
        // When
        var result = await Handler().HandleAsync(new ListIntegrationsQuery
        {
            SellerId = Guid.NewGuid(),
            IdentityId = _person
        }, Token);

        // Then
        Assert.Equal([SellerAccessMessages.NotFound], result.Errors);
    }
}
