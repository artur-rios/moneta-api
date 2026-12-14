using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Shared.Email;

namespace ArturRios.Moneta.Command.Emails;

/// <summary>The customer area's emails, in the seller's name (FR-EM-02) and the customer's language (FR-EM-03).</summary>
public static class CustomerAreaEmails
{
    /// <summary>UC-38 step 3 (FR-CA-02): the link that opens the customer area once, within its lifetime.</summary>
    /// <param name="customer">With their seller loaded.</param>
    public static EmailMessage SignInLink(Customer customer, Uri link, TimeSpan lifetime)
    {
        var seller = customer.Seller.Name;
        var minutes = (int)lifetime.TotalMinutes;
        var greeting = SubscriptionEmails.Greeting(customer);

        return SubscriptionEmails.InPortuguese(customer)
            ? new EmailMessage(customer.Email!, $"{seller}: seu link de acesso",
                $"""
                 Olá{greeting},

                 Use este link para entrar na sua área de cliente de {seller}:
                 {link}

                 Ele funciona uma vez, por {minutes} minutos. Se você não pediu este link, ignore este email.

                 {seller}
                 """)
            : new EmailMessage(customer.Email!, $"{seller}: your sign-in link",
                $"""
                 Hello{greeting},

                 Use this link to sign in to your customer area with {seller}:
                 {link}

                 It works once, for {minutes} minutes. If you did not ask for it, ignore this email.

                 {seller}
                 """);
    }
}
