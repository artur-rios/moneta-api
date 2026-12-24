using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Shared.Email;

namespace ArturRios.Moneta.Command.Emails;

/// <summary>The checkout page's emails, in the seller's name (FR-EM-02) and the customer's language (FR-EM-03).</summary>
public static class CheckoutEmails
{
    /// <summary>
    ///     UC-20 AF-18 (FR-CK-37): the code that proves the person paying holds a customer's email, before a payment
    ///     joins that customer.
    /// </summary>
    /// <param name="customer">The seller's customer with the email typed on the page.</param>
    /// <param name="seller">The checkout's seller.</param>
    public static EmailMessage EmailCode(Customer customer, Seller seller, string code, TimeSpan lifetime)
    {
        var name = seller.Name;
        var minutes = (int)lifetime.TotalMinutes;
        var greeting = SubscriptionEmails.Greeting(customer);

        return SubscriptionEmails.InPortuguese(customer)
            ? new EmailMessage(customer.Email!, $"{name}: seu código de confirmação",
                $"""
                 Olá{greeting},

                 Alguém está pagando a {name} com este email. Para confirmar que é você, digite este código na página
                 de pagamento:

                 {code}

                 Ele vale por {minutes} minutos. Se não foi você, ignore este email: sem o código, o pagamento não
                 continua.

                 {name}
                 """)
            : new EmailMessage(customer.Email!, $"{name}: your confirmation code",
                $"""
                 Hello{greeting},

                 Someone is paying {name} with this email. To confirm it is you, type this code on the payment page:

                 {code}

                 It works for {minutes} minutes. If it was not you, ignore this email: without the code, the payment
                 does not go ahead.

                 {name}
                 """);
    }
}
