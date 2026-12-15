using System.Text.Json.Serialization;
using ArturRios.Mediator.Command;

namespace ArturRios.Moneta.Command.Input;

/// <summary><c>POST /api/v1/customers</c> (UC-40, App API steps 1 and 2; FR-CU-03).</summary>
public class CreateAppCustomerCommand : BaseCommand
{
    /// <summary>Required; unique within the seller, ignoring case (FR-CU-01).</summary>
    public string? Email { get; set; }

    /// <summary>Required, at most 200 characters.</summary>
    public string? Name { get; set; }

    /// <summary>Required: an ISO 3166-1 alpha-2 code.</summary>
    public string? BillingCountry { get; set; }

    /// <summary>Optional: a valid CPF or CNPJ for a customer in Brazil, kept without punctuation.</summary>
    public string? TaxNumber { get; set; }

    /// <summary>Optional: how the app knows the customer, at most 200 characters (FR-CU-02).</summary>
    public string? Reference { get; set; }

    /// <summary>The integration of the request's API key.</summary>
    [JsonIgnore]
    public Guid IntegrationId { get; set; }
}
