using System.Net;
using Microsoft.AspNetCore.Http;

namespace ArturRios.Moneta.Infrastructure.Heimdall;

/// <summary>
///     Tells Heimdall which end user a call is made for, as fortuna-api does. Heimdall rate-limits anonymous sign-in by
///     address, and every Moneta user reaches it from moneta-api's address, so without this the whole instance shares one
///     budget. With <c>MONETA_HEIMDALL_CALLER_KEY</c> set (one of Heimdall's trusted caller keys), each call names the
///     address of the user whose request is being served; the headers grant nothing else.
/// </summary>
/// <remarks>
///     The address is <c>Connection.RemoteIpAddress</c>, the caller's own once <c>UseForwardedHeaders</c> has run with
///     <c>MONETA_TRUSTED_PROXIES</c>. The key is never logged. Headers already on the request are always replaced, or
///     removed when nothing is sent, so a value set by anything else never reaches Heimdall. The client follows no
///     redirect, so the key never goes to another host.
/// </remarks>
public sealed class HeimdallCallerHeaders(IHttpContextAccessor accessor, string? callerKey) : DelegatingHandler
{
    public const string CallerKeyHeader = "X-Heimdall-Caller-Key";
    public const string ClientAddressHeader = "X-Heimdall-Client-Address";

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        request.Headers.Remove(CallerKeyHeader);
        request.Headers.Remove(ClientAddressHeader);

        var address = accessor.HttpContext?.Connection.RemoteIpAddress;

        if (!string.IsNullOrWhiteSpace(callerKey) && address is not null)
        {
            request.Headers.Add(CallerKeyHeader, callerKey);
            request.Headers.Add(ClientAddressHeader, Normalize(address).ToString());
        }

        return base.SendAsync(request, cancellationToken);
    }

    private static IPAddress Normalize(IPAddress address) =>
        address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
}
