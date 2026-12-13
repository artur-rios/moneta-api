using System.Globalization;
using System.Reflection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace ArturRios.Moneta.WebApi.Documentation;

/// <summary>
///     Marks a <c>[FromBody]</c> request body as required when the action rejects a request without
///     one.
///
///     MVC refuses an empty body unless the action allows it: <c>[FromBody(EmptyBodyBehavior =
///     EmptyBodyBehavior.Allow)]</c>, a nullable parameter, a parameter with a default value, or
///     <c>MvcOptions.AllowEmptyInputInBodyModelBinding</c>. The refusal is a model-state error, which
///     <c>MalformedRequestFilter</c> answers with 400 before the handler runs. Swashbuckle documents
///     every body as optional all the same, because the API turns off MVC's implicit
///     <c>[Required]</c> (<c>ModelBindingConfiguration</c>) and that is what it reads; so this filter
///     states the binder's own rule instead. A generated client builds a method without a body, or
///     with an optional one, from an optional body, which is a call the server can only refuse.
/// </summary>
public sealed class RequiredRequestBodyFilter(IOptions<MvcOptions> mvcOptions) : IRequestBodyFilter
{
    public void Apply(IOpenApiRequestBody requestBody, RequestBodyFilterContext context)
    {
        if (requestBody is not OpenApiRequestBody concrete
            || context.BodyParameterDescription?.ParameterDescriptor is not { } parameter)
        {
            return;
        }

        concrete.Required = !AllowsEmptyBody(parameter);
    }

    private bool AllowsEmptyBody(ParameterDescriptor parameter)
    {
        var behavior = parameter.BindingInfo?.EmptyBodyBehavior ?? EmptyBodyBehavior.Default;

        if (behavior != EmptyBodyBehavior.Default)
        {
            return behavior == EmptyBodyBehavior.Allow;
        }

        // What MVC infers for an unattributed parameter: a nullable one, or one with a default
        // value, takes an empty body as "no value".
        if (parameter is ControllerParameterDescriptor { ParameterInfo: var info }
            && (info.HasDefaultValue
                || new NullabilityInfoContext().Create(info).WriteState == NullabilityState.Nullable))
        {
            return true;
        }

        return mvcOptions.Value.AllowEmptyInputInBodyModelBinding;
    }
}

/// <summary>
///     Takes <c>text/plain</c> off every response whose body is not a string.
/// </summary>
/// <remarks>
///     ApiExplorer offers each output formatter's media types for every response, and MVC's
///     <c>StringOutputFormatter</c> claims <c>text/plain</c> for any type, so every envelope was
///     documented as <c>text/plain</c> beside <c>application/json</c> and <c>text/json</c>. At run
///     time that formatter writes only a <c>string</c>: an envelope asked for as <c>text/plain</c> is
///     written by the JSON formatter as <c>application/json</c>, so the document named a media type
///     the API never sends. Nothing changes on the wire; the two JSON media types stay.
/// </remarks>
public sealed class ResponseMediaTypeFilter : IOperationFilter
{
    private const string TextPlain = "text/plain";

    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        foreach (var responseType in context.ApiDescription.SupportedResponseTypes)
        {
            if (responseType.Type == typeof(string)
                || operation.Responses?.TryGetValue(
                    responseType.StatusCode.ToString(CultureInfo.InvariantCulture),
                    out var response) != true
                || response?.Content is not { } content)
            {
                continue;
            }

            content.Remove(TextPlain);
        }
    }
}

/// <summary>
///     Marks a property whose schema is a reference to another schema as nullable when the C# member
///     is declared nullable.
///
///     The API writes nulls, so <c>"data": null</c> is on the wire whenever an envelope carries no
///     payload (<c>DataOutput&lt;T&gt;.Data</c> is <c>T?</c>), and so is an optional section such as
///     <c>DataExportCommandOutput.Erasure</c>. Swashbuckle already marks every other reference-typed
///     property nullable — in OpenAPI 3.1, a <c>"null"</c> in its <c>type</c> — but a reference has
///     no <c>type</c> of its own to add it to, so a property that refers to another schema is left
///     looking as if it can never be null, and a client generated from the document fails on the
///     first null it reads. The 3.1 spelling is the reference or null:
///     <c>anyOf: [{ $ref }, { type: "null" }]</c>.
///
///     Only a member the nullable annotations declare nullable is wrapped: a <c>required</c> or
///     otherwise non-nullable one keeps its plain reference, because that is a promise the code
///     makes.
/// </summary>
public sealed class NullableReferencePropertySchemaFilter(ISerializerDataContractResolver resolver) : ISchemaFilter
{
    public void Apply(IOpenApiSchema schema, SchemaFilterContext context)
    {
        // Only a type's own schema: a member's schema is a reference already, or inline.
        if (context.MemberInfo is not null
            || context.ParameterInfo is not null
            || schema.Properties is not { Count: > 0 } properties
            || resolver.GetDataContractForType(context.Type).ObjectProperties is not { } members)
        {
            return;
        }

        var nullability = new NullabilityInfoContext();

        foreach (var member in members)
        {
            if (properties.TryGetValue(member.Name, out var property)
                && property is OpenApiSchemaReference reference
                && IsNullable(nullability, member.MemberInfo))
            {
                properties[member.Name] = new OpenApiSchema
                {
                    AnyOf = [reference, new OpenApiSchema { Type = JsonSchemaType.Null }]
                };
            }
        }
    }

