using System.Globalization;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Email;

namespace ArturRios.Moneta.Command.Emails;

/// <summary>
///     Moneta's member invitation email (FR-PL-03), in Portuguese (Brazil) and English in one message, as the seller
///     invitation's is: nothing tells Moneta the invitee's language. It names the seller and the role, and says whether to
///     register first, with Heimdall's own invitation, or only to sign in (UC-04 AF-04).
/// </summary>
public static class MemberInvitationEmail
{
    public static string Subject(string seller) =>
        $"Convite para participar de {seller} no Moneta / Invitation to join {seller} on Moneta";

    public static EmailMessage Compose(string to, string seller, MemberRole role, Uri link,
        HeimdallInvitationResult heimdallResult, DateTimeOffset expiresAt)
    {
        var expiry = expiresAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        var registered = heimdallResult == HeimdallInvitationResult.AlreadyRegistered;
        var (papel, roleName) = role switch
        {
            MemberRole.Owner => ("Proprietário", "Owner"),
            MemberRole.Admin => ("Administrador", "Admin"),
            _ => ("Leitor", "Viewer")
        };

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

                    Você foi convidado a participar de {seller} no Moneta como {papel}.

                    {portuguese}

                    O link vale até {expiry} UTC e só pode ser usado uma vez.

                    ---

                    Hello,

                    You have been invited to join {seller} on Moneta as {roleName}.

                    {english}

                    The link works until {expiry} UTC, once.
                    """;

        return new EmailMessage(to, Subject(seller), body);
    }
}
