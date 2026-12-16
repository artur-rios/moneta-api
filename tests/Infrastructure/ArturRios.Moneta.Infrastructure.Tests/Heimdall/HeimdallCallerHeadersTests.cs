using System.Net;
using ArturRios.Moneta.Infrastructure.Heimdall;
using ArturRios.Moneta.Infrastructure.Tests.Support;
using ArturRios.Util.Test.Attributes;
using Microsoft.AspNetCore.Http;

namespace ArturRios.Moneta.Infrastructure.Tests.Heimdall;

public class HeimdallCallerHeadersTests
{
    private const string Key = "a-caller-key-of-at-least-thirty-two-chars";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static async Task<HttpRequestMessage> SendAsync(string? key, IPAddress? address,
        Action<HttpRequestMessage>? prepare = null)
    {
        var accessor = new HttpContextAccessor();

        if (address is not null)
        {
            accessor.HttpContext = new DefaultHttpContext { Connection = { RemoteIpAddress = address } };
        }

        var stub = new StubHandler();
        using var invoker = new HttpMessageInvoker(new HeimdallCallerHeaders(accessor, key) { InnerHandler = stub });
        var request = new HttpRequestMessage(HttpMethod.Post, "http://heimdall.test/api/auth/login");
        prepare?.Invoke(request);

        await invoker.SendAsync(request, Token);

        return stub.Requests[0];
    }

    [UnitFact]
    public async Task GivenACallerKeyAndACaller_WhenHeimdallIsCalled_ThenTheKeyAndTheCallersAddressAreSent()
    {
        // When
        var request = await SendAsync(Key, IPAddress.Parse("::ffff:203.0.113.7"));

        // Then
        Assert.Equal(Key, request.Headers.GetValues(HeimdallCallerHeaders.CallerKeyHeader).Single());
        Assert.Equal("203.0.113.7", request.Headers.GetValues(HeimdallCallerHeaders.ClientAddressHeader).Single());
    }

    [UnitFact]
    public async Task GivenNoCallerKey_WhenHeimdallIsCalled_ThenNeitherHeaderIsSentEvenIfSetElsewhere()
    {
        // When
        var request = await SendAsync(null, IPAddress.Parse("203.0.113.7"), message =>
        {
            message.Headers.Add(HeimdallCallerHeaders.CallerKeyHeader, "forged");
            message.Headers.Add(HeimdallCallerHeaders.ClientAddressHeader, "198.51.100.1");
        });

        // Then
        Assert.False(request.Headers.Contains(HeimdallCallerHeaders.CallerKeyHeader));
        Assert.False(request.Headers.Contains(HeimdallCallerHeaders.ClientAddressHeader));
    }

    [UnitFact]
    public async Task GivenNoRequestBeingServed_WhenHeimdallIsCalled_ThenNeitherHeaderIsSent()
    {
        // When
        var request = await SendAsync(Key, null);

        // Then
        Assert.False(request.Headers.Contains(HeimdallCallerHeaders.CallerKeyHeader));
        Assert.False(request.Headers.Contains(HeimdallCallerHeaders.ClientAddressHeader));
    }
}
