using System.Security.Cryptography;
using System.Text;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Domain.Tests;

public class InvitationTokensTests
{
    [UnitFact]
    public void GivenTwoNewTokens_WhenIssued_ThenEachIs32RandomBytesInBase64Url()
    {
        // Given / When
        var first = InvitationTokens.New();
        var second = InvitationTokens.New();

        // Then
        Assert.NotEqual(first, second);
        Assert.Equal(43, first.Length);
        Assert.Matches("^[A-Za-z0-9_-]{43}$", first);
    }

    [UnitFact]
    public void GivenAToken_WhenHashed_ThenItIsTheSha256OfItsCharacters()
    {
        // Given
        const string token = "abc_DEF-123";

        // When
        var hash = InvitationTokens.Hash(token);

        // Then
        Assert.Equal(SHA256.HashData(Encoding.ASCII.GetBytes(token)), hash);
    }

    [UnitTheory]
    [InlineData("")]
    [InlineData("has space")]
    [InlineData("é")]
    [InlineData("toolong")]
    public void GivenSomethingNoIssuedTokenLooksLike_WhenChecked_ThenItIsNotWellFormed(string token)
    {
        // Given
        var candidate = token == "toolong" ? new string('a', 129) : token;

        // When / Then
        Assert.False(InvitationTokens.IsWellFormed(candidate));
    }

    [UnitFact]
    public void GivenAnIssuedToken_WhenChecked_ThenItIsWellFormed() =>
        Assert.True(InvitationTokens.IsWellFormed(InvitationTokens.New()));
}
