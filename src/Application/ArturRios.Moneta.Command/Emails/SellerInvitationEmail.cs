using System.Globalization;
using ArturRios.Moneta.Shared.Email;

namespace ArturRios.Moneta.Command.Emails;

/// <summary>
///     Moneta's seller invitation email (FR-PL-03), in Portuguese (Brazil) and English in one message: nothing tells
///     Moneta the invitee's language. It is the only email the invitee receives: its one link opens the invitation's
///     page, where they create their account, or sign in, and accept (FR-AU-14).
/// </summary>
public static class SellerInvitationEmail
{
    public const string Subject = "Convite para criar seu vendedor no Moneta / Invitation to create your seller on Moneta";

    public static EmailMessage Compose(string to, Uri link, DateTimeOffset expiresAt)
    {
        var expiry = expiresAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

        var portuguese = $"""
                          Abra este link para criar sua conta, ou entrar se já tiver uma, e aceitar o convite:
                          {link}
                          """;

        var english = $"""
                       Open this link to create your account, or sign in if you already have one, and accept the invitation:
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
