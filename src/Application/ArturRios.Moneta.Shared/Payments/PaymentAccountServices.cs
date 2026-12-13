using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Shared.Payments;

/// <summary>How connecting an account ended.</summary>
public enum PaymentAccountConnection
{
    Connected,

    /// <summary>Another request connected an account at the same company first (FR-PA-02); nothing was saved.</summary>
    CompanyTaken
}

/// <summary>
///     Connects a payment account as one write, under a lock on the seller: the check that the seller has no active
///     account at the company (FR-PA-02), and the account's place at the end of every order it serves (FR-PA-08), read
///     and written by one request at a time.
/// </summary>
public interface IPaymentAccountConnections
{
    /// <summary>Saves <paramref name="account" /> and its change-history entry, last in every order it serves.</summary>
    Task<PaymentAccountConnection> ConnectAsync(PaymentAccount account, CancellationToken cancellationToken);

    /// <summary>
    ///     Applies <paramref name="change" /> to the seller's active account <paramref name="accountId" />, under the
    ///     seller's lock, and saves it with its orders following (UC-10): out of every order once removed, otherwise out
    ///     of those it no longer serves and last in those it newly serves. False, with nothing saved, when there is no
    ///     such active account, such as one removed meanwhile.
    /// </summary>
    Task<bool> ChangeAsync(Seller seller, Guid accountId, Action<PaymentAccount> change,
        CancellationToken cancellationToken);
}

/// <summary>Whether credentials are a sandbox's or live ones, where the company's credentials show which (UC-08 AF-06).</summary>
public enum PaymentCredentialMode
{
    /// <summary>The credentials do not say.</summary>
    Unknown,
    Sandbox,
    Live
}

/// <summary>
///     Reads which mode a company's credentials are in, and whether this environment takes them: production takes live
///     credentials only, every other environment sandbox ones only (Operations &amp; Infrastructure Document §6).
/// </summary>
public interface IPaymentCredentialModes
{
    /// <summary>Whether this deployment is production.</summary>
    bool Production { get; }

    PaymentCredentialMode ModeOf(string company, IReadOnlyDictionary<string, string> credentials);
}

/// <summary>The API's public addresses a seller registers at a company.</summary>
public interface IPaymentNotificationAddresses
{
    /// <summary><c>/webhooks/{company}/{paymentAccountPublicId}</c> under the API's public address (FR-PA-06).</summary>
    Uri For(PaymentAccount account);
}

/// <summary>An order an Owner sets (UC-09): its accounts, first to last.</summary>
public sealed record PaymentOrderChange(PaymentMethodKind Method, string Currency, IReadOnlyList<Guid> Accounts);

/// <summary>How saving the payment orders ended.</summary>
public enum PaymentOrderReplacement
{
    Saved,

    /// <summary>An account was connected or removed meanwhile, so an order no longer lists exactly those serving it.</summary>
    Stale
}

/// <summary>Saves a seller's payment orders (UC-09 step 3, FR-PA-09).</summary>
public interface IPaymentOrders
{
    /// <summary>
    ///     Replaces each of <paramref name="orders" /> that changed, recording each in the change history, unless the
    ///     accounts that serve one are no longer those it lists (<see cref="PaymentOrderReplacement.Stale" />, and nothing
    ///     is saved).
    /// </summary>
    Task<PaymentOrderReplacement> ReplaceAsync(Seller seller, IReadOnlyList<PaymentOrderChange> orders, Guid actor,
        DateTimeOffset now, CancellationToken cancellationToken);
}
