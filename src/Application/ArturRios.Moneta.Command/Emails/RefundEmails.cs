using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Shared.Email;

namespace ArturRios.Moneta.Command.Emails;

/// <summary>The email a customer gets when a refund succeeds (FR-EM-09), as <see cref="SubscriptionEmails" /> writes them.</summary>
public static class RefundEmails
{
    /// <param name="refund">With its payment, the payment's bill, and the bill's seller and customer loaded.</param>
    public static EmailMessage Succeeded(Refund refund)
    {
        var bill = refund.Payment.Bill;
        var customer = bill.Customer;
        var portuguese = SubscriptionEmails.InPortuguese(customer);
        var seller = bill.Seller.Name;
        var amount = SubscriptionEmails.Amount(refund.Amount, bill.Currency, portuguese);
        var paidOn = SubscriptionEmails.Date(refund.Payment.SettledAt ?? refund.Payment.CreatedAt, portuguese);

        return portuguese
            ? new EmailMessage(customer.Email!, $"{seller}: seu reembolso de {amount} foi feito",
                $"""
                 Olá{SubscriptionEmails.Greeting(customer)},

                 Reembolsamos {amount} do seu pagamento de {paidOn}. O valor volta pelo meio de pagamento que você
                 usou; quando ele aparece depende do seu banco.

                 {seller}
                 """)
            : new EmailMessage(customer.Email!, $"{seller}: your refund of {amount} was made",
                $"""
                 Hello{SubscriptionEmails.Greeting(customer)},

                 We refunded {amount} of your payment of {paidOn}. It goes back to the method you paid with; when it
                 shows depends on your bank.

                 {seller}
                 """);
    }
}
