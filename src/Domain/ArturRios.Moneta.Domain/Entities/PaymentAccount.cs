using System.Text.Json;
using ArturRios.Data.Relational.Core.Entities;
using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Domain.Entities;

/// <summary>
///     A seller's own account at a payment company (System Requirements Document §4.5): its credentials encrypted under
///     the master key (FR-PA-04), what it serves (FR-PA-07), and at most the last four characters of each secret to
///     show (FR-PA-05).
/// </summary>
public class PaymentAccount : Entity<long>
{
    /// <summary>Pix is taken in reais only (§4.5).</summary>
    public const string PixCurrency = "BRL";

    private const int HintLength = 4;

    /// <summary>A secret this short shows nothing: its last four characters would be most of it.</summary>
    private const int ShortestHintedSecret = 9;

    private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web);

    /// <summary>Also the notification address' last segment (FR-PA-06, FR-GW-07).</summary>
    public Guid PublicId { get; init; } = Guid.NewGuid();

    public long SellerId { get; init; }

    public Seller Seller { get; init; } = null!;

    /// <summary>The company, as its gateway package names it (<c>stripe</c>): the notification route's segment.</summary>
    public string Company { get; init; } = string.Empty;

    /// <summary>Every credential field, the webhook secret included, as JSON encrypted under the master key.</summary>
    public string Credentials { get; private set; } = string.Empty;

    /// <summary>The master key version <see cref="Credentials" /> is under.</summary>
    public int KeyVersion { get; private set; }

    /// <summary>Per credential field, what may be shown: a secret's last four characters, a public field in full.</summary>
    public Dictionary<string, string> CredentialHints { get; private set; } = [];

    public List<PaymentMethodKind> Methods { get; private set; } = [];

    /// <summary>ISO 4217 codes, upper case, BRL first.</summary>
    public List<string> Currencies { get; private set; } = [];

    public PaymentAccountState State { get; set; } = PaymentAccountState.Active;

    public DateTimeOffset ConnectedAt { get; init; }

    /// <summary>Each method and currency the account can serve, card first, Pix in reais only.</summary>
    public IReadOnlyList<(PaymentMethodKind Method, string Currency)> Serves =>
    [
        .. Methods.Order().SelectMany(method => Currencies
            .Where(currency => method != PaymentMethodKind.Pix || currency == PixCurrency)
            .Select(currency => (method, currency)))
    ];

    /// <summary>
    ///     Connects an account the company accepted (UC-08), recorded in the seller's change history with what it serves
    ///     and never its credentials (FR-RP-04).
    /// </summary>
    public static PaymentAccount Connect(Seller seller, string company, string protectedCredentials, int keyVersion,
        IReadOnlyDictionary<string, string> hints, IEnumerable<PaymentMethodKind> methods,
        IEnumerable<string> currencies, Guid actor, DateTimeOffset now)
    {
        var account = new PaymentAccount
        {
            Seller = seller,
            Company = company,
            Credentials = protectedCredentials,
            KeyVersion = keyVersion,
            CredentialHints = new Dictionary<string, string>(hints),
            Methods = [.. methods.Distinct().Order()],
            Currencies = [.. currencies.Select(code => code.ToUpperInvariant()).Distinct().Order(StringComparer.Ordinal)],
            ConnectedAt = now
        };

        seller.Changes.Add(new ChangeEntry
        {
            Seller = seller,
            Actor = actor,
            RecordKind = ChangeRecordKind.PaymentAccount,
            RecordId = account.PublicId,
            After = account.HistoryJson(),
            At = now
        });

        return account;
    }

    /// <summary>
    ///     Replaces the credentials with new ones the company accepted (UC-10, FR-PA-10), and what they serve, recorded
    ///     in the change history as replaced, never by value (FR-RP-04).
    /// </summary>
    public void ReplaceCredentials(string protectedCredentials, int keyVersion, IReadOnlyDictionary<string, string> hints,
        IEnumerable<PaymentMethodKind> methods, IEnumerable<string> currencies, Guid actor, DateTimeOffset now)
    {
        var before = HistoryJson();

        Credentials = protectedCredentials;
        KeyVersion = keyVersion;
        CredentialHints = new Dictionary<string, string>(hints);
        Methods = [.. methods.Distinct().Order()];
        Currencies = [.. currencies.Select(code => code.ToUpperInvariant()).Distinct().Order(StringComparer.Ordinal)];

        Seller.Changes.Add(new ChangeEntry
        {
            Seller = Seller,
            Actor = actor,
            RecordKind = ChangeRecordKind.PaymentAccount,
            RecordId = PublicId,
            Before = before,
            After = HistoryJson(credentialsReplaced: true),
            At = now
        });
    }

    /// <summary>
    ///     Removes the account (UC-10, FR-PA-11): it is kept, removed, so the payments made through it keep it
    ///     (FR-PA-13), and recorded in the change history with what it was.
    /// </summary>
    public void Remove(Guid actor, DateTimeOffset now)
    {
        Seller.Changes.Add(new ChangeEntry
        {
            Seller = Seller,
            Actor = actor,
            RecordKind = ChangeRecordKind.PaymentAccount,
            RecordId = PublicId,
            Before = HistoryJson(),
            At = now
        });
        State = PaymentAccountState.Removed;
    }

    /// <summary>
    ///     Stores the same credentials encrypted again, such as under a new master key (IR-08); nothing else changes and
    ///     nothing is recorded, since no member changed anything.
    /// </summary>
    public void StoreCredentials(string protectedCredentials, int keyVersion)
    {
        Credentials = protectedCredentials;
        KeyVersion = keyVersion;
    }

    /// <summary>What a credential's value may show (FR-PA-05): a secret's last four characters, or nothing when it is
    ///     short; a field that is not secret in full.</summary>
    public static string Hint(string value, bool secret) =>
        !secret ? value : value.Length >= ShortestHintedSecret ? value[^HintLength..] : string.Empty;

    /// <summary>The record kept in the change history: what the account is and serves, without its credentials.</summary>
    public string HistoryJson(bool credentialsReplaced = false) => credentialsReplaced
        ? JsonSerializer.Serialize(new
        {
            company = Company,
            state = State.ToString(),
            methods = Methods.Select(method => method.ToString()),
            currencies = Currencies,
            credentials = "replaced"
        }, s_json)
        : JsonSerializer.Serialize(new
        {
            company = Company,
            state = State.ToString(),
            methods = Methods.Select(method => method.ToString()),
            currencies = Currencies
        }, s_json);
}
