using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ArturRios.Data.Relational.Core.Entities;
using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Domain.Entities;

/// <summary>What an app opens a checkout with (FR-CK-01), already checked against the seller's catalogue.</summary>
public sealed record CheckoutTerms(
    Price Price,
    int Quantity,
    Coupon? Coupon,
    Customer? Customer,
    string? Email,
    string? Reference,
    IReadOnlyDictionary<string, string> Metadata,
    string SuccessUrl,
    string CancelUrl,
    DateTimeOffset ExpiresAt);

/// <summary>
///     A checkout an app opens for one price (System Requirements Document §4.9), paid on its page by anyone holding its
///     public identifier (FR-AU-13). Its currency and total are set once the customer's billing country is known
///     (FR-CK-08).
/// </summary>
public class Checkout : VersionedEntity<long>
{
    public const int UrlMaxLength = 2000;
    public const int MetadataMaxEntries = 20;
    public const int MetadataKeyMaxLength = 40;
    public const int MetadataValueMaxLength = 500;

    /// <summary>The tries a code sent to the checkout's email allows (FR-CK-37).</summary>
    public const int EmailCodeTries = 5;

    /// <summary>How long a code sent to the checkout's email works (FR-CK-37).</summary>
    public static readonly TimeSpan EmailCodeLifetime = TimeSpan.FromMinutes(15);

    /// <summary>The longest a checkout stays open (FR-CK-01).</summary>
    public static readonly TimeSpan MaxLifetime = TimeSpan.FromHours(24);

