using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace ArturRios.Moneta.WebApi.Tests.Support;

/// <summary>
///     An outside service (Heimdall, Hermes) on a local port, for functional tests: it answers a request a test set an
///     answer for with that answer, and every other one with <see cref="Status" />; it keeps each request's method and
///     path, and its body. Nothing reaches the internet.
/// </summary>
public sealed class FakeService : IAsyncDisposable
{
    private WebApplication? _app;

    public Uri BaseUrl { get; private set; } = new("http://127.0.0.1/");

    /// <summary>The status every request is answered with; 200 unless a test says otherwise.</summary>
    public int Status { get; set; } = StatusCodes.Status200OK;

    public ConcurrentQueue<string> Requests { get; } = new();

    /// <summary>The requests' bodies, in the order of <see cref="Requests" />.</summary>
    public ConcurrentQueue<string> Bodies { get; } = new();

    private readonly ConcurrentDictionary<string, Func<string, FakeAnswer>> _answers = new();
    private readonly ConcurrentDictionary<string, Func<string, FakeAnswer>> _fixedAnswers = new();

    /// <summary>Answers <paramref name="request" /> (<c>"POST /api/auth/login"</c>) from its body, until the test ends.</summary>
    public void Answer(string request, Func<string, FakeAnswer> respond) => _answers[request] = respond;

    /// <summary>Answers <paramref name="request" /> with <paramref name="status" /> and a JSON body, until the test ends.</summary>
    public void Answer(string request, int status, object? body = null) =>
        Answer(request, _ => new FakeAnswer(status, body));

    /// <summary>Answers <paramref name="request" /> for every test, such as Heimdall's signing keys.</summary>
    public void AnswerAlways(string request, Func<string, FakeAnswer> respond) => _fixedAnswers[request] = respond;

    public async Task StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();

        _app = builder.Build();
        _app.Run(async context =>
        {
            var request = $"{context.Request.Method} {context.Request.Path}";
            var body = await new StreamReader(context.Request.Body).ReadToEndAsync();
            Bodies.Enqueue(body);
            Requests.Enqueue(request);

            if (_answers.TryGetValue(request, out var respond) || _fixedAnswers.TryGetValue(request, out respond))
            {
                var answer = respond(body);
                context.Response.StatusCode = answer.Status;

                if (answer.Body is not null)
                {
                    context.Response.ContentType = "application/json";
                    await context.Response.WriteAsync(
                        answer.Body as string ?? JsonSerializer.Serialize(answer.Body, JsonSerializerOptions.Web));
                }

                return;
            }

            context.Response.StatusCode = Status;
        });

        await _app.StartAsync();

        BaseUrl = new Uri(_app.Urls.First().TrimEnd('/') + "/");
    }

    /// <summary>Back to answering 200 with no request seen and no answer of the last test's, as each test starts.</summary>
    public void Reset()
    {
        Status = StatusCodes.Status200OK;
        Requests.Clear();
        Bodies.Clear();
        _answers.Clear();
    }

    public async ValueTask DisposeAsync()
    {
        if (_app is not null)
        {
            await _app.DisposeAsync();
        }
    }
}

/// <summary>An answer of a <see cref="FakeService" />: a status, and a body sent as JSON (a string is sent as it is).</summary>
public sealed record FakeAnswer(int Status, object? Body = null);
