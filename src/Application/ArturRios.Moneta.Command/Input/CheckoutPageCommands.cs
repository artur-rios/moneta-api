using System.Text.Json.Serialization;
using ArturRios.Mediator.Command;
using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Command.Input;

/// <summary>A command of the checkout page, on the checkout its address names (FR-AU-13).</summary>
public abstract class CheckoutPageCommand : BaseCommand
{
    /// <summary>From the route.</summary>
    [JsonIgnore]
    public Guid CheckoutId { get; set; }
}

/// <summary><c>PUT /api/checkouts/{id}/customer</c> (UC-20 steps 2 and 3, FR-CK-07, FR-CK-08).</summary>
public class SetCheckoutCustomerCommand : CheckoutPageCommand
{
    public string? Email { get; set; }

    public string? Name { get; set; }

    /// <summary>ISO 3166-1 alpha-2, in any case.</summary>
    public string? BillingCountry { get; set; }

    /// <summary>A CPF or CNPJ, with or without punctuation; taken for Brazil only.</summary>
    public string? TaxNumber { get; set; }
}

/// <summary><c>POST /api/checkouts/{id}/email-code</c>: the code sent to a customer's email (FR-CK-37, AF-18).</summary>
public class ConfirmCheckoutEmailCommand : CheckoutPageCommand
{
    public string? Code { get; set; }
}

/// <summary><c>PUT /api/checkouts/{id}/coupon</c> (UC-20 step 4, FR-CP-08).</summary>
public class ApplyCheckoutCouponCommand : CheckoutPageCommand
{
    public string? Code { get; set; }
}

/// <summary><c>DELETE /api/checkouts/{id}/coupon</c>.</summary>
public class RemoveCheckoutCouponCommand : CheckoutPageCommand;

/// <summary><c>POST /api/checkouts/{id}/card-entry</c> (UC-20 step 5, FR-CK-11).</summary>
public class PrepareCardEntryCommand : CheckoutPageCommand;

/// <summary>
///     <c>POST /api/checkouts/{id}/payments</c>: by card (UC-20 steps 6 to 13), or by manual Pix (UC-24 step 3).
/// </summary>
public class PayCheckoutCommand : CheckoutPageCommand
{
    /// <summary>
    ///     How the customer pays: <c>Card</c>, which is also what leaving it out means, or <c>ManualPix</c>, when the
    ///     page shows <c>manualPixOffered</c>. The other methods are not taken yet.
    /// </summary>
    public PaymentKind? Method { get; set; }

    /// <summary>What the company's card fields gave; none for a free one-off product, or for manual Pix.</summary>
    public string? EntryToken { get; set; }
}

/// <summary><c>POST /api/checkouts/{id}/refresh</c>: the customer is back from their bank's step (UC-20 step 8).</summary>
public class RefreshCheckoutCommand : CheckoutPageCommand;