    private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web);

    public Guid PublicId { get; init; } = Guid.NewGuid();

    public long SellerId { get; init; }

    public Seller Seller { get; init; } = null!;

    public long IntegrationId { get; init; }

    public Integration Integration { get; init; } = null!;

    public long PriceId { get; init; }

    public Price Price { get; init; } = null!;

    public int Quantity { get; init; }

    public long? CouponId { get; private set; }

    public Coupon? Coupon { get; private set; }

    public long? CustomerId { get; private set; }

    public Customer? Customer { get; private set; }

    /// <summary>The email the app gave (its customer's, for a customer it named) or the customer typed.</summary>
    public string? Email { get; private set; }

    /// <summary>The app named a customer or gave an email, so the page cannot change it (FR-CK-36).</summary>
    public bool EmailFixed { get; private set; }

    /// <summary>The SHA-256 of the code last sent to a customer's email typed on the page (FR-CK-37).</summary>
    public byte[]? EmailCodeHash { get; private set; }

    public DateTimeOffset? EmailCodeExpiresAt { get; private set; }

    public int EmailCodeTriesLeft { get; private set; }

    /// <summary>When the page sent back the right code: a payment may then join the customer with that email.</summary>
    public DateTimeOffset? EmailConfirmedAt { get; private set; }

    /// <summary>A code was sent and is waiting to be typed (it may have expired: the page is told when it is tried).</summary>
    public bool EmailCodeSent => EmailCodeHash is not null && EmailConfirmedAt is null;

    /// <summary>The app's reference for the customer (FR-CU-02).</summary>
    public string? Reference { get; private set; }

    /// <summary>The app's metadata as a JSON object, stored unread (FR-CK-34).</summary>
    public string Metadata { get; init; } = "{}";

    public string? Currency { get; private set; }

    public CheckoutState State { get; private set; }

    public string SuccessUrl { get; init; } = string.Empty;

    public string CancelUrl { get; init; } = string.Empty;

    public DateTimeOffset ExpiresAt { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>The name the customer typed on the page (FR-CK-07).</summary>
    public string? CustomerName { get; private set; }

    /// <summary>The billing country the customer chose; it sets the currency (FR-CK-08).</summary>
    public string? BillingCountry { get; private set; }

    /// <summary>The CPF or CNPJ, digits only, when the customer gave one.</summary>
    public string? TaxNumber { get; private set; }

    /// <summary>What the customer pays, set with the currency (FR-CK-06).</summary>
    public long? Total { get; private set; }

    /// <summary>The account of the current or last payment attempt (FR-CK-10).</summary>
    public long? PaymentAccountId { get; private set; }

    public PaymentAccount? PaymentAccount { get; private set; }

    /// <summary>The current attempt's idempotency key, sent to the company (FR-GW-06).</summary>
    public Guid? AttemptKey { get; private set; }

    /// <summary>A card confirmation waiting for the customer's step (FR-GW-17).</summary>
    public string? ConfirmationId { get; private set; }

    /// <summary>
    ///     The card accounts that failed this checkout without acting (FR-CK-10, AF-06): its next attempt goes to the next
    ///     account of the order.
    /// </summary>
    public List<long> FailedAccountIds { get; private set; } = [];

    /// <summary>Why the last attempt failed: the company's or the issuer's code.</summary>
    public string? FailureCode { get; private set; }

    public long? SubscriptionId { get; private set; }

    public Subscription? Subscription { get; private set; }

    public long? BillId { get; private set; }

    public Bill? Bill { get; private set; }

    public CheckoutTotals? Totals => Currency is null ? null : CheckoutTotals.For(Price, Quantity, Coupon, Currency);

    /// <summary>A return address (FR-CK-01): absolute, <c>https</c>, with a host, at most 2000 characters.</summary>
    public static bool IsValidReturnUrl(string? url) =>
        url is not null
        && url.Length <= UrlMaxLength
        && Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && !string.IsNullOrEmpty(uri.Host);

    /// <summary>FR-CK-08: BRL for a billing country of Brazil, USD for any other.</summary>
    public static string CurrencyFor(string country) => country == "BR" ? "BRL" : "USD";

    /// <summary>The state the customer sees: an Open or Failed checkout past its expiry is Expired (FR-CK-28).</summary>
    public CheckoutState StateAt(DateTimeOffset now) =>
        State is CheckoutState.Open or CheckoutState.Failed && now >= ExpiresAt ? CheckoutState.Expired : State;

    /// <summary>Only an Open or Failed checkout not past its expiry takes a payment (FR-CK-21).</summary>
    public bool CanPay(DateTimeOffset now) => StateAt(now) is CheckoutState.Open or CheckoutState.Failed;

    /// <summary>
    ///     UC-20 steps 2 and 3: the customer's details, which set the currency and the total. A fixed-amount coupon in
    ///     another currency no longer applies and is dropped (FR-CP-04).
    /// </summary>
    /// <returns><see langword="false" />, changing nothing, when the price has no amount in that currency (AF-03).</returns>
    /// <summary>
    ///     UC-41 step 3 (FR-CU-06): the copies of the customer's email, name, tax number and the app's reference for them
    ///     are erased with the customer's.
    /// </summary>
    public void EraseCustomer()
    {
        Email = null;
        ForgetEmailCode();
        CustomerName = null;
        TaxNumber = null;
        Reference = null;
    }

    public bool SetCustomerDetails(string email, string name, string country, string? taxNumber)
    {
        var currency = CurrencyFor(country);

        if (CheckoutTotals.For(Price, Quantity, null, currency) is null)
        {
            return false;
        }

        if (!EmailFixed)
        {
            var typed = email.Trim();

            // AF-19: a new email clears what was proven of the old one.
            if (!SameEmail(Email, typed))
            {
                ForgetEmailCode();
                EmailConfirmedAt = null;
            }

            Email = typed;
        }

        CustomerName = name.Trim();
        BillingCountry = country;
        TaxNumber = string.IsNullOrWhiteSpace(taxNumber) ? null : TaxNumbers.Normalize(taxNumber, country);
        Currency = currency;

        if (Coupon is { AmountOff: not null } fixedCoupon && fixedCoupon.Currency != currency)
        {
            Coupon = null;
        }

        Total = Totals!.Total;
        AttemptKey = null;

        return true;
    }

    /// <summary>FR-CK-36: whether the page may give <paramref name="email" />: any, unless the app fixed the email.</summary>
    public bool KeepsEmail(string email) => !EmailFixed || SameEmail(Email, email.Trim());

    /// <summary>
    ///     FR-CK-37: a new six-digit code for the email, valid for <see cref="EmailCodeLifetime" /> and
    ///     <see cref="EmailCodeTries" /> tries; any earlier code stops working.
    /// </summary>
    /// <returns>The code, to be emailed; only its digest is kept.</returns>
    public string IssueEmailCode(DateTimeOffset now)
    {
        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
        EmailCodeHash = HashOf(code);
        EmailCodeExpiresAt = now + EmailCodeLifetime;
        EmailCodeTriesLeft = EmailCodeTries;

        return code;
    }

    /// <summary>FR-CK-37, UC-20 AF-18: the code the page sent back, compared in constant time.</summary>
    public EmailCodeChecks ConfirmEmail(string code, DateTimeOffset now)
    {
        if (EmailCodeHash is null || EmailCodeTriesLeft <= 0 || now >= EmailCodeExpiresAt)
        {
            ForgetEmailCode();

            return EmailCodeChecks.Spent;
        }

        if (CryptographicOperations.FixedTimeEquals(EmailCodeHash, HashOf(code.Trim())))
        {
            ForgetEmailCode();
            EmailConfirmedAt = now;

            return EmailCodeChecks.Confirmed;
        }

        EmailCodeTriesLeft--;

        return EmailCodeChecks.Wrong;
    }

    private byte[] HashOf(string code) => SHA256.HashData(Encoding.UTF8.GetBytes($"{PublicId:N}:{code}"));

    private void ForgetEmailCode()
    {
        EmailCodeHash = null;
        EmailCodeExpiresAt = null;
        EmailCodeTriesLeft = 0;
    }

    private static bool SameEmail(string? stored, string given) =>
        stored is not null && string.Equals(stored, given, StringComparison.OrdinalIgnoreCase);

    /// <summary>UC-20 step 4: a coupon the customer typed (FR-CP-08).</summary>
    public void ApplyCoupon(Coupon coupon)
    {
        Coupon = coupon;
        Total = Totals?.Total;
        AttemptKey = null;
    }

    public void RemoveCoupon()
    {
        Coupon = null;
        Total = Totals?.Total;
        AttemptKey = null;
    }

    /// <summary>A payment attempt starts at <paramref name="account" /> under <paramref name="key" /> (FR-CK-10).</summary>
    public void StartAttempt(PaymentAccount account, Guid key)
    {
        PaymentAccount = account;
        AttemptKey = key;
        ConfirmationId = null;
    }

    /// <summary>The bill the attempt pays (§4.9 BillId: set when a payment starts).</summary>
    public void Bills(Bill bill) => Bill = bill;

    /// <summary>The company asks for the customer's own step, such as 3-D Secure (FR-CK-12, FR-GW-17).</summary>
    public void AwaitCustomer(string confirmationId) => Confirming(confirmationId);

    /// <summary>
    ///     The confirmation is not settled yet, waiting for the customer or the company: it is read back, or settled by
    ///     the company's notification (FR-GW-17).
    /// </summary>
    public void Confirming(string confirmationId)
    {
        State = CheckoutState.Processing;
        ConfirmationId = confirmationId;
    }

    /// <summary>
    ///     UC-24 step 3: the customer was shown the seller's BR Code and pays from their bank's app; a member confirms
    ///     the payment by hand. The checkout waits as it does on any bank step (FR-CK-21), so it expires and is canceled
    ///     as one does (UC-25), at no account, under the payment's <paramref name="key" /> and the code's
    ///     <paramref name="reference" />.
    /// </summary>
    public void AwaitManualPix(Guid key, string reference)
    {
        PaymentAccount = null;
        PaymentAccountId = null;
        AttemptKey = key;
        Confirming(reference);
    }

    /// <summary>Whether the checkout waits for a manual Pix payment to be confirmed or rejected (FR-CK-20).</summary>
    public bool AwaitsManualPix => State == CheckoutState.Processing && ConfirmationId is not null &&
                                   PaymentAccount is null && PaymentAccountId is null;

    /// <summary>FR-CK-25: a plan's trial, which a customer has once per product.</summary>
    public bool TrialAvailableTo(Customer? customer) =>
        Price.Product.Kind == ProductKind.Plan && Price.TrialDays > 0 && customer?.HadTrialOf(Price.Product.Id) != true;

    /// <summary>
    ///     Whether paying takes money now: there is a total, and no trial <paramref name="customer" /> can still have.
    ///     Only then is there an amount for a manual Pix payment to carry (FR-CK-19).
    /// </summary>
    public bool ChargesNow(Customer? customer) => Total > 0 && !TrialAvailableTo(customer);

    /// <summary>Whether <paramref name="account" /> already failed this checkout (FR-CK-10).</summary>
    public bool FailedAt(PaymentAccount account) => FailedAccountIds.Contains(account.Id);

    /// <summary>
    ///     AF-06: <paramref name="account" /> failed without acting; the checkout's next attempt goes to the next account
    ///     of the order.
    /// </summary>
    public void AccountFailed(PaymentAccount account)
    {
        if (!FailedAt(account))
        {
            FailedAccountIds = [.. FailedAccountIds, account.Id];
        }
    }

    /// <summary>A payment is pending at the company (FR-CK-21).</summary>
    public void Process() => State = CheckoutState.Processing;

    /// <summary>The attempt failed; the customer may try again until the checkout expires (FR-CK-21).</summary>
    public void Fail(string? code)
    {
        State = CheckoutState.Failed;
        FailureCode = code;
        ConfirmationId = null;
        AttemptKey = null;
    }

    /// <summary>
    ///     The company did not act on the attempt: the checkout takes a payment again, after the card fields are loaded
    ///     anew under a new key.
    /// </summary>
    public void Release()
    {
        State = FailureCode is null ? CheckoutState.Open : CheckoutState.Failed;
        ConfirmationId = null;
        AttemptKey = null;
    }

    /// <summary>
    ///     UC-25: Open or Failed, or a payment waiting on the customer's bank step or the company's confirmation. A
    ///     payment whose outcome the company left unknown is settled first (UC-20 AF-16), and the checkout ends after.
    /// </summary>
    private bool Unpaid => State is CheckoutState.Open or CheckoutState.Failed ||
                           (State == CheckoutState.Processing && ConfirmationId is not null);

    /// <summary>FR-CK-28: an unpaid checkout whose expiry has passed.</summary>
    public bool DueToExpire(DateTimeOffset now) => Unpaid && now >= ExpiresAt;

    /// <summary>FR-CK-29, UC-25 AF-03: only an unpaid checkout before its expiry is canceled.</summary>
    public bool CanCancel(DateTimeOffset now) => Unpaid && now < ExpiresAt;

    /// <summary>UC-25 expiry, step 2.</summary>
    public void Expire() => End(CheckoutState.Expired);

    /// <summary>UC-25 cancellation, step 3.</summary>
    public void Cancel() => End(CheckoutState.Canceled);

    /// <summary>
    ///     The checkout takes no payment again and its open bill is void; a payment the company confirms afterwards is
    ///     refunded (FR-CK-30), found by the bill it keeps.
    /// </summary>
    private void End(CheckoutState state)
    {
        State = state;
        ConfirmationId = null;
        AttemptKey = null;

        if (Bill is { State: BillState.Open } open)
        {
            open.Void();
        }
    }

    /// <summary>UC-20 step 10.</summary>
    public void Paid(Subscription? subscription, Bill? bill)
    {
        State = CheckoutState.Paid;
        ConfirmationId = null;
        AttemptKey = null;
        FailureCode = null;
        Subscription = subscription;
        Bill = bill ?? Bill;
    }

    public void Resolve(Customer customer) => Customer = customer;

    public IReadOnlyDictionary<string, string> MetadataEntries =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(Metadata, s_json) ?? [];

    /// <summary>UC-19 step 7: the checkout, Open; the price is used from now on, so it no longer changes (FR-CT-07).</summary>
    public static Checkout Open(Integration integration, CheckoutTerms terms, DateTimeOffset now)
    {
        terms.Price.MarkUsed(now);

        return new Checkout
        {
            Seller = integration.Seller,
            Integration = integration,
            Price = terms.Price,
            Quantity = terms.Quantity,
            Coupon = terms.Coupon,
            Customer = terms.Customer,
            Email = terms.Customer?.Email ?? terms.Email,
            EmailFixed = terms.Customer is not null || terms.Email is not null,
            Reference = terms.Reference,
            Metadata = JsonSerializer.Serialize(terms.Metadata, s_json),
            State = CheckoutState.Open,
            SuccessUrl = terms.SuccessUrl,
            CancelUrl = terms.CancelUrl,
            ExpiresAt = terms.ExpiresAt,
            CreatedAt = now
        };
    }
}
