using System.Net.Mail;

namespace ArturRios.Moneta.Infrastructure.Configuration;

/// <summary>
///     How Moneta reaches Heimdall (Operations &amp; Infrastructure Document §3): its address and Moneta's scope there,
///     what members' tokens are checked against, the application whose token sends invitations, and the optional caller
///     key that lets Heimdall rate-limit each end user rather than Moneta as a whole.
/// </summary>
public sealed record HeimdallSettings(
    Uri BaseUrl,
    Guid ScopeId,
    Uri JwksUrl,
    string TokenIssuer,
    string TokenAudience,
    Guid ApplicationId,
    string ApplicationSecret,
    string? CallerKey)
{
    public const string BaseUrlVariable = "MONETA_HEIMDALL_BASE_URL";
    public const string ScopeIdVariable = "MONETA_HEIMDALL_SCOPE_ID";
    public const string JwksUrlVariable = "MONETA_HEIMDALL_JWKS_URL";
    public const string TokenIssuerVariable = "MONETA_HEIMDALL_TOKEN_ISSUER";
    public const string TokenAudienceVariable = "MONETA_HEIMDALL_TOKEN_AUDIENCE";
    public const string ApplicationIdVariable = "MONETA_HEIMDALL_APPLICATION_ID";
    public const string ApplicationSecretVariable = "MONETA_HEIMDALL_APPLICATION_SECRET";
    public const string CallerKeyVariable = "MONETA_HEIMDALL_CALLER_KEY";

    /// <summary>The shortest caller key Heimdall accepts.</summary>
    public const int MinimumCallerKeyLength = 32;

    public static HeimdallSettings Read(SettingsReader settings) => new(
        WithTrailingSlash(settings.RequiredHttpUri(BaseUrlVariable)),
        settings.RequiredGuid(ScopeIdVariable),
        settings.RequiredHttpUri(JwksUrlVariable),
        settings.Required(TokenIssuerVariable),
        settings.Required(TokenAudienceVariable),
        settings.RequiredGuid(ApplicationIdVariable),
        settings.Required(ApplicationSecretVariable),
        settings.OptionalSecret(CallerKeyVariable, MinimumCallerKeyLength));

    /// <summary>The address ending in <c>/</c>, so the calls' relative paths resolve under it.</summary>
    internal static Uri WithTrailingSlash(Uri uri) =>
        uri.AbsoluteUri.EndsWith('/') ? uri : new Uri(uri.AbsoluteUri + "/");
}

/// <summary>How Moneta reaches Hermes: its address, Moneta's API key there, and the address Moneta's e-mails come from.</summary>
public sealed record HermesSettings(Uri BaseUrl, string ApiKey, string FromAddress)
{
    public const string BaseUrlVariable = "MONETA_HERMES_BASE_URL";
    public const string ApiKeyVariable = "MONETA_HERMES_API_KEY";
    public const string FromAddressVariable = "MONETA_EMAIL_FROM_ADDRESS";

    public static HermesSettings Read(SettingsReader settings)
    {
        var baseUrl = HeimdallSettings.WithTrailingSlash(settings.RequiredHttpUri(BaseUrlVariable));
        var apiKey = settings.Required(ApiKeyVariable);
        var from = settings.Required(FromAddressVariable);

        if (from.Length > 0 && !(MailAddress.TryCreate(from, out var address) && address.Address == from))
        {
            settings.Problem(FromAddressVariable, "is not one e-mail address");
        }

        return new HermesSettings(baseUrl, apiKey, from);
    }
}
