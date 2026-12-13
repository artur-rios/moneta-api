using ArturRios.Mediator.Command;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Payments;

namespace ArturRios.Moneta.Command.Output;

/// <summary>A payment account as connected or changed: never more of a secret than its last four characters.</summary>
public class PaymentAccountCommandOutput : CommandOutput
{
    public Guid Id { get; init; }
    public string Company { get; init; } = string.Empty;
    public PaymentAccountState State { get; init; }
    public IReadOnlyList<PaymentMethodKind> Methods { get; init; } = [];
    public IReadOnlyList<string> Currencies { get; init; } = [];
    public IReadOnlyList<PaymentCredentialHint> Credentials { get; init; } = [];

    /// <summary>To register at the company (FR-PA-06).</summary>
    public Uri NotificationAddress { get; init; } = null!;

    public DateTimeOffset ConnectedAt { get; init; }

    public static PaymentAccountCommandOutput From(PaymentAccountView view) => new()
    {
        Id = view.Id,
        Company = view.Company,
        State = view.State,
        Methods = view.Methods,
        Currencies = view.Currencies,
        Credentials = view.Credentials,
        NotificationAddress = view.NotificationAddress,
        ConnectedAt = view.ConnectedAt
    };
}
