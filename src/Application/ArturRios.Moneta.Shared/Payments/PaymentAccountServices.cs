using ArturRios.Moneta.Domain.Entities;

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
