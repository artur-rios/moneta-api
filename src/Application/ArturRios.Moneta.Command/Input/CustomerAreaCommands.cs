using System.Text.Json.Serialization;
using ArturRios.Mediator.Command;

namespace ArturRios.Moneta.Command.Input;

/// <summary><c>POST /api/v1/customers/{id}/session-links</c> (UC-37 step 2, FR-CA-01).</summary>
public class CreateSessionLinkCommand : BaseCommand
{
    /// <summary>An absolute <c>https</c> address of the app the customer area links back to (FR-CA-07); optional.</summary>
    public string? ReturnUrl { get; set; }

    /// <summary>The customer's public identifier, from the path.</summary>
    [JsonIgnore]
    public Guid CustomerId { get; set; }

    /// <summary>The integration of the request's API key.</summary>
    [JsonIgnore]
    public Guid IntegrationId { get; set; }
}

/// <summary><c>POST /api/customer-area/{sellerId}/links</c> (UC-38 step 1, FR-CA-02).</summary>
public class RequestSessionLinkCommand : BaseCommand
{
    public string? Email { get; set; }

    /// <summary>The seller whose customer area the customer is signing in to, from the path.</summary>
    [JsonIgnore]
    public Guid SellerId { get; set; }
}

/// <summary><c>POST /api/customer-area/sessions</c> (UC-37 step 4, FR-CA-03).</summary>
public class OpenCustomerSessionCommand : BaseCommand
{
    /// <summary>The session link's token, the last segment of its address.</summary>
    public string? Token { get; set; }
}

/// <summary><c>PUT /api/customer-area/details</c> (UC-39 step 3, FR-CA-06).</summary>
public class UpdateCustomerDetailsCommand : BaseCommand
{
    public string? Name { get; set; }
    public string? BillingCountry { get; set; }
    public string? TaxNumber { get; set; }

    /// <summary>The customer of the request's session (FR-AU-12).</summary>
    [JsonIgnore]
    public Guid CustomerId { get; set; }
}

/// <summary><c>DELETE /api/customer-area/session</c> (UC-39 step 5, FR-CA-08).</summary>
public class EndCustomerSessionCommand : BaseCommand
{
    /// <summary>The request's session.</summary>
    [JsonIgnore]
    public Guid SessionId { get; set; }
}
