using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Shared.Payments;

/// <summary>One credential as it may be shown: a secret's last four characters at most (FR-PA-05).</summary>
public sealed record PaymentCredentialHint(string Name, string Label, bool Secret, string Shown);

/// <summary>
///     A payment account as every caller may read it, which the command and query outputs carry (FR-PA-05, FR-PA-06): what it is and serves, its notification
///     address, and its credentials' hints, never more.
/// </summary>
public sealed record PaymentAccountView(
    Guid Id,
    string Company,
    PaymentAccountState State,
    IReadOnlyList<PaymentMethodKind> Methods,
    IReadOnlyList<string> Currencies,
    IReadOnlyList<PaymentCredentialHint> Credentials,
    Uri NotificationAddress,
    DateTimeOffset ConnectedAt)
{
    /// <summary>
    ///     The account, its hints labelled from <paramref name="catalog" /> when its company is still registered, in the
    ///     company's order of fields.
    /// </summary>
    public static PaymentAccountView From(PaymentAccount account, IPaymentGatewayCatalog catalog,
        IPaymentNotificationAddresses addresses)
    {
        var fields = catalog.Find(account.Company)?.CredentialFields ?? [];
        var known = fields.Where(field => account.CredentialHints.ContainsKey(field.Name))
            .Select(field => new PaymentCredentialHint(field.Name, field.Label, field.IsSecret,
                account.CredentialHints[field.Name]));
        var unknown = account.CredentialHints.Where(hint => fields.All(field => field.Name != hint.Key))
            .OrderBy(hint => hint.Key, StringComparer.Ordinal)
            .Select(hint => new PaymentCredentialHint(hint.Key, hint.Key, true, hint.Value));

        return new PaymentAccountView(account.PublicId, account.Company, account.State, account.Methods,
            account.Currencies, [.. known, .. unknown], addresses.For(account), account.ConnectedAt);
    }
}
