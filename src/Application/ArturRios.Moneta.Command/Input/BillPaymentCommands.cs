using System.Text.Json.Serialization;
using ArturRios.Mediator.Command;

namespace ArturRios.Moneta.Command.Input;

/// <summary>UC-30 on the bill's page, which its pay link opens to anyone holding it (FR-SB-17).</summary>
public abstract class BillPageCommand : BaseCommand
{
    [JsonIgnore]
    public Guid BillId { get; set; }
}

/// <summary><c>POST /api/bills/{id}/card-entry</c>: the card fields, from the first account of the seller's order.</summary>
public class PrepareBillCardEntryCommand : BillPageCommand;

/// <summary><c>POST /api/bills/{id}/payments</c>: pays with the card the fields gave.</summary>
public class PayBillCommand : BillPageCommand
{
    /// <summary>The company's token for the card the customer typed into its fields.</summary>
    public string? EntryToken { get; set; }
}

/// <summary><c>POST /api/bills/{id}/refresh</c>: the customer is back from their bank's step.</summary>
public class RefreshBillCommand : BillPageCommand;

/// <summary><c>POST /api/customer-area/bills/{id}/payments</c>: pays with one of the customer's saved cards.</summary>
public class PayCustomerBillCommand : BaseCommand
{
    public Guid MethodId { get; set; }

    [JsonIgnore]
    public Guid BillId { get; set; }

    [JsonIgnore]
    public Guid CustomerId { get; set; }
}
