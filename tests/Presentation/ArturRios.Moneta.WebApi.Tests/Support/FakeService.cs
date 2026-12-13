using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace ArturRios.Moneta.WebApi.Tests.Support;

/// <summary>
///     An outside service (Heimdall, Hermes) on a local port, for functional tests: it answers every request with
///     <see cref="Status" />, and keeps each request's method and path. Nothing reaches the internet.
/// </summary>
public sealed class FakeService : IAsyncDisposable
{
    private WebApplication? _app;

    public Uri BaseUrl { get; private set; } = new("http://127.0.0.1/");

    /// <summary>The status every request is answered with; 200 unless a test says otherwise.</summary>
    public int Status { get; set; } = StatusCodes.Status200OK;

    public ConcurrentQueue<string> Requests { get; } = new();

    public async Task StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();

        _app = builder.Build();
        _app.Run(context =>
        {
            Requests.Enqueue($"{context.Request.Method} {context.Request.Path}");
            context.Response.StatusCode = Status;

            return Task.CompletedTask;
        });

        await _app.StartAsync();

        BaseUrl = new Uri(_app.Urls.First().TrimEnd('/') + "/");
    }

    /// <summary>Back to answering 200 with no request seen, as each test starts.</summary>
    public void Reset()
    {
        Status = StatusCodes.Status200OK;
        Requests.Clear();
    }

    public async ValueTask DisposeAsync()
    {
        if (_app is not null)
        {
            await _app.DisposeAsync();
        }
    }
}
