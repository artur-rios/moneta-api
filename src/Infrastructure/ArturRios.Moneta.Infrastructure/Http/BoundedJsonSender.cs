using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ArturRios.Moneta.Shared.Outbound;
using Microsoft.Extensions.Logging;

namespace ArturRios.Moneta.Infrastructure.Http;

/// <summary>
///     Sends one JSON request to an outside service and reads its answer within bounds (IR-06), for every typed client.
/// </summary>
/// <remarks>
///     <para>
///         <b>Fails closed.</b> Unreachable, slow, a server error, a redirect, a body over the bound or one that is not
///         the JSON expected: the call ends in a <see cref="ServiceFailure" />, never in an exception or a guess.
///     </para>
///     <para>
///         <b>Never logs a body</b>, the request's or the answer's (IR-27): a failure is logged with the service, the
///         operation and the HTTP status alone.
///     </para>
/// </remarks>
public sealed class BoundedJsonSender(HttpClient http, long maximumResponseBytes, string service, ILogger logger)
{
    private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <param name="method">The HTTP method.</param>
    /// <param name="path">The path, relative to the service's address.</param>
    /// <param name="payload">The JSON body, or <see langword="null" /> for none. Never logged.</param>
    /// <param name="operation">What the call is, for the log: a fixed name, never a value.</param>
    /// <param name="cancellationToken">Cancels the call; a cancellation is thrown, not taken for a failure.</param>
    /// <param name="prepare">Sets what the request needs besides its body, such as a key. Nothing it sets is logged.</param>
    /// <param name="readBody">
    ///     Whether to read the answer's body. Off for calls whose status alone matters, so an unreadable body cannot turn
    ///     an accepted request into a failure to retry.
    /// </param>
    public async Task<ServiceResult<TResponse>> SendAsync<TResponse>(HttpMethod method, string path, object? payload,
        string operation, CancellationToken cancellationToken, Action<HttpRequestMessage>? prepare = null,
        bool readBody = true)
    {
        using var request = new HttpRequestMessage(method, path);

        if (payload is not null)
        {
            request.Content = JsonContent.Create(payload, options: s_json);
        }

        prepare?.Invoke(request);

        HttpResponseMessage response;

        try
        {
            response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException
                                          && !cancellationToken.IsCancellationRequested)
        {
            return Fail<TResponse>(operation, ServiceFailure.Unavailable, exception.GetType().Name);
        }

        using (response)
        {
            var code = (int)response.StatusCode;
            var retryAfter = RetryAfterOf(response);

            if (code >= 500)
            {
                return Fail<TResponse>(operation, ServiceFailure.Unavailable, $"HTTP {code}", code, retryAfter);
            }

            if (code is < 200 or >= 300 and < 400)
            {
                return Fail<TResponse>(operation, ServiceFailure.UnexpectedResponse, $"HTTP {code}", code);
            }

            if (!readBody)
            {
                return ServiceResult<TResponse>.Answer(code, default, retryAfter);
            }

            byte[]? body;

            try
            {
                body = await BoundedContent.ReadAsync(response.Content, maximumResponseBytes, cancellationToken);
            }
            catch (Exception exception) when (exception is HttpRequestException or IOException or TaskCanceledException
                                              && !cancellationToken.IsCancellationRequested)
            {
                return Fail<TResponse>(operation, ServiceFailure.Unavailable, exception.GetType().Name, code);
            }

            if (body is null)
            {
                return Fail<TResponse>(operation, ServiceFailure.UnexpectedResponse, "oversized body", code);
            }

            if (body.Length == 0)
            {
                return ServiceResult<TResponse>.Answer(code, default, retryAfter);
            }

            try
            {
                return ServiceResult<TResponse>.Answer(code, JsonSerializer.Deserialize<TResponse>(body, s_json),
                    retryAfter);
            }
            catch (JsonException)
            {
                return Fail<TResponse>(operation, ServiceFailure.UnexpectedResponse, "unreadable body", code);
            }
        }
    }

    /// <summary>How long the service asked to wait, as a delay or as a date; nothing when it did not say.</summary>
    private static TimeSpan? RetryAfterOf(HttpResponseMessage response) => response.Headers.RetryAfter switch
    {
        { Delta: { } delta } => delta,
        { Date: { } date } => date - DateTimeOffset.UtcNow is var wait && wait > TimeSpan.Zero ? wait : TimeSpan.Zero,
        _ => null
    };

    private ServiceResult<T> Fail<T>(string operation, ServiceFailure failure, string reason, int code = 0,
        TimeSpan? retryAfter = null)
    {
        logger.LogWarning("{Service} {Operation} failed ({Failure}): {Reason}", service, operation, failure, reason);

        return ServiceResult<T>.Failed(failure, code, retryAfter);
    }
}
