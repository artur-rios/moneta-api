using System.Text.Json.Serialization;
using ArturRios.Mediator.Command;

namespace ArturRios.Moneta.Command.Input;

/// <summary><c>POST /api/sellers/{sellerId}/products</c> (UC-16 step 2).</summary>
public class CreateProductCommand : BaseCommand
{
    public string? Name { get; set; }

    public string? Description { get; set; }

    /// <summary><c>Plan</c> or <c>OneOff</c>, for good.</summary>
    public string? Kind { get; set; }

    [JsonIgnore]
    public Guid SellerId { get; set; }

    [JsonIgnore]
    public Guid ActingIdentityId { get; set; }
}

/// <summary><c>PUT /api/sellers/{sellerId}/products/{id}</c> (UC-16 step 3): the name and description.</summary>
public class UpdateProductCommand : BaseCommand
{
    public string? Name { get; set; }

    public string? Description { get; set; }

    /// <summary>Optional; refused when it differs from the product's (FR-CT-02).</summary>
    public string? Kind { get; set; }

    [JsonIgnore]
    public Guid SellerId { get; set; }

    [JsonIgnore]
    public Guid ProductId { get; set; }

    [JsonIgnore]
    public Guid ActingIdentityId { get; set; }
}

/// <summary><c>POST /api/sellers/{sellerId}/products/{id}/archive</c> (UC-16 step 4).</summary>
public class ArchiveProductCommand : BaseCommand
{
    [JsonIgnore]
    public Guid SellerId { get; set; }

    [JsonIgnore]
    public Guid ProductId { get; set; }

    [JsonIgnore]
    public Guid ActingIdentityId { get; set; }
}
