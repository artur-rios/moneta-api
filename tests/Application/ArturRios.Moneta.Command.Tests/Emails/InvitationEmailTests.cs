using ArturRios.Moneta.Command.Emails;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Command.Tests.Emails;

public class InvitationEmailTests
{
    private static readonly Uri s_link = new("https://moneta.test/invitations/the-token");
    private static readonly DateTimeOffset s_expiresAt = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    private static int Occurrences(string text, string part) => text.Split(part).Length - 1;

    [UnitFact]
    public void GivenASellerInvitation_WhenComposingTheEmail_ThenItHasOneLinkAndNamesNeitherHeimdallNorAnotherEmail()
    {
        // When
        var body = SellerInvitationEmail.Compose("ada@example.com", s_link, s_expiresAt).Body;

        // Then
        Assert.Equal(2, Occurrences(body, s_link.ToString()));
        Assert.DoesNotContain("Heimdall", body);
        Assert.DoesNotContain("outro email", body);
        Assert.DoesNotContain("another email", body);
        Assert.Contains(
            "Abra este link para criar sua conta, ou entrar se já tiver uma, e aceitar o convite:", body);
        Assert.Contains(
            "Open this link to create your account, or sign in if you already have one, and accept the invitation:",
            body);
    }

    [UnitFact]
    public void GivenAMemberInvitation_WhenComposingTheEmail_ThenItSaysToCreateAnAccountOrSignIn()
    {
        // When
        var body = MemberInvitationEmail.Compose("ada@example.com", "Alpha", MemberRole.Admin, s_link, s_expiresAt)
            .Body;

        // Then
        Assert.Equal(2, Occurrences(body, s_link.ToString()));
        Assert.DoesNotContain("Heimdall", body);
        Assert.DoesNotContain("outro email", body);
        Assert.DoesNotContain("another email", body);
        Assert.Contains(
            "Abra este link para criar sua conta, ou entrar se já tiver uma, e aceitar o convite:", body);
        Assert.Contains(
            "Open this link to create your account, or sign in if you already have one, and accept the invitation:",
            body);
        Assert.Contains("Alpha", body);
    }
}
