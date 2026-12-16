using System.Text.Json;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Domain.Tests.Entities;

public class WebhookEndpointTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_admin = Guid.NewGuid();
    private readonly Seller _seller = Seller.Create("Shop", "BR", s_now);

    private Integration NewIntegration() => Integration.Create(_seller, "Heimdall", s_admin, s_now);

    private JsonElement LastAfter() => JsonDocument.Parse(_seller.Changes.Last().After!).RootElement;

    [UnitFact]
    public void GivenNewSecrets_WhenTheyAreGenerated_ThenEachFollowsStandardWebhooksAndDiffers()
    {
        // When
        var first = WebhookEndpoint.NewSecret();
        var second = WebhookEndpoint.NewSecret();

        // Then
        Assert.StartsWith(WebhookEndpoint.SecretStart, first);
        Assert.Equal(32, Convert.FromBase64String(first[WebhookEndpoint.SecretStart.Length..]).Length);
        Assert.NotEqual(first, second);
    }

    [UnitTheory]
    [InlineData("https://app.example.com/moneta", true)]
    [InlineData("https://app.example.com:8443/hooks?x=1", true)]
    [InlineData("http://app.example.com/moneta", false)]
    [InlineData("ftp://app.example.com/moneta", false)]
    [InlineData("app.example.com/moneta", false)]
    [InlineData("https://", false)]
    [InlineData("", false)]
    public void GivenAnAddress_WhenItIsChecked_ThenOnlyAnAbsoluteHttpsAddressIsValid(string url, bool valid) =>
        Assert.Equal(valid, WebhookEndpoint.IsValidUrl(url));

    [UnitFact]
    public void GivenAnIntegrationWithoutEndpoint_WhenItIsSet_ThenItKeepsTheAddressAndStoredSecretAndRecordsNoSecret()
    {
        // Given
        var integration = NewIntegration();

        // When
        integration.SetEndpoint(" https://app.example.com/moneta ", "stored-secret", 3, s_admin, s_now);

        // Then
        var endpoint = integration.Endpoint!;
        Assert.Equal(("https://app.example.com/moneta", "stored-secret", 3, s_now),
            (endpoint.Url, endpoint.Secret, endpoint.KeyVersion, endpoint.SecretSetAt));
        Assert.Equal("https://app.example.com/moneta", LastAfter().GetProperty("webhookUrl").GetString());
        Assert.DoesNotContain("stored-secret", _seller.Changes.Last().After!);
    }

    [UnitFact]
    public void GivenAnEndpoint_WhenItsAddressChanges_ThenTheSecretStaysTheSame()
    {
        // Given
        var integration = NewIntegration();
        integration.SetEndpoint("https://old.example.com", "stored-secret", 3, s_admin, s_now);

        // When
        integration.ChangeEndpointUrl("https://new.example.com", s_admin, s_now.AddMinutes(1));

        // Then
        Assert.Equal(("https://new.example.com", "stored-secret", s_now),
            (integration.Endpoint!.Url, integration.Endpoint.Secret, integration.Endpoint.SecretSetAt));
        Assert.Equal("https://new.example.com", LastAfter().GetProperty("webhookUrl").GetString());
    }

    [UnitFact]
    public void GivenAnEndpoint_WhenItsSecretIsReplaced_ThenTheNewOneIsStoredAndTheChangeRecorded()
    {
        // Given
        var integration = NewIntegration();
        integration.SetEndpoint("https://app.example.com", "old-secret", 3, s_admin, s_now);
        var changes = _seller.Changes.Count;

        // When
        integration.ReplaceEndpointSecret("new-secret", 4, s_admin, s_now.AddDays(1));

        // Then
        Assert.Equal(("new-secret", 4, s_now.AddDays(1)),
            (integration.Endpoint!.Secret, integration.Endpoint.KeyVersion, integration.Endpoint.SecretSetAt));
        Assert.Equal(changes + 1, _seller.Changes.Count);
        Assert.DoesNotContain("new-secret", _seller.Changes.Last().After!);
    }

    [UnitFact]
    public void GivenAnEndpoint_WhenItIsRemovedTwice_ThenTheSecondChangesNothing()
    {
        // Given
        var integration = NewIntegration();
        integration.SetEndpoint("https://app.example.com", "stored-secret", 3, s_admin, s_now);

        // When
        var first = integration.RemoveEndpoint(s_admin, s_now);
        var changes = _seller.Changes.Count;
        var second = integration.RemoveEndpoint(s_admin, s_now);

        // Then
        Assert.Equal((true, false), (first, second));
        Assert.Null(integration.Endpoint);
        Assert.Equal(changes, _seller.Changes.Count);
        Assert.Equal(JsonValueKind.Null, LastAfter().GetProperty("webhookUrl").ValueKind);
    }

    [UnitFact]
    public void GivenAnIntegrationWithAnEndpoint_WhenItIsDeleted_ThenTheEndpointGoesWithIt()
    {
        // Given
        var integration = NewIntegration();
        integration.SetEndpoint("https://app.example.com", "stored-secret", 3, s_admin, s_now);

        // When
        integration.Delete(s_admin, s_now);

        // Then
        Assert.Null(integration.Endpoint);
    }

    [UnitFact]
    public void GivenAStoredSecret_WhenItIsStoredAgainUnderANewKey_ThenOnlyTheKeyVersionAndValueChange()
    {
        // Given
        var integration = NewIntegration();
        integration.SetEndpoint("https://app.example.com", "under-key-3", 3, s_admin, s_now);

        // When
        integration.Endpoint!.StoreSecret("under-key-4", 4);

        // Then
        Assert.Equal(("under-key-4", 4, s_now),
            (integration.Endpoint.Secret, integration.Endpoint.KeyVersion, integration.Endpoint.SecretSetAt));
    }
}
