using System.Net;

namespace ArturRios.Moneta.Infrastructure.Tests.Support;

/// <summary>A fake HTTP handler: answers every request with what <see cref="Respond" /> returns, and keeps the requests.</summary>
public sealed class StubHandler : HttpMessageHandler
{
    public Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> Respond { get; set; } =
        (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));

    public List<HttpRequestMessage> Requests { get; } = [];

    /// <summary>The bodies of the requests, read as they were sent.</summary>
    public List<string> Bodies { get; } = [];

    public static StubHandler Answering(HttpStatusCode status, string? json = null) => new()
    {
        Respond = (_, _) => Task.FromResult(new HttpResponseMessage(status)
        {
            Content = json is null ? null : new StringContent(json, System.Text.Encoding.UTF8, "application/json")
        })
    };

    public static StubHandler Throwing(Exception exception) => new()
    {
        Respond = (_, _) => Task.FromException<HttpResponseMessage>(exception)
    };

    public HttpClient Client(string baseAddress = "http://service.test/base/") =>
        new(this) { BaseAddress = new Uri(baseAddress) };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        Requests.Add(request);
        Bodies.Add(request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken));

        return await Respond(request, cancellationToken);
    }
}
