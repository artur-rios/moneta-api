using System.Text;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Shared.Email;

namespace ArturRios.Moneta.Command.Emails;

/// <summary>A paid bill's receipt, emailed to the customer (FR-IV-04, FR-EM-05), as <see cref="SubscriptionEmails" /> writes them.</summary>
public static class ReceiptEmails
{
    /// <param name="receipt">Issued, with its bill's customer loaded.</param>
    public static EmailMessage Issued(Receipt receipt)
    {
        var customer = receipt.Bill.Customer;
        var portuguese = SubscriptionEmails.InPortuguese(customer);
        var content = receipt.Read();
        var bill = content.Bill;
        var seller = content.Seller;
        string Money(long minor) => SubscriptionEmails.Amount(minor, bill.Currency, portuguese);

        var lines = new StringBuilder();

        foreach (var line in bill.Lines)
        {
            lines.AppendLine($"- {line.Description} × {line.Quantity}: {Money(line.Amount)}");
        }

        var paidWith = content.Payment is { CardLast4: { } last4 } payment
            ? portuguese
                ? $"\nPago com o cartão {payment.CardBrand} final {last4}."
                : $"\nPaid with the {payment.CardBrand} card ending in {last4}."
            : string.Empty;
        var taxNumber = seller.TaxNumber is { } number
            ? portuguese ? $"\n{seller.Name}, CPF/CNPJ {number}" : $"\n{seller.Name}, tax number {number}"
            : $"\n{seller.Name}";

        return portuguese
            ? new EmailMessage(customer.Email!, $"{seller.Name}: recibo nº {receipt.Number}",
                $"""
                 Olá{SubscriptionEmails.Greeting(customer)},

                 Recibo nº {receipt.Number}, pago em {SubscriptionEmails.Date(bill.PaidAt, true)}:

                 {lines.ToString().TrimEnd()}
                 Total: {Money(bill.Total)}{paidWith}

                 Seus recibos também ficam na área do cliente.
                 {taxNumber}
                 """)
            : new EmailMessage(customer.Email!, $"{seller.Name}: receipt no. {receipt.Number}",
                $"""
                 Hello{SubscriptionEmails.Greeting(customer)},

                 Receipt no. {receipt.Number}, paid on {SubscriptionEmails.Date(bill.PaidAt, false)}:

                 {lines.ToString().TrimEnd()}
                 Total: {Money(bill.Total)}{paidWith}

                 Your receipts are also in the customer area.
                 {taxNumber}
                 """);
    }
}
