using ArturRios.Moneta.Infrastructure.Configuration;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Infrastructure.Tests.Configuration;

public class UiLinksTests
{
    [UnitTheory]
    [InlineData("https://moneta.test/", "https://moneta.test/invitations/abc-_123")]
    [InlineData("https://moneta.test/app", "https://moneta.test/app/invitations/abc-_123")]
    public void GivenTheUisAddress_WhenAnInvitationLinkIsMade_ThenItIsUnderIt(string ui, string expected)
    {
        // Given
        var links = new UiLinks(new PublicAddressSettings(new Uri(ui), new Uri("https://api.moneta.test/")));

        // When
        var link = links.Invitation("abc-_123");

        // Then
        Assert.Equal(expected, link.ToString());
    }
}
