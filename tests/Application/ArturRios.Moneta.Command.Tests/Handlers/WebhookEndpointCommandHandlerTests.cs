using ArturRios.Moneta.Command.Handlers;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Validation;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Secrets;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;
using Microsoft.Extensions.Time.Testing;

namespace ArturRios.Moneta.Command.Tests.Handlers;

public class WebhookEndpointCommandHandlerTests
{
    private const string Address = "https://app.example.com/moneta";
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero));
    private readonly AsyncFakeRepository<Member, long> _members = new();
    private readonly AsyncFakeRepository<Integration, long> _integrations = new();
    private readonly Guid _person = Guid.NewGuid();
    private readonly FakeProtector _protector = new();
    private readonly Seller _seller;

    public WebhookEndpointCommandHandlerTests() =>
        _seller = Seller.Create("Alpha", "BR", _clock.GetUtcNow().AddDays(-30));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private SellerAccess Access() => new(_members, new AsyncFakeRepository<FormerMember, long>());

    private SetWebhookEndpointCommandHandler Setter() =>
        new(Access(), _integrations, new SetWebhookEndpointCommandValidator(), _protector, _clock);

    private ReplaceWebhookSecretCommandHandler Replacer() => new(Access(), _integrations, _protector, _clock);

    private RemoveWebhookEndpointCommandHandler Remover() => new(Access(), _integrations, _clock);

    private async Task MemberAsync(MemberRole role = MemberRole.Admin) =>
        await _members.CreateAsync(Member.Create(_seller, _person, "Ada", "ada@example.com", role,
            _clock.GetUtcNow()), Token);

    private async Task<Integration> IntegrationAsync(Seller? seller = null)
    {
        var integration = Integration.Create(seller ?? _seller, "Heimdall", _person, _clock.GetUtcNow());
        await _integrations.CreateAsync(integration, Token);

        return integration;
    }

    private SetWebhookEndpointCommand Set(Guid integrationId, string? url = Address) => new()
    {
        Url = url,
        SellerId = _seller.PublicId,
        IntegrationId = integrationId,
        ActingIdentityId = _person
    };

    private ReplaceWebhookSecretCommand Replace(Guid integrationId) =>
        new() { SellerId = _seller.PublicId, IntegrationId = integrationId, ActingIdentityId = _person };

    private RemoveWebhookEndpointCommand Remove(Guid integrationId) =>
        new() { SellerId = _seller.PublicId, IntegrationId = integrationId, ActingIdentityId = _person };

    [UnitTheory]
    [InlineData(MemberRole.Owner)]
    [InlineData(MemberRole.Admin)]
    public async Task GivenAnOwnerOrAdmin_WhenTheyFirstSetAnEndpoint_ThenTheSecretIsShownOnceAndStoredEncrypted(
        MemberRole role)
    {
        // Given
        await MemberAsync(role);
        var integration = await IntegrationAsync();

        // When
        var result = await Setter().HandleAsync(Set(integration.PublicId), Token);

        // Then
        Assert.True(result.Success, string.Join(", ", result.Errors));
        Assert.Equal([WebhookEndpointMessages.Set], result.Messages);
        var secret = result.Data!.Secret!;
        Assert.StartsWith(WebhookEndpoint.SecretStart, secret);
        Assert.Equal(Address, result.Data.Endpoint!.Url);
        Assert.Equal(("enc:" + secret, FakeProtector.Version),
            (integration.Endpoint!.Secret, integration.Endpoint.KeyVersion));
    }

    [UnitFact]
    public async Task GivenAnEndpoint_WhenItsAddressIsChanged_ThenTheSecretStaysAndIsNotShown()
    {
        // Given (AF-03)
        await MemberAsync();
        var integration = await IntegrationAsync();
        await Setter().HandleAsync(Set(integration.PublicId), Token);
        var stored = integration.Endpoint!.Secret;

        // When
        var result = await Setter().HandleAsync(Set(integration.PublicId, "https://new.example.com/hooks"), Token);

        // Then
        Assert.True(result.Success, string.Join(", ", result.Errors));
        Assert.Equal([WebhookEndpointMessages.Changed], result.Messages);
        Assert.Null(result.Data!.Secret);
        Assert.Equal(("https://new.example.com/hooks", stored), (integration.Endpoint.Url, integration.Endpoint.Secret));
    }

    [UnitTheory]
    [InlineData("http://app.example.com/moneta")]
    [InlineData("not an address")]
    [InlineData("")]
    [InlineData(null)]
    public async Task GivenAnAddressThatIsNotHttps_WhenItIsSet_ThenItIsRefused(string? url)
    {
        // Given (AF-02)
        await MemberAsync();
        var integration = await IntegrationAsync();

        // When
        var result = await Setter().HandleAsync(Set(integration.PublicId, url), Token);

        // Then
        Assert.Equal([WebhookEndpointMessages.UrlInvalid], result.Errors);
        Assert.Null(integration.Endpoint);
    }

    [UnitFact]
    public async Task GivenAViewer_WhenTheySetAnEndpoint_ThenItIsRefused()
    {
        // Given (AF-01)
        await MemberAsync(MemberRole.Viewer);
        var integration = await IntegrationAsync();

        // When
        var result = await Setter().HandleAsync(Set(integration.PublicId), Token);

        // Then
        Assert.Equal([SellerAccessMessages.RoleForbids], result.Errors);
        Assert.Null(integration.Endpoint);
    }

    [UnitFact]
    public async Task GivenASuspendedSeller_WhenAnAdminSetsAnEndpoint_ThenItIsRefused()
    {
        // Given (AF-06)
        await MemberAsync();
        var integration = await IntegrationAsync();
        _seller.State = SellerState.Suspended;

        // When
        var result = await Setter().HandleAsync(Set(integration.PublicId), Token);

        // Then
        Assert.Equal([SellerAccessMessages.Suspended], result.Errors);
    }

    [UnitFact]
    public async Task GivenAnotherSellersOrADeletedIntegration_WhenAnEndpointIsSet_ThenItIsNotFound()
    {
        // Given (AF-05)
        await MemberAsync();
        var other = await IntegrationAsync(Seller.Create("Beta", "BR", _clock.GetUtcNow()));
        var deleted = await IntegrationAsync();
        deleted.Delete(_person, _clock.GetUtcNow());

        // When
        var foreign = await Setter().HandleAsync(Set(other.PublicId), Token);
        var gone = await Setter().HandleAsync(Set(deleted.PublicId), Token);

        // Then
        Assert.Equal([IntegrationMessages.NotFound], foreign.Errors);
        Assert.Equal([IntegrationMessages.NotFound], gone.Errors);
    }

    [UnitFact]
    public async Task GivenAnEndpoint_WhenItsSecretIsReplaced_ThenANewOneIsShownOnceAndStored()
    {
        // Given
        await MemberAsync();
        var integration = await IntegrationAsync();
        var first = (await Setter().HandleAsync(Set(integration.PublicId), Token)).Data!.Secret!;

        // When
        var result = await Replacer().HandleAsync(Replace(integration.PublicId), Token);

        // Then
        Assert.True(result.Success, string.Join(", ", result.Errors));
        Assert.Equal([WebhookEndpointMessages.SecretReplaced], result.Messages);
        var second = result.Data!.Secret!;
        Assert.NotEqual(first, second);
        Assert.Equal("enc:" + second, integration.Endpoint!.Secret);
    }

    [UnitFact]
    public async Task GivenNoEndpoint_WhenTheSecretIsReplaced_ThenThereIsNoEndpoint()
    {
        // Given
        await MemberAsync();
        var integration = await IntegrationAsync();

        // When
        var result = await Replacer().HandleAsync(Replace(integration.PublicId), Token);

        // Then
        Assert.Equal([WebhookEndpointMessages.NotSet], result.Errors);
    }

    [UnitFact]
    public async Task GivenAnEndpoint_WhenItIsRemovedTwice_ThenItIsGoneAndTheSecondChangesNothing()
    {
        // Given
        await MemberAsync();
        var integration = await IntegrationAsync();
        await Setter().HandleAsync(Set(integration.PublicId), Token);

        // When
        var first = await Remover().HandleAsync(Remove(integration.PublicId), Token);
        var changes = _seller.Changes.Count;
        var second = await Remover().HandleAsync(Remove(integration.PublicId), Token);

        // Then
        Assert.Equal([WebhookEndpointMessages.Removed], first.Messages);
        Assert.Equal([WebhookEndpointMessages.Removed], second.Messages);
        Assert.Null(integration.Endpoint);
        Assert.Equal(changes, _seller.Changes.Count);
    }

    [UnitFact]
    public async Task GivenAViewer_WhenTheyReplaceOrRemove_ThenBothAreRefused()
    {
        // Given (AF-01)
        await MemberAsync(MemberRole.Viewer);
        var integration = await IntegrationAsync();

        // When
        var replaced = await Replacer().HandleAsync(Replace(integration.PublicId), Token);
        var removed = await Remover().HandleAsync(Remove(integration.PublicId), Token);

        // Then
        Assert.Equal([SellerAccessMessages.RoleForbids], replaced.Errors);
        Assert.Equal([SellerAccessMessages.RoleForbids], removed.Errors);
    }

    [UnitFact]
    public async Task GivenAnUnknownIntegration_WhenTheSecretIsReplacedOrTheEndpointRemoved_ThenItIsNotFound()
    {
        // Given (AF-05)
        await MemberAsync();

        // When
        var replaced = await Replacer().HandleAsync(Replace(Guid.NewGuid()), Token);
        var removed = await Remover().HandleAsync(Remove(Guid.NewGuid()), Token);

        // Then
        Assert.Equal([IntegrationMessages.NotFound], replaced.Errors);
        Assert.Equal([IntegrationMessages.NotFound], removed.Errors);
    }

    private sealed class FakeProtector : ISecretProtector
    {
        public const int Version = 7;

        public int CurrentVersion => Version;

        public string Protect(string secret) => "enc:" + secret;

        public string Unprotect(string stored) => stored["enc:".Length..];

        public bool IsCurrent(string stored) => true;
    }
}
