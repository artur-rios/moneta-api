using System.Globalization;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Email;

namespace ArturRios.Moneta.Command.Emails;

/// <summary>
///     Moneta's member invitation email (FR-PL-03), in Portuguese (Brazil) and English in one message, as the seller
///     invitation's is: nothing tells Moneta the invitee's language. It names the seller and the role, and is the only email the
///     invitee receives: its one link opens the invitation's page, where they create their account, or sign in, and
///     accept (FR-AU-14).
/// </summary>
public static class MemberInvitationEmail
{
    public static string Subject(string seller) =>
        $"Convite para participar de {seller} no Moneta / Invitation to join {seller} on Moneta";

    public static EmailMessage Compose(string to, string seller, MemberRole role, Uri link,
        DateTimeOffset expiresAt)
    {
        var expiry = expiresAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        var (papel, roleName) = role switch
        {
            MemberRole.Owner => ("Proprietário", "Owner"),
            MemberRole.Admin => ("Administrador", "Admin"),
            _ => ("Leitor", "Viewer")
        };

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
