using System.IdentityModel.Tokens.Jwt;
using System.Security.Cryptography;
using System.Text;
using ArturRios.Jwt;
using ArturRios.Moneta.Infrastructure.Configuration;

namespace ArturRios.Moneta.Infrastructure.Customers;

/// <summary>
///     Customer session tokens (Technology Stack Document): HS256 JWTs Moneta signs with
///     <c>MONETA_CUSTOMER_SESSION_SIGNING_KEY</c> and accepts under it or the previous key during a rotation. A token names
///     its session; the session's row decides whether it is still open (FR-AU-11), so the token's own lifetime is only a
///     ceiling.
/// </summary>
public sealed class CustomerSessionTokens(CustomerSessionSettings settings, JwtHandler jwt)
{
    public const string Issuer = "moneta";
    public const string Audience = "moneta-customer-area";
    public const string SessionClaim = "sid";

    /// <summary>The longest a token is accepted, however active its session.</summary>
    public static readonly TimeSpan MaxLifetime = TimeSpan.FromHours(12);

    private static readonly JwtSecurityTokenHandler s_reader = new();

    private IReadOnlyList<JwtKey> Keys =>
    [
        Key(settings.SigningKey),
        .. settings.PreviousSigningKey is { } previous ? [Key(previous)] : Array.Empty<JwtKey>()
    ];

    /// <summary>A key named by its secret's fingerprint, so a token signed before a rotation still names its key.</summary>
    public static JwtKey Key(string secret) =>
        new(Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(secret)))[..16].ToLowerInvariant(), secret);

    public string Issue(Guid sessionId)
    {
        var keys = Keys;

        return jwt.CreateToken(new JwtConfiguration(MaxLifetime.TotalSeconds, Issuer, Audience, string.Empty,
            new Dictionary<string, string> { [SessionClaim] = sessionId.ToString() })
        {
            Keys = [.. keys],
            SigningKeyId = keys[0].Id
        });
    }

    /// <returns>
    ///     The session a token names, when its signature is ours, it has not expired, and it was issued for the customer
    ///     area (the signature check alone reads neither issuer nor audience).
    /// </returns>
    public async Task<Guid?> ReadAsync(string token)
    {
        if (string.IsNullOrWhiteSpace(token) || !await jwt.IsTokenValidAsync(token, Keys))
        {
            return null;
        }

        var read = s_reader.ReadJwtToken(token);

        if (read.Issuer != Issuer || !read.Audiences.Contains(Audience))
        {
            return null;
        }

        var claim = read.Claims.FirstOrDefault(x => x.Type == SessionClaim)?.Value;

        return Guid.TryParse(claim, out var id) ? id : null;
    }

    /// <summary>What the session's row keeps of the token.</summary>
    public static byte[] Hash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));
}
