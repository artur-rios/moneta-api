using System.Text.Json;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Domain.Tests.Entities;

public class ManualPixTests
{
    private const string Cpf = "52998224725";
    private static readonly DateTimeOffset s_now = new(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_owner = Guid.NewGuid();
    private readonly Seller _seller = Seller.Create("Shop", "BR", s_now);

    private ManualPix On() => ManualPix.TurnOnFor(_seller, "529.982.247-25", "Ada Lovelace", "Sao Paulo", s_owner, s_now);

    private static JsonElement ManualPixOf(string json) =>
        JsonDocument.Parse(json).RootElement.GetProperty("manualPix");

    [UnitFact]
    public void GivenASellerWithoutManualPix_WhenItIsTurnedOn_ThenItIsOnNormalizedAndRecorded()
    {
        // When
        var manualPix = ManualPix.TurnOnFor(_seller, " 529.982.247-25 ", "  Ada Lovelace ", " Sao Paulo  ", s_owner, s_now);

        // Then
        Assert.True(manualPix.On);
        Assert.Equal((Cpf, "Ada Lovelace", "Sao Paulo"),
            (manualPix.PixKey, manualPix.ReceiverName, manualPix.ReceiverCity));
        Assert.Same(_seller, manualPix.Seller);
        var entry = Assert.Single(_seller.Changes);
        Assert.Equal((ChangeRecordKind.PaymentAccount, _seller.PublicId, s_owner, s_now),
            (entry.RecordKind, entry.RecordId, entry.Actor, entry.At));
        Assert.Null(entry.Before);
        var after = ManualPixOf(entry.After!);
        Assert.True(after.GetProperty("on").GetBoolean());
        Assert.Equal(Cpf, after.GetProperty("pixKey").GetString());
        Assert.Equal("Ada Lovelace", after.GetProperty("receiverName").GetString());
        Assert.Equal("Sao Paulo", after.GetProperty("receiverCity").GetString());
    }

    [UnitFact]
    public void GivenSomethingThatIsNotAPixKey_WhenManualPixIsTurnedOn_ThenItThrows()
    {
        // When
        void TurnOn() => ManualPix.TurnOnFor(_seller, "not a key", "Ada Lovelace", "Sao Paulo", s_owner, s_now);

        // Then
        Assert.Throws<ArgumentException>(TurnOn);
        Assert.Empty(_seller.Changes);
    }

    [UnitFact]
    public void GivenManualPixOn_WhenItIsTurnedOnWithWhatItHas_ThenNothingChangesOrIsRecorded()
    {
        // Given
        var manualPix = On();

        // When
        var changed = manualPix.TurnOn("52998224725", " Ada Lovelace", "Sao Paulo ", s_owner, s_now.AddDays(1));

        // Then
        Assert.False(changed);
        Assert.Single(_seller.Changes);
    }

    [UnitFact]
    public void GivenManualPixOn_WhenItIsTurnedOnWithAnotherKey_ThenTheKeyChangesAndIsRecordedBeforeAndAfter()
    {
        // Given
        var manualPix = On();

        // When
        var changed = manualPix.TurnOn("Loja@Example.com", "Ada Lovelace", "Campinas", s_owner, s_now.AddDays(1));

        // Then
        Assert.True(changed);
        Assert.True(manualPix.On);
        Assert.Equal(("loja@example.com", "Campinas"), (manualPix.PixKey, manualPix.ReceiverCity));
        var entry = _seller.Changes.Last();
        Assert.Equal(Cpf, ManualPixOf(entry.Before!).GetProperty("pixKey").GetString());
        Assert.Equal("loja@example.com", ManualPixOf(entry.After!).GetProperty("pixKey").GetString());
        Assert.Equal("Campinas", ManualPixOf(entry.After!).GetProperty("receiverCity").GetString());
    }

    [UnitFact]
    public void GivenManualPixOn_WhenItIsTurnedOff_ThenOnlyItsOnStateChangesAndIsRecorded()
    {
        // Given
        var manualPix = On();

        // When
        var changed = manualPix.TurnOff(s_owner, s_now.AddDays(1));

        // Then (AF-03: the key, the name and the city stay; nothing is deleted)
        Assert.True(changed);
        Assert.False(manualPix.On);
        Assert.Equal((Cpf, "Ada Lovelace", "Sao Paulo"),
            (manualPix.PixKey, manualPix.ReceiverName, manualPix.ReceiverCity));
        Assert.Equal(2, _seller.Changes.Count);
        var entry = _seller.Changes.Last();
        Assert.Equal((ChangeRecordKind.PaymentAccount, _seller.PublicId), (entry.RecordKind, entry.RecordId));
        Assert.True(ManualPixOf(entry.Before!).GetProperty("on").GetBoolean());
        Assert.False(ManualPixOf(entry.After!).GetProperty("on").GetBoolean());
        Assert.Equal(Cpf, ManualPixOf(entry.After!).GetProperty("pixKey").GetString());
    }

    [UnitFact]
    public void GivenManualPixOff_WhenItIsTurnedOffAgain_ThenNothingChangesOrIsRecorded()
    {
        // Given
        var manualPix = On();
        manualPix.TurnOff(s_owner, s_now.AddDays(1));

        // When
        var changed = manualPix.TurnOff(s_owner, s_now.AddDays(2));

        // Then
        Assert.False(changed);
        Assert.Equal(2, _seller.Changes.Count);
    }

    [UnitFact]
    public void GivenManualPixOff_WhenItIsTurnedOnWithTheSameKey_ThenItIsOnAgainAndRecorded()
    {
        // Given
        var manualPix = On();
        manualPix.TurnOff(s_owner, s_now.AddDays(1));

        // When
        var changed = manualPix.TurnOn(Cpf, "Ada Lovelace", "Sao Paulo", s_owner, s_now.AddDays(2));

        // Then
        Assert.True(changed);
        Assert.True(manualPix.On);
        Assert.Equal(3, _seller.Changes.Count);
    }
}
