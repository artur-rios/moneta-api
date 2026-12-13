namespace ArturRios.Moneta.Shared.Identity;

/// <summary>
///     Reads a token Heimdall issued (IR-03): genuine when its ES256 signature checks out against the keys Heimdall
///     publishes, its issuer and audience are Heimdall's, it has not expired, and it is a full identity token.
/// </summary>
public interface IHeimdallTokenReader
{
    /// <summary>Who the token speaks for in Moneta's scope; never throws for a bad token.</summary>
    Task<HeimdallTokenReading> ReadAsync(string token, CancellationToken cancellationToken);
}

public enum HeimdallTokenTrust
{
    /// <summary>Not a genuine full identity token of Heimdall's.</summary>
    Untrusted,

    /// <summary>Genuine, but of an identity Moneta's scope does not serve.</summary>
    OutsideScope,

    /// <summary>Genuine, and of a member or the platform admin of Moneta's scope.</summary>
    Trusted
}

/// <summary>What a token came to, and the identity when it is trusted.</summary>
public sealed record HeimdallTokenReading(HeimdallTokenTrust Trust, HeimdallIdentity? Identity)
{
    public static readonly HeimdallTokenReading Untrusted = new(HeimdallTokenTrust.Untrusted, null);

    public static readonly HeimdallTokenReading OutsideScope = new(HeimdallTokenTrust.OutsideScope, null);

    public static HeimdallTokenReading Trusted(HeimdallIdentity identity) =>
        new(HeimdallTokenTrust.Trusted, identity ?? throw new ArgumentNullException(nameof(identity)));
}

/// <summary>An identity of Heimdall's in Moneta's scope.</summary>
public sealed record HeimdallIdentity(Guid IdentityId, HeimdallRole Role);

public enum HeimdallRole
{
    /// <summary>A User of Moneta's scope: a member of one or more sellers.</summary>
    Member,

    /// <summary>The Scope Admin owning Moneta's scope: the platform admin (BR-04).</summary>
    ScopeAdmin
}
