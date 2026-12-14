using ArturRios.Moneta.Domain.Entities;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Domain.Tests.Entities;

/// <summary>UC-37: the single-use session link (FR-AU-10, FR-CA-03) and the customer session it opens.</summary>
public class CustomerSessionTests
{
    private static readonly DateTimeOffset s_now = new(2027, 3, 10, 8, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan s_lifetime = TimeSpan.FromMinutes(15);
    private readonly Customer _customer =
        Customer.Create(Seller.Create("Shop", "BR", s_now.AddYears(-1)), "ada@example.com", "Ada", "BR", null, s_now);

    [UnitFact]
    public void GivenACustomer_WhenALinkIsCreated_ThenOnlyItsTokensHashIsKeptAndItWorksFor15Minutes()
    {
        var (link, token) = SessionLink.Create(_customer, "https://app.example.com/account", s_lifetime, s_now);

        Assert.True(InvitationTokens.IsWellFormed(token));
        Assert.Equal(InvitationTokens.Hash(token), link.TokenHash);
        Assert.Equal((s_now.AddMinutes(15), "https://app.example.com/account"), (link.ExpiresAt, link.ReturnUrl));
        Assert.Same(_customer, link.Customer);
        Assert.Null(link.UsedAt);
    }

    [UnitFact]
    public void GivenTwoLinks_WhenCreated_ThenTheirTokensDiffer()
    {
        var (_, first) = SessionLink.Create(_customer, null, s_lifetime, s_now);
        var (_, second) = SessionLink.Create(_customer, null, s_lifetime, s_now);

        Assert.NotEqual(first, second);
    }

    [UnitFact]
    public void GivenALink_WhenAskedBeforeAndAtItsExpiry_ThenItOpensOnlyBefore()
    {
        var (link, _) = SessionLink.Create(_customer, null, s_lifetime, s_now);

        Assert.True(link.OpensAt(s_now.AddMinutes(15).AddSeconds(-1)));
        Assert.False(link.OpensAt(s_now.AddMinutes(15)));
    }

    [UnitFact]
    public void GivenAUsedLink_WhenAsked_ThenItNoLongerOpens()
    {
        var (link, _) = SessionLink.Create(_customer, null, s_lifetime, s_now);

        link.Use(s_now.AddMinutes(1));

        Assert.Equal(s_now.AddMinutes(1), link.UsedAt);
        Assert.False(link.OpensAt(s_now.AddMinutes(2)));
    }

    [UnitFact]
    public void GivenASession_WhenOpened_ThenItIsSeenNowAndStaysOpenUntilItIsIdleTooLong()
    {
        var hash = new byte[] { 1, 2, 3 };
        var id = Guid.NewGuid();

        var session = CustomerSession.Open(_customer, id, hash, s_now);

        Assert.Equal((id, hash, s_now), (session.PublicId, session.TokenHash, session.LastSeenAt));
        Assert.Same(_customer, session.Customer);
        Assert.True(session.IsOpenAt(s_now.AddMinutes(30).AddSeconds(-1), TimeSpan.FromMinutes(30)));
        Assert.False(session.IsOpenAt(s_now.AddMinutes(30), TimeSpan.FromMinutes(30)));
    }

    [UnitFact]
    public void GivenAnEndedSession_WhenAsked_ThenItIsNotOpen()
    {
        var session = CustomerSession.Open(_customer, Guid.NewGuid(), [1], s_now);

        session.End(s_now.AddMinutes(1));

        Assert.Equal(s_now.AddMinutes(1), session.EndedAt);
        Assert.False(session.IsOpenAt(s_now.AddMinutes(2), TimeSpan.FromMinutes(30)));
    }
}
