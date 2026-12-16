using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Shared.Disputes;

/// <summary>
///     UC-35 step 5: a dispute in the seller area, with the payment and customer it concerns and where to answer it at
///     the company (FR-RF-13).
/// </summary>
public sealed record SellerDisputeView(
    Guid Id,
    Guid PaymentId,
    Guid BillId,
    string? CustomerEmail,
    string? CustomerName,
    long Amount,
    string Currency,
    string? Reason,
    DateTimeOffset? AnswerBy,
    DisputeState State,
    string? CompanyUrl,
    DateTimeOffset OpenedAt,
    DateTimeOffset? ClosedAt);

/// <summary>The seller's disputes, open ones first, then newest; <see cref="More" /> when the list was cut.</summary>
public sealed record SellerDisputes(IReadOnlyList<SellerDisputeView> Disputes, bool More);
