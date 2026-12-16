using ArturRios.Moneta.WebApi.Controllers;
using ArturRios.Moneta.WebApi.Documentation;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.Swagger;

namespace ArturRios.Moneta.OpenApiGen;

/// <summary>
///     Writes docs/openapi/moneta.json, the document moneta-ui's client is generated from and moneta-docs publishes.
/// </summary>
/// <remarks>
///     It reflects over the Web API's controllers, the same ApiExplorer metadata a running instance exposes, without
///     starting the Web API: no database, settings or port, so it runs on a clean checkout and in CI. It applies the
///     same <see cref="SwaggerConfiguration.Configure" /> the running API does, so the two documents describe the
///     same operations. Run it through scripts/openapi.py.
/// </remarks>
public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        var outputPath = args.Length > 0 ? args[0] : Path.Combine("docs", "openapi", "moneta.json");

        var builder = WebApplication.CreateBuilder();

        // The controllers are only reflected over, never constructed, so none of their dependencies is registered.
        builder.Services.AddControllers().AddApplicationPart(typeof(AboutController).Assembly);
        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddSwaggerGen(SwaggerConfiguration.Configure);

        var app = builder.Build();

        app.MapControllers();

        var provider = app.Services.GetRequiredService<IAsyncSwaggerProvider>();
        var document = await provider.GetSwaggerAsync(SwaggerConfiguration.DocumentName);

        var fullPath = Path.GetFullPath(outputPath);

        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);

        await using (var stream = File.Create(fullPath))
        {
            await document.SerializeAsJsonAsync(stream, SwaggerConfiguration.SpecVersion);
        }

        var operations = document.Paths.Sum(path => path.Value.Operations?.Count ?? 0);

        Console.WriteLine($"Wrote {operations} operations across {document.Paths.Count} paths to {fullPath}");

        return 0;
    }
}
