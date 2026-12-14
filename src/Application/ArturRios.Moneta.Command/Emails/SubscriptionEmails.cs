using System.Globalization;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Shared.Email;

namespace ArturRios.Moneta.Command.Emails;

/// <summary>
///     The emails a customer gets about a subscription (FR-SB-08, FR-EM-07, FR-EM-08): in the seller's name
///     (FR-EM-02), in Portuguese (Brazil) for a customer whose billing country is Brazil and in English otherwise
///     (FR-EM-03). Hermes sets the sender; the seller is named in the subject and the signature.
/// </summary>
public static class SubscriptionEmails
{
    private static readonly CultureInfo s_portuguese = CultureInfo.GetCultureInfo("pt-BR");
    private static readonly CultureInfo s_english = CultureInfo.GetCultureInfo("en-US");

    /// <summary>Whether the customer reads Portuguese (Brazil) (FR-EM-03).</summary>
    public static bool InPortuguese(Customer customer) => customer.BillingCountry == "BR";

    /// <summary>An amount in minor units, as the customer's language writes it: <c>R$ 1.234,56</c>, <c>USD 1,234.56</c>.</summary>
    public static string Amount(long minor, string currency, bool portuguese)
    {
        var value = minor / 100m;

        return portuguese
            ? $"{(currency == "BRL" ? "R$" : "US$")} {value.ToString("N2", s_portuguese)}"
            : $"{currency} {value.ToString("N2", s_english)}";
    }

    /// <summary>A date, in UTC: <c>31/01/2027</c> or <c>January 31, 2027</c>.</summary>
    public static string Date(DateTimeOffset when, bool portuguese) => portuguese
        ? when.UtcDateTime.ToString("dd/MM/yyyy", s_portuguese)
        : when.UtcDateTime.ToString("MMMM d, yyyy", s_english);

    /// <summary>FR-SB-08: seven days before a yearly renewal, what it will charge and when.</summary>
    /// <param name="subscription">With its seller, customer and price's product loaded.</param>
    /// <param name="total">What the renewal will charge, in the subscription's currency.</param>
    public static EmailMessage RenewalReminder(Subscription subscription, long total)
    {
        var customer = subscription.Customer;
        var portuguese = InPortuguese(customer);
        var seller = subscription.Seller.Name;
        var plan = subscription.Price.Product.Name;
        var amount = Amount(total, subscription.Currency, portuguese);
        var date = Date(subscription.CurrentPeriodEnd, portuguese);

        return portuguese
            ? new EmailMessage(customer.Email!, $"{seller}: sua assinatura de {plan} renova em {date}",
                $"""
                 Olá{Greeting(customer)},

                 Sua assinatura anual de {plan} renova em {date}, por {amount}, cobrados na sua forma de pagamento salva.

                 Para mudar ou cancelar, abra a área do cliente de {seller}.

                 {seller}
                 """)
            : new EmailMessage(customer.Email!, $"{seller}: your {plan} subscription renews on {date}",
                $"""
                 Hello{Greeting(customer)},

                 Your yearly {plan} subscription renews on {date}, for {amount}, charged to your saved payment method.

                 To change or cancel it, open {seller}'s customer area.

                 {seller}
                 """);
    }

    /// <summary>
    ///     FR-EM-07, UC-26 AF-07: a subscription's bill that could not be charged to a saved method, with the link that
    ///     pays it.
    /// </summary>
    /// <param name="bill">With its seller, customer and subscription's price's product loaded.</param>
    public static EmailMessage PaymentDue(Bill bill, Uri payLink)
    {
        var customer = bill.Customer;
        var portuguese = InPortuguese(customer);
        var seller = bill.Seller.Name;
        var plan = bill.Subscription!.Price.Product.Name;
        var amount = Amount(bill.Total, bill.Currency, portuguese);

        return portuguese
            ? new EmailMessage(customer.Email!, $"{seller}: não conseguimos cobrar sua assinatura de {plan}",
                $"""
                 Olá{Greeting(customer)},

                 Não conseguimos cobrar {amount} da sua assinatura de {plan} em uma forma de pagamento salva.

                 Pague a fatura por este link:
                 {payLink}

                 Enquanto ela estiver em aberto, tentaremos cobrar de novo. Sem pagamento, a assinatura é suspensa 14 dias
                 após o vencimento.

                 {seller}
                 """)
            : new EmailMessage(customer.Email!, $"{seller}: we could not charge your {plan} subscription",
                $"""
                 Hello{Greeting(customer)},

                 We could not charge {amount} for your {plan} subscription to a saved payment method.

                 Pay the bill at this link:
                 {payLink}

                 While it is open, we will try to charge it again. Unpaid, the subscription is suspended 14 days after the
                 due date.

                 {seller}
                 """);
    }

    /// <summary>FR-EM-08: the subscription was suspended for an unpaid bill, with the link that pays it.</summary>
    /// <param name="bill">With its seller, customer and subscription's price's product loaded.</param>
    public static EmailMessage Suspended(Bill bill, Uri payLink)
    {
        var customer = bill.Customer;
        var portuguese = InPortuguese(customer);
        var seller = bill.Seller.Name;
        var plan = bill.Subscription!.Price.Product.Name;
        var amount = Amount(bill.Total, bill.Currency, portuguese);
        var end = Date(bill.Subscription.SuspensionEndsAt!.Value, portuguese);

        return portuguese
            ? new EmailMessage(customer.Email!, $"{seller}: sua assinatura de {plan} foi suspensa",
                $"""
                 Olá{Greeting(customer)},

                 Sua assinatura de {plan} foi suspensa porque a fatura de {amount} continua em aberto.

                 Pague a fatura por este link para reativá-la:
                 {payLink}

                 Sem pagamento, a assinatura é cancelada em {end}.

                 {seller}
                 """)
            : new EmailMessage(customer.Email!, $"{seller}: your {plan} subscription was suspended",
                $"""
                 Hello{Greeting(customer)},

                 Your {plan} subscription was suspended because its bill of {amount} is still unpaid.

                 Pay the bill at this link to reactivate it:
                 {payLink}

                 Unpaid, the subscription is canceled on {end}.

                 {seller}
                 """);
    }

    /// <summary>FR-EM-08: the subscription was canceled.</summary>
    /// <param name="subscription">With its seller, customer and price's product loaded.</param>
    public static EmailMessage Canceled(Subscription subscription)
    {
        var customer = subscription.Customer;
        var portuguese = InPortuguese(customer);
        var seller = subscription.Seller.Name;
        var plan = subscription.Price.Product.Name;

        return portuguese
            ? new EmailMessage(customer.Email!, $"{seller}: sua assinatura de {plan} foi cancelada",
                $"""
                 Olá{Greeting(customer)},

                 Sua assinatura de {plan} foi cancelada. Para assinar de novo, volte a {seller}.

                 {seller}
                 """)
            : new EmailMessage(customer.Email!, $"{seller}: your {plan} subscription was canceled",
                $"""
                 Hello{Greeting(customer)},

                 Your {plan} subscription was canceled. To subscribe again, go back to {seller}.

                 {seller}
                 """);
    }

    internal static string Greeting(Customer customer) =>
        string.IsNullOrWhiteSpace(customer.Name) ? string.Empty : $" {customer.Name}";
}
