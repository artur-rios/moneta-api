using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Threading.RateLimiting;
using ArturRios.Moneta.Infrastructure.RateLimiting;
using ArturRios.Output;

namespace ArturRios.Moneta.WebApi.RateLimiting;

/// <summary>
///     The per-address rate limits of the anonymous endpoints (IR-10): fixed windows per IPv4 address or IPv6 /56, from
///     <see cref="RateLimitSettings" />. A refused request is answered 429 with <c>Retry-After</c> and the API's error
///     envelope. An anonymous endpoint opts in with <c>[EnableRateLimiting(AnonymousAddressPolicy)]</c>.
/// </summary>
/// <remarks>The per-target half is <c>ITargetRateLimiter</c>, which the endpoints that name a target call themselves.</remarks>
public static class RateLimitingConfiguration
{
    /// <summary>The anonymous endpoints' policy: <see cref="RateLimitSettings.Address" /> per address.</summary>
    public const string AnonymousAddressPolicy = "anonymous-address";

    public const string TooManyRequests = "Too many requests; try again later.";

    /// <summary>An IPv6 customer is commonly given a /56, so a single caller is its /56, not one address.</summary>
    private const int IPv6PrefixLength = 56;

    public static IServiceCollection AddMonetaRateLimiting(this IServiceCollection services, RateLimitSettings settings)
    {
        services.AddRateLimiter(limiter =>
        {
            limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            limiter.OnRejected = async (context, cancellationToken) =>
            {
                var retryAfter = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var hint)
                    ? hint
                    : settings.Address.Window;

                context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                context.HttpContext.Response.Headers.RetryAfter =
                    Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);

                await context.HttpContext.Response.WriteAsJsonAsync(
                    DataOutput<object?>.New.WithError(TooManyRequests), cancellationToken);
            };

            limiter.AddPolicy(AnonymousAddressPolicy, context => RateLimitPartition.GetFixedWindowLimiter(
                PartitionKey(context.Connection.RemoteIpAddress),
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = settings.Address.PermitLimit,
                    Window = settings.Address.Window,
                    QueueLimit = 0
                }));
        });

        return services;
    }

    /// <summary>The partition a caller's address falls in: the IPv4 address, or the IPv6 address's /56.</summary>
    public static string PartitionKey(IPAddress? address)
    {
        if (address is null)
        {
            return "unknown";
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (address.AddressFamily != AddressFamily.InterNetworkV6)
        {
            return address.ToString();
        }

        var bytes = address.GetAddressBytes();
        Array.Clear(bytes, IPv6PrefixLength / 8, 16 - IPv6PrefixLength / 8);

        return $"{new IPAddress(bytes)}/{IPv6PrefixLength}";
    }
}
