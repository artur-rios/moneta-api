using System.Globalization;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Email;

namespace ArturRios.Moneta.Command.Emails;

/// <summary>
///     Moneta's seller invitation email (FR-PL-03), in Portuguese (Brazil) and English in one message: nothing tells
///     Moneta the invitee's language. It says whether to register first, with Heimdall's own invitation, or only to sign
///     in (UC-01 AF-05).
/// </summary>
public static class SellerInvitationEmail
{
    public const string Subject = "Convite para criar seu vendedor no Moneta / Invitation to create your seller on Moneta";

    public static EmailMessage Compose(string to, Uri link, HeimdallInvitationResult heimdallResult,
        DateTimeOffset expiresAt)
    {
        var expiry = expiresAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        var registered = heimdallResult == HeimdallInvitationResult.AlreadyRegistered;

        var portuguese = registered
            ? $"""
               Você já tem uma conta: abra este link, entre e aceite o convite:
               {link}
               """
            : $"""
               1. Cadastre-se com o convite de cadastro do Heimdall, que chega em outro email.
               2. Abra este link, entre e aceite o convite:
               {link}
               """;

        var english = registered
            ? $"""
               You already have an account: open this link, sign in and accept the invitation:
               {link}
               """
            : $"""
               1. Register with the registration invitation Heimdall sends you in another email.
               2. Open this link, sign in and accept the invitation:
               {link}
               """;

        var body = $"""
                    Olá,

                    Você foi convidado a criar um vendedor no Moneta e ser o seu primeiro Proprietário.

                    {portuguese}

                    O link vale até {expiry} UTC e só pode ser usado uma vez.

                    ---

                    Hello,

                    You have been invited to create a seller on Moneta and become its first Owner.

                    {english}

                    The link works until {expiry} UTC, once.
                    """;

        return new EmailMessage(to, Subject, body);
    }
}
