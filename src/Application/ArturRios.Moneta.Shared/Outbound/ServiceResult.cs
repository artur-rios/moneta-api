namespace ArturRios.Moneta.Shared.Outbound;

/// <summary>Why a call to an outside service ended without an answer to read.</summary>
public enum ServiceFailure
{
    /// <summary>The service answered with a status its contract defines (2xx or 4xx).</summary>
    None,

    /// <summary>Unreachable, too slow, or a server error: worth trying again later.</summary>
    Unavailable,

    /// <summary>A redirect, an oversized body, or a body that is not the JSON expected: never followed or guessed at.</summary>
    UnexpectedResponse
}

/// <summary>
///     What a call to Heimdall, Hermes or Tabularius came to (IR-06): the service's status and body for a 2xx or 4xx
///     answer, or the failure that closed it.
/// </summary>
public sealed record ServiceResult<T>(ServiceFailure Failure, int StatusCode, T? Body, TimeSpan? RetryAfter)
{
    public bool IsSuccessStatus => Failure == ServiceFailure.None && StatusCode is >= 200 and < 300;

    public static ServiceResult<T> Answer(int statusCode, T? body, TimeSpan? retryAfter = null) =>
        new(ServiceFailure.None, statusCode, body, retryAfter);

    public static ServiceResult<T> Failed(ServiceFailure failure, int statusCode = 0, TimeSpan? retryAfter = null) =>
        new(failure, statusCode, default, retryAfter);
}
