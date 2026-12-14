using System.Security.Cryptography;
using System.Text;
using ArturRios.Moneta.Domain.Entities;

namespace ArturRios.Moneta.Infrastructure.Apps;

/// <summary>Standard Webhooks' symmetric signature (FR-EV-07): HMAC-SHA256 of <c>{id}.{timestamp}.{body}</c>.</summary>
public static class WebhookSignature
{
    /// <summary>The <c>webhook-signature</c> header's value: <c>v1,</c> and the signature in base64.</summary>
    /// <param name="secret">The signing secret, <c>whsec_</c> and the key in base64.</param>
    /// <param name="id">The <c>webhook-id</c>.</param>
    /// <param name="timestamp">The <c>webhook-timestamp</c>, in Unix seconds.</param>
    /// <param name="body">The body exactly as sent.</param>
    public static string Sign(string secret, string id, long timestamp, string body)
    {
        var key = Convert.FromBase64String(secret.StartsWith(WebhookEndpoint.SecretStart, StringComparison.Ordinal)
            ? secret[WebhookEndpoint.SecretStart.Length..]
            : secret);
        var signature = HMACSHA256.HashData(key, Encoding.UTF8.GetBytes($"{id}.{timestamp}.{body}"));

        return "v1," + Convert.ToBase64String(signature);
    }
}
