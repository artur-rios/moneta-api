using System.Net;
using ArturRios.Moneta.Infrastructure.Http;
using ArturRios.Moneta.Infrastructure.Tests.Support;
using ArturRios.Moneta.Shared.Outbound;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Infrastructure.Tests.Http;

public class BoundedJsonSenderTests
{
    private sealed record Answer(string Name);

    private readonly RecordingLogger<BoundedJsonSenderTests> _logger = new();

    private Task<ServiceResult<Answer>> Send(StubHandler handler, object? payload = null, long maximumBytes = 1024) =>
        new BoundedJsonSender(handler.Client(), maximumBytes, "Example", _logger)
            .SendAsync<Answer>(HttpMethod.Post, "api/things", payload, "thing creation", CancellationToken.None);

    [UnitTheory]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.UnprocessableEntity)]
    public async Task GivenA2xxOr4xxAnswer_WhenSent_ThenItsStatusAndBodyAreRead(HttpStatusCode status)
    {
        // Arrange
        var handler = StubHandler.Answering(status, """{"name":"read"}""");

        // Act
        var result = await Send(handler, new { secret = "payload-value" });

        // Assert
        Assert.Equal(ServiceFailure.None, result.Failure);
        Assert.Equal((int)status, result.StatusCode);
        Assert.Equal("read", result.Body?.Name);
        Assert.Equal(new Uri("http://service.test/base/api/things"), handler.Requests[0].RequestUri);
        Assert.Equal("""{"secret":"payload-value"}""", handler.Bodies[0]);
    }

    [UnitFact]
    public async Task GivenAnEmptyAnswer_WhenSent_ThenItIsAnAnswerWithoutABody()
    {
        // Act
        var result = await Send(StubHandler.Answering(HttpStatusCode.Accepted));

        // Assert
        Assert.Equal(ServiceFailure.None, result.Failure);
        Assert.Equal(202, result.StatusCode);
        Assert.Null(result.Body);
    }

    [UnitTheory]
    [InlineData(HttpStatusCode.InternalServerError, ServiceFailure.Unavailable)]
    [InlineData(HttpStatusCode.ServiceUnavailable, ServiceFailure.Unavailable)]
    [InlineData(HttpStatusCode.Found, ServiceFailure.UnexpectedResponse)]
    [InlineData(HttpStatusCode.Continue, ServiceFailure.UnexpectedResponse)]
    public async Task GivenAServerErrorOrARedirect_WhenSent_ThenItFailsClosed(HttpStatusCode status,
        ServiceFailure expected)
    {
        // Act
        var result = await Send(StubHandler.Answering(status, """{"name":"ignored"}"""));

        // Assert
        Assert.Equal(expected, result.Failure);
        Assert.Null(result.Body);
    }

    [UnitTheory]
    [InlineData(typeof(HttpRequestException))]
    [InlineData(typeof(TaskCanceledException))]
    public async Task GivenTheServiceUnreachableOrTooSlow_WhenSent_ThenItIsUnavailable(Type exceptionType)
    {
        // Arrange
        var handler = StubHandler.Throwing((Exception)Activator.CreateInstance(exceptionType)!);

        // Act
        var result = await Send(handler);

        // Assert
        Assert.Equal(ServiceFailure.Unavailable, result.Failure);
    }

    [UnitFact]
    public async Task GivenABodyOverTheBound_WhenSent_ThenItFailsClosedWithoutBufferingIt()
    {
        // Arrange
        var handler = StubHandler.Answering(HttpStatusCode.OK, $$"""{"name":"{{new string('x', 2048)}}"}""");

        // Act
        var result = await Send(handler, maximumBytes: 1024);

        // Assert
        Assert.Equal(ServiceFailure.UnexpectedResponse, result.Failure);
    }

    [UnitFact]
    public async Task GivenABodyThatIsNotTheJsonExpected_WhenSent_ThenItFailsClosed()
    {
        // Act
        var result = await Send(StubHandler.Answering(HttpStatusCode.OK, "<html>not json</html>"));

        // Assert
        Assert.Equal(ServiceFailure.UnexpectedResponse, result.Failure);
    }

    [UnitFact]
    public async Task GivenAFailure_WhenLogged_ThenNeitherBodyIsWritten()
    {
        // Arrange
        var handler = StubHandler.Answering(HttpStatusCode.InternalServerError, """{"name":"answer-body-value"}""");

        // Act
        await Send(handler, new { secret = "request-body-value" });

        // Assert
        Assert.Contains("Example thing creation failed (Unavailable): HTTP 500", _logger.All);
        Assert.DoesNotContain("answer-body-value", _logger.All);
        Assert.DoesNotContain("request-body-value", _logger.All);
    }

    [UnitFact]
    public async Task GivenARetryAfterHeader_WhenSent_ThenTheWaitIsKept()
    {
        // Arrange
        var handler = new StubHandler
        {
            Respond = (_, _) =>
            {
                var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
                response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(30));

                return Task.FromResult(response);
            }
        };

        // Act
        var result = await Send(handler);

        // Assert
        Assert.Equal(429, result.StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(30), result.RetryAfter);
    }
}
