using System.Text.Json.Serialization;
using ArturRios.Mediator.Command;

namespace ArturRios.Moneta.Command.Input;

/// <summary>UC-31 in the customer's session (FR-AU-12).</summary>
public abstract class CustomerMethodCommand : BaseCommand
{
    [JsonIgnore]
    public Guid CustomerId { get; set; }
}

/// <summary>
///     <c>POST /api/customer-area/payment-methods/setups</c>: starts adding a card for a subscription, and loads the
///     card fields (steps 1 and 2).
/// </summary>
public class StartMethodSetupCommand : CustomerMethodCommand
{
    public Guid SubscriptionId { get; set; }
}

/// <summary><c>POST /api/customer-area/payment-methods/setups/{id}/card-entry</c>: the card fields again (AF-01).</summary>
public class PrepareSetupCardEntryCommand : CustomerMethodCommand
{
    [JsonIgnore]
    public Guid SetupId { get; set; }
}

/// <summary><c>POST /api/customer-area/payment-methods</c>: saves the card the fields gave (step 5).</summary>
public class SaveCardCommand : CustomerMethodCommand
{
    public Guid SetupId { get; set; }

    /// <summary>The company's token for the card the customer typed into its fields.</summary>
    public string? EntryToken { get; set; }
}

/// <summary><c>POST /api/customer-area/payment-methods/setups/{id}/refresh</c>: back from the bank's step (AF-09).</summary>
public class RefreshMethodSetupCommand : CustomerMethodCommand
{
    [JsonIgnore]
    public Guid SetupId { get; set; }
}

/// <summary><c>PUT /api/customer-area/subscriptions/{id}/methods</c>: the default and backup methods (step 6).</summary>
public class ChooseSubscriptionMethodsCommand : CustomerMethodCommand
{
    [JsonIgnore]
    public Guid SubscriptionId { get; set; }

    public Guid? DefaultMethodId { get; set; }

    /// <summary>Left out, the subscription has no backup.</summary>
    public Guid? BackupMethodId { get; set; }
}

/// <summary>UC-32: removes the customer's saved method <see cref="MethodId" />.</summary>
public class RemovePaymentMethodCommand : CustomerMethodCommand
{
    [JsonIgnore]
    public Guid MethodId { get; set; }
}
