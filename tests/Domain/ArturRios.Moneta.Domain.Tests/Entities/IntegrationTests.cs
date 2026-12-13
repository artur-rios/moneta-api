using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Domain.Tests.Entities;

public class IntegrationTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_admin = Guid.NewGuid();
    private readonly Seller _seller = Seller.Create("Shop", "BR", s_now);

    [UnitFact]
    public void GivenAName_WhenAnIntegrationIsCreated_ThenItIsTrimmedWithoutKeysAndRecorded()
    {
        // When
        var integration = Integration.Create(_seller, "  Heimdall  ", s_admin, s_now);

        // Then
        Assert.Equal(("Heimdall", "HEIMDALL"), (integration.Name, integration.NormalizedName));
        Assert.Empty(integration.ApiKeys);
        Assert.Null(integration.DeletedAt);
        var entry = _seller.Changes.Last();
        Assert.Equal((ChangeRecordKind.Integration, integration.PublicId, s_admin),
            (entry.RecordKind, entry.RecordId, entry.Actor));
        Assert.Null(entry.Before);
        Assert.Equal("Heimdall", JsonDocument.Parse(entry.After!).RootElement.GetProperty("name").GetString());
    }

    [UnitFact]
    public void GivenAnIntegration_WhenTwoKeysAreIssued_ThenBothAreActiveAndOnlyTheirHashesAndPrefixesAreKept()
    {
        // Given
        var integration = Integration.Create(_seller, "Heimdall", s_admin, s_now);

        // When
        var (first, firstKey) = integration.IssueKey(s_admin, s_now);
        var (second, secondKey) = integration.IssueKey(s_admin, s_now.AddMinutes(1));

        // Then
        Assert.StartsWith(ApiKey.KeyStart, firstKey);
        Assert.Equal(ApiKey.KeyStart.Length + 43, firstKey.Length);
        Assert.NotEqual(firstKey, secondKey);
        Assert.Equal(firstKey[..ApiKey.PrefixLength], first.Prefix);
        Assert.Equal(SHA256.HashData(Encoding.UTF8.GetBytes(firstKey)), first.Hash);
        Assert.Equal(ApiKey.HashOf(secondKey), second.Hash);
        Assert.Equal((s_now, (DateTimeOffset?)null, (DateTimeOffset?)null),
            (first.CreatedAt, first.LastUsedAt, first.RevokedAt));
        Assert.Equal([first, second], integration.ActiveKeys);
        var after = JsonDocument.Parse(_seller.Changes.Last().After!).RootElement;
        var keys = after.GetProperty("keys").EnumerateArray().ToList();
        Assert.Equal([first.Prefix, second.Prefix], keys.Select(key => key.GetProperty("prefix").GetString()));
        Assert.DoesNotContain(firstKey, _seller.Changes.Last().After!);
    }

    [UnitFact]
    public void GivenAnActiveKey_WhenItIsRevokedTwice_ThenTheSecondChangesNothing()
    {
        // Given
        var integration = Integration.Create(_seller, "Heimdall", s_admin, s_now);
        var (key, _) = integration.IssueKey(s_admin, s_now);
        var changes = _seller.Changes.Count;

        // When
        var first = integration.RevokeKey(key, s_admin, s_now.AddHours(1));
        var second = integration.RevokeKey(key, s_admin, s_now.AddHours(2));

        // Then
        Assert.True(first);
        Assert.False(second);
        Assert.Equal(s_now.AddHours(1), key.RevokedAt);
        Assert.Empty(integration.ActiveKeys);
        Assert.Equal(changes + 1, _seller.Changes.Count);
    }

    [UnitFact]
    public void GivenAnIntegrationWithKeys_WhenItIsDeleted_ThenEveryKeyIsRevokedAndItIsRecorded()
    {
        // Given
        var integration = Integration.Create(_seller, "Heimdall", s_admin, s_now);
        var (first, _) = integration.IssueKey(s_admin, s_now);
        var (second, _) = integration.IssueKey(s_admin, s_now);
        integration.RevokeKey(first, s_admin, s_now.AddMinutes(5));

        // When
        integration.Delete(s_admin, s_now.AddHours(1));

        // Then
        Assert.Equal(s_now.AddHours(1), integration.DeletedAt);
        Assert.Equal(s_now.AddMinutes(5), first.RevokedAt);
        Assert.Equal(s_now.AddHours(1), second.RevokedAt);
        Assert.Empty(integration.ActiveKeys);
        var entry = _seller.Changes.Last();
        Assert.Equal(1, JsonDocument.Parse(entry.Before!).RootElement.GetProperty("keys").GetArrayLength());
        Assert.NotEqual(JsonValueKind.Null,
            JsonDocument.Parse(entry.After!).RootElement.GetProperty("deletedAt").ValueKind);
    }
}
