using System.ComponentModel.DataAnnotations;
using ArturRios.Data.Relational.Core.Entities;
using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Domain.Entities;

/// <summary>
///     A business that bills through Moneta (System Requirements Document §4.2). It exists only through an accepted
///     seller invitation (BR-02), and has no plan, fee or charge of its own (FR-PL-09).
/// </summary>
public class Seller : Entity<long>
{
    public const int NameMaxLength = 100;

    public Guid PublicId { get; init; } = Guid.NewGuid();

    /// <summary>The name shown to customers and in emails.</summary>
    [MaxLength(NameMaxLength)]
    public string Name { get; set; } = string.Empty;

    /// <summary>ISO 3166-1 alpha-2, upper case (<see cref="Countries" />).</summary>
    [MaxLength(2)]
    public string Country { get; set; } = string.Empty;

    /// <summary>A CNPJ or CPF when the country is Brazil; required while invoices are on.</summary>
    public string? TaxNumber { get; set; }

    public SellerState State { get; set; } = SellerState.Active;

    /// <summary>How long a subscription stays Suspended, 1 to 90 days (FR-ST-04).</summary>
    public int SuspensionDays { get; set; } = 30;

    /// <summary>How long fiscal records are kept, at least 5 years (FR-ST-06).</summary>
    public int RetentionYears { get; set; } = 5;

    /// <summary>Whether customers may type coupon codes (FR-ST-07).</summary>
    public bool CustomerCouponCodes { get; set; }

    /// <summary>Whether Tabularius is asked for NFS-e (FR-IV-01).</summary>
    public bool InvoicesOn { get; set; }

    /// <summary>The receipt sequence (FR-IV-03).</summary>
    public long NextReceiptNumber { get; set; } = 1;

    public DateTimeOffset CreatedAt { get; init; }

    public List<Member> Members { get; init; } = [];

    /// <summary>A new seller, active, with the name trimmed and the country in upper case (FR-PL-06, FR-PL-09).</summary>
    public static Seller Create(string name, string country, DateTimeOffset now) => new()
    {
        Name = name.Trim(),
        Country = country.Trim().ToUpperInvariant(),
        CreatedAt = now
    };
}
