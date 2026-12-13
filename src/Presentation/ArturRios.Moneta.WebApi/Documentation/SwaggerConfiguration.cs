using ArturRios.Moneta.WebApi.Security;
using ArturRios.Util.WebApi.Security.Attributes;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.Swagger;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace ArturRios.Moneta.WebApi.Documentation;

/// <summary>
///     The OpenAPI document (IR-13): its description, its two security schemes and the per-operation documentation.
/// </summary>
/// <remarks>
///     Applied in two places, which is why it lives here rather than in either. <c>Startup</c> hands it to
///     Util.WebApi as the Swagger generator's configuration, in the environments that serve Swagger, and
///     tools/ArturRios.Moneta.OpenApiGen applies it to write docs/openapi/moneta.json, the document
///     <c>moneta-ui</c>'s client is generated from and <c>moneta-docs</c> publishes. One definition, so the two
///     cannot describe the same endpoint differently.
/// </remarks>
public static class SwaggerConfiguration
{
    /// <summary>The document's name, served at <c>/swagger/v1/swagger.json</c>.</summary>
    public const string DocumentName = "v1";

    /// <summary>
    ///     3.1 rather than Swashbuckle's 3.0: 3.1 spells null as JSON Schema does, so a nullable reference reads as
    ///     nullable to the client generator without a wrapper model.
    /// </summary>
    public const OpenApiSpecVersion SpecVersion = OpenApiSpecVersion.OpenApi3_1;

    /// <summary>The App API's scheme: an integration's API key, as a bearer token.</summary>
    public const string ApiKeyScheme = "ApiKey";

    /// <summary>The UI API's scheme: Heimdall's token for a member or the platform admin, or a customer session's.</summary>
    public const string UiTokenScheme = "UiToken";

    /// <summary>
    ///     The running API's document is served in <see cref="SpecVersion" />: the middleware's option, which
    ///     Util.WebApi reads from the container.
    /// </summary>
    public static void ConfigureEndpoint(SwaggerOptions options) => options.OpenApiVersion = SpecVersion;

    public static void Configure(SwaggerGenOptions options)
    {
        options.SwaggerDoc(DocumentName, new OpenApiInfo
        {
            Title = "Moneta API",
            Version = "v1",
            Description =
                "Card and Pix payments, subscriptions and invoices for small sellers.\n\n"
                + "Three surfaces, each authenticated its own way: the **App API** under `/api/v1/`, for a "
                + "seller's apps, with an integration's API key; the **UI API** under the rest of `/api/`, for "
                + "Moneta's web app, with a Heimdall token or a customer session's; and the payment companies' "
                + "**webhooks** under `/webhooks/`, which verify each notification themselves.",
            License = new OpenApiLicense
            {
                Name = "Artur Rios Attribution License",
                Url = new Uri("https://github.com/artur-rios/moneta-api/blob/main/LICENSE")
            }
        });

        options.SwaggerGeneratorOptions.SecuritySchemes[ApiKeyScheme] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            Description = "An integration's API key, on the App API (/api/v1/) only."
        };
        options.SwaggerGeneratorOptions.SecuritySchemes[UiTokenScheme] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            Description = "Heimdall's token, or a customer session's, on the UI API (/api/ outside /api/v1/) only."
        };

        // The controllers' XML documentation is what makes the document worth reading: a missing file fails.
        var xmlPath = Path.Combine(AppContext.BaseDirectory,
            $"{typeof(SwaggerConfiguration).Assembly.GetName().Name}.xml");

        if (!File.Exists(xmlPath))
        {
            throw new FileNotFoundException(
                $"The Web API's XML documentation file was not found at {xmlPath}. It is produced by "
                + "<GenerateDocumentationFile> in ArturRios.Moneta.WebApi.csproj.", xmlPath);
        }

        options.IncludeXmlComments(xmlPath);

        options.RequestBodyFilter<RequiredRequestBodyFilter>();
        options.OperationFilter<ResponseMediaTypeFilter>();
        options.SchemaFilter<NullableReferencePropertySchemaFilter>();
        // After IncludeXmlComments, whose filter writes the descriptions this one takes back off.
        options.SchemaFilter<ReferenceDescriptionSchemaFilter>();
        options.DocumentFilter<SecurityDocumentFilter>();
        // Last: it normalises text the filters above write.
        options.DocumentFilter<LineEndingDocumentFilter>();
        options.CustomOperationIds(description =>
            description.ActionDescriptor is ControllerActionDescriptor action
                ? $"{action.ControllerName}_{action.ActionName}"
                : null);
    }
}

/// <summary>
///     Marks each operation with the one scheme its surface accepts, or none when it is anonymous. Moneta's
///     authentication is Util.WebApi's, which Swashbuckle does not see, so without this every operation would be
///     documented as open.
/// </summary>
/// <remarks>
///     A document filter rather than an operation filter: a requirement references a scheme, and the reference only
///     serializes once bound to the document that defines it.
/// </remarks>
public sealed class SecurityDocumentFilter : IDocumentFilter
{
    /// <summary>The scheme an operation at <paramref name="path" /> takes, or <see langword="null" /> for none.</summary>
    public static string? SchemeFor(string path, bool anonymous) =>
        anonymous
            ? null
            : ApiSurfaces.Of(new PathString(path)) switch
            {
                ApiSurface.AppApi => SwaggerConfiguration.ApiKeyScheme,
                ApiSurface.UiApi => SwaggerConfiguration.UiTokenScheme,
                _ => null
            };

    public void Apply(OpenApiDocument document, DocumentFilterContext context)
    {
        var anonymous = context.ApiDescriptions
            .Where(description => description.ActionDescriptor is ControllerActionDescriptor)
            .ToDictionary(
                description =>
                {
                    var action = (ControllerActionDescriptor)description.ActionDescriptor;

                    return $"{action.ControllerName}_{action.ActionName}";
                },
                description =>
                {
                    var method = ((ControllerActionDescriptor)description.ActionDescriptor).MethodInfo;

                    return method.GetCustomAttributes(inherit: true)
                        .Concat(method.DeclaringType?.GetCustomAttributes(inherit: true) ?? [])
                        .OfType<AllowAnonymousAttribute>()
                        .Any();
                });

        foreach (var (path, item) in document.Paths)
        {
            foreach (var operation in item.Operations?.Values ?? Enumerable.Empty<OpenApiOperation>())
            {
                var isAnonymous = operation.OperationId is not null
                                  && anonymous.TryGetValue(operation.OperationId, out var flag) && flag;

                // An empty list, not an absent one, says "no token" explicitly.
                operation.Security = SchemeFor(path, isAnonymous) is { } scheme
                    ? [new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference(scheme, document)] = [] }]
                    : [];
            }
        }
    }
}
