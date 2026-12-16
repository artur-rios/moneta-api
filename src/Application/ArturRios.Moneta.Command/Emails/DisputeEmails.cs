using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Shared.Email;

namespace ArturRios.Moneta.Command.Emails;

/// <summary>The email a seller's Owners and Admins get when a company opens a dispute (FR-RF-10).</summary>
public static class DisputeEmails
{
    /// <param name="dispute">With its payment, the payment's bill, and the bill's seller and customer loaded.</param>
    /// <param name="to">An Owner's or Admin's address.</param>
    public static EmailMessage Opened(Dispute dispute, string to)
    {
        var bill = dispute.Payment.Bill;
        var seller = bill.Seller;
        var portuguese = seller.Country == "BR";
        var amount = SubscriptionEmails.Amount(dispute.Amount, bill.Currency, portuguese);
        var paidOn = SubscriptionEmails.Date(dispute.Payment.SettledAt ?? dispute.Payment.CreatedAt, portuguese);
        var customer = bill.Customer.Email ?? bill.Customer.Name ?? "—";
        var answerBy = dispute.AnswerBy is { } by ? SubscriptionEmails.Date(by, portuguese) : null;
        var where = dispute.CompanyUrl ?? (portuguese
            ? "na conta da empresa de pagamento que recebeu o pagamento"
            : "in the account of the payment company that took the payment");

        return portuguese
            ? new EmailMessage(to, $"{seller.Name}: o pagamento de {amount} foi contestado",
                $"""
                 Olá,

                 O cliente {customer} contestou o pagamento de {amount} feito em {paidOn} (disputa {dispute.CompanyReference}).
                 {(answerBy is null ? "" : $"Responda até {answerBy}. ")}Responda a disputa em {where}.

                 Se a disputa for perdida, a assinatura paga por esse pagamento é suspensa.

                 Moneta
                 """)
            : new EmailMessage(to, $"{seller.Name}: the payment of {amount} was disputed",
                $"""
                 Hello,

                 The customer {customer} disputed the payment of {amount} made on {paidOn} (dispute {dispute.CompanyReference}).
                 {(answerBy is null ? "" : $"Answer it by {answerBy}. ")}Answer the dispute at {where}.

                 If the dispute is lost, the subscription this payment paid for is suspended.

                 Moneta
                 """);
    }
}
