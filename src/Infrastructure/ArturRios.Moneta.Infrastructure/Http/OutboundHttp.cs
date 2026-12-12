using ArturRios.Moneta.Infrastructure.Configuration;

namespace ArturRios.Moneta.Infrastructure.Http;

/// <summary>The connection every typed client uses (IR-06): no redirect followed, no cookie kept, a bounded connect.</summary>
public static class OutboundHttp
{
    public static SocketsHttpHandler CreateHandler(OutboundHttpSettings settings) => new()
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        ConnectTimeout = settings.Timeout,
        MaxResponseHeadersLength = 64,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    };
}