    private static bool IsNullable(NullabilityInfoContext nullability, MemberInfo? member) =>
        member switch
        {
            PropertyInfo property => nullability.Create(property).ReadState != NullabilityState.NotNull,
            FieldInfo field => nullability.Create(field).ReadState != NullabilityState.NotNull,
            _ => false
        };
}

/// <summary>
///     Leaves a bare reference to a type's schema without a description of its own.
///
///     Swashbuckle's XML comments filter gives a type's summary to every schema it builds for the
///     type, a bare reference to it included: an array's items, a response body. OpenAPI 3.0 ignores
///     anything beside a <c>$ref</c>, so the copy never reached the document; 3.1 keeps it, and it only
///     repeats the description the referenced schema already carries, with the XML file's line
///     endings at that. Taking it off keeps the 3.1 document the 3.0 one in everything but its
///     nullability. A reference built for a member or a parameter is left alone: its description is
///     the member's own documentation, not a copy.
/// </summary>
public sealed class ReferenceDescriptionSchemaFilter : ISchemaFilter
{
    public void Apply(IOpenApiSchema schema, SchemaFilterContext context)
    {
        if (schema is OpenApiSchemaReference reference
            && context.MemberInfo is null
            && context.ParameterInfo is null)
        {
            reference.Description = null;
        }
    }
}

/// <summary>
///     Rewrites every CRLF in the finished document to LF.
///
///     Swashbuckle builds an operation's summary from the XML documentation file and rejoins the
///     lines with <see cref="Environment.NewLine" />, so a single source comment becomes a summary
///     broken by CRLF on Windows and by LF on Linux. Normalising the XML file on the way in does not
///     help: the newlines are put back after it is read.
///
///     Nobody reading the page can tell the difference, but scripts/openapi.py --check compares
///     bytes — so without this, the document generated on a developer's Windows machine and the one
///     CI regenerates on Linux describe the very same API and still differ, in 46 hunks of pure line
///     ending. LF is the side to standardise on: it is what .gitattributes pins the committed file
///     to.
/// </summary>
public sealed class LineEndingDocumentFilter : IDocumentFilter
{
    public void Apply(OpenApiDocument document, DocumentFilterContext context)
    {
        if (document.Info is { } info)
        {
            info.Title = Normalize(info.Title);
            info.Description = Normalize(info.Description);
            info.Summary = Normalize(info.Summary);
        }

        foreach (var tag in document.Tags ?? Enumerable.Empty<OpenApiTag>())
        {
            if (tag is OpenApiTag concrete)
            {
                concrete.Description = Normalize(concrete.Description);
            }
        }

        foreach (var scheme in document.Components?.SecuritySchemes?.Values ?? [])
        {
            if (scheme is OpenApiSecurityScheme concrete)
            {
                concrete.Description = Normalize(concrete.Description);
            }
        }

        foreach (var pathItem in document.Paths.Values)
        {
            if (pathItem is OpenApiPathItem concrete)
            {
                concrete.Summary = Normalize(concrete.Summary);
                concrete.Description = Normalize(concrete.Description);
            }

            foreach (var operation in pathItem.Operations?.Values ?? Enumerable.Empty<OpenApiOperation>())
            {
                Apply(operation);
            }
        }

        // Schemas are walked with a seen-set: a $ref'd schema is shared between the operations that
        // use it, and a self-referencing one would otherwise recurse forever.
        var seen = new HashSet<IOpenApiSchema>();

        foreach (var schema in document.Components?.Schemas?.Values ?? [])
        {
            Apply(schema, seen);
        }
    }

    private static void Apply(OpenApiOperation operation)
    {
        operation.Summary = Normalize(operation.Summary);
        operation.Description = Normalize(operation.Description);

        foreach (var parameter in operation.Parameters ?? [])
        {
            if (parameter is OpenApiParameter concrete)
            {
                concrete.Description = Normalize(concrete.Description);
            }
        }

        if (operation.RequestBody is OpenApiRequestBody requestBody)
        {
            requestBody.Description = Normalize(requestBody.Description);
        }

        foreach (var response in operation.Responses?.Values ?? Enumerable.Empty<IOpenApiResponse>())
        {
            if (response is OpenApiResponse concrete)
            {
                concrete.Description = Normalize(concrete.Description);
            }
        }
    }

    private static void Apply(IOpenApiSchema schema, HashSet<IOpenApiSchema> seen)
    {
        if (!seen.Add(schema))
        {
            return;
        }

        if (schema is OpenApiSchema concrete)
        {
            concrete.Title = Normalize(concrete.Title);
            concrete.Description = Normalize(concrete.Description);
        }

        foreach (var property in schema.Properties?.Values ?? [])
        {
            Apply(property, seen);
        }

        if (schema.Items is { } items)
        {
            Apply(items, seen);
        }

        foreach (var composed in (schema.AllOf ?? []).Concat(schema.AnyOf ?? []).Concat(schema.OneOf ?? []))
        {
            Apply(composed, seen);
        }
    }

    private static string? Normalize(string? text) =>
        text?.ReplaceLineEndings("\n");
}
