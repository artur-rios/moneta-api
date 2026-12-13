using ArturRios.Moneta.Shared.Identity;

namespace ArturRios.Moneta.Infrastructure.Heimdall;

/// <summary>
///     Moneta's application token, kept between Heimdall calls (FR-PL-02): Heimdall issues one for ten minutes, and
///     issuing one per invitation would spend its rate limit on tokens. One token is shared by every request, renewed a
///     minute before it expires, and dropped when Heimdall stops accepting it.
/// </summary>
public sealed class HeimdallApplicationTokens(TimeProvider clock)
{
    /// <summary>How long before its expiry a token is renewed, so one never expires in flight.</summary>
    public static readonly TimeSpan RenewalMargin = TimeSpan.FromMinutes(1);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile Snapshot? _current;

    /// <summary>
    ///     The token in use, or a new one from <paramref name="issue" /> when there is none or it is about to expire.
    ///     Only one request issues at a time; the others wait for its token.
    /// </summary>
    public async Task<IssuedApplicationToken> GetAsync(
        Func<CancellationToken, Task<IssuedApplicationToken>> issue, CancellationToken cancellationToken)
    {
        if (Valid(_current) is { } current)
        {
            return current;
        }

        await _gate.WaitAsync(cancellationToken);

        try
        {
            if (Valid(_current) is { } renewed)
            {
                return renewed;
            }

            var issued = await issue(cancellationToken);

            if (issued.Value is not null)
            {
                _current = new Snapshot(issued, issued.ExpiresAt - RenewalMargin);
            }

            return issued;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Drops <paramref name="token" /> if it is the one in use: Heimdall no longer accepts it.</summary>
    public void Invalidate(string token)
    {
        if (_current is { } current && current.Token.Value == token)
        {
            _current = null;
        }
    }

    private IssuedApplicationToken? Valid(Snapshot? snapshot) =>
        snapshot is not null && clock.GetUtcNow() < snapshot.RenewAt ? snapshot.Token : null;

    private sealed record Snapshot(IssuedApplicationToken Token, DateTimeOffset RenewAt);
}

/// <summary>An application token Heimdall issued, or why it issued none.</summary>
public sealed record IssuedApplicationToken(string? Value, DateTimeOffset ExpiresAt, RegistrationInvitationOutcome Failure)
{
    public static IssuedApplicationToken Failed(RegistrationInvitationOutcome failure) => new(null, default, failure);
}
