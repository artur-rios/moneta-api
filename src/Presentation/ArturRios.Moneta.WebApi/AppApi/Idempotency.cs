using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Shared.Apps;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.WebApi.Security;
using ArturRios.Output;
using ArturRios.Util.WebApi.Security.Extensions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;

namespace ArturRios.Moneta.WebApi.AppApi;

/// <summary>
///     Marks an App API action that creates or changes something as accepting an <c>Idempotency-Key</c> header
///     (FR-CK-02).
/// </summary>
public sealed class IdempotentAttribute() : TypeFilterAttribute(typeof(IdempotencyFilter));

/// <summary>
///     FR-CK-02: a request with an <c>Idempotency-Key</c> runs once per seller and key for 24 hours. A repeat gets the
///     first answer again (UC-19 AF-09), and a different request under the key is refused with 422 (AF-10). Only
///     successful answers are kept: a refused request changed nothing, so running it again is safe. A request without
///     the header simply runs.
/// </summary>
public sealed class IdempotencyFilter(IIdempotencyStore store, IOptions<JsonOptions> json) : IAsyncActionFilter
{
    public const string HeaderName = "Idempotency-Key";

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        if (!context.HttpContext.Request.Headers.TryGetValue(HeaderName, out var values))
        {
            await next();

            return;
        }

        var key = values.ToString();

        if (key.Length is 0 or > IdempotencyRecord.KeyMaxLength)
        {
            context.Result = Refusal(IdempotencyMessages.KeyTooLong, StatusCodes.Status400BadRequest);

            return;
        }

        var caller = context.HttpContext.GetUser<MonetaCaller>()!;
        var outcome = await store.RunOnceAsync(caller.SellerId!.Value, key, Hash(context), async () =>
        {
            var executed = await next();

            if (executed.Exception is { } exception && !executed.ExceptionHandled)
            {
                ExceptionDispatchInfo.Throw(exception);
            }

            return executed.Result is ObjectResult { StatusCode: var status and >= 200 and < 300 } result
                ? new IdempotentAnswer(status.Value,
                    JsonSerializer.Serialize(result.Value, json.Value.JsonSerializerOptions))
                : null;
        }, context.HttpContext.RequestAborted);

        switch (outcome)
        {
            case IdempotencyOutcome.Replayed replayed:
                context.Result = new ContentResult
                {
                    StatusCode = replayed.Answer.StatusCode,
                    Content = replayed.Answer.Body,
                    ContentType = "application/json; charset=utf-8"
                };
                break;
            case IdempotencyOutcome.Mismatched:
                context.Result = Refusal(IdempotencyMessages.Mismatch, StatusCodes.Status422UnprocessableEntity);
                break;
        }
    }

    /// <summary>The method, the path and the bound arguments: the same request hashes the same however it is spaced.</summary>
    private byte[] Hash(ActionExecutingContext context)
    {
        var request = context.HttpContext.Request;
        var arguments = JsonSerializer.Serialize(context.ActionArguments.OrderBy(pair => pair.Key, StringComparer.Ordinal),
            json.Value.JsonSerializerOptions);

        return SHA256.HashData(Encoding.UTF8.GetBytes($"{request.Method}\n{request.Path}\n{arguments}"));
    }

    private static ObjectResult Refusal(string error, int status) =>
        new(DataOutput<object?>.New.WithError(error)) { StatusCode = status };
}
