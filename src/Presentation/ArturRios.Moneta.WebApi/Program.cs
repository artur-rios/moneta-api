using ArturRios.Configuration.Loaders;
using ArturRios.Moneta.Data.Configuration;
using ArturRios.Moneta.Infrastructure.Configuration;
using ArturRios.Moneta.Infrastructure.Secrets;
using ArturRios.Moneta.Shared.Secrets;
using ArturRios.Util.WebApi.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace ArturRios.Moneta.WebApi;

/// <summary>
///     The server's entry point. Besides serving, it has three modes for operators (IR-04, IR-08), each of which does its
///     one thing and exits:
///     <list type="bullet">
///         <item><c>--migrate</c> applies the database migrations; the container's entrypoint runs it first.</item>
///         <item>
///             <c>--rotate-secrets</c> re-encrypts every stored secret under the current master key (IR-08). Exits 0
///             when none remains under an older version, so the previous key can be retired; 1 otherwise.
///         </item>
///         <item>
///             <c>--validate-configuration</c> checks the settings and lists every one that is missing or wrong,
///             by name, never by value. Exits 0 when the server would start, 1 when it would refuse to.
///         </item>
///     </list>
///     A normal start refuses to run, with the same list, when a setting is missing or wrong.
/// </summary>
public class Program
{
    public const string MigrateFlag = "--migrate";
    public const string ValidateConfigurationFlag = "--validate-configuration";
    public const string RotateSecretsFlag = "--rotate-secrets";

    public static int Main(string[] args) => Run(args, Console.Out, Console.Error);

    /// <summary>Runs the mode <paramref name="args" /> asks for, writing what operators read to the two writers.</summary>
    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        var migrate = args.Contains(MigrateFlag, StringComparer.Ordinal);
        var validate = args.Contains(ValidateConfigurationFlag, StringComparer.Ordinal);
        var rotate = args.Contains(RotateSecretsFlag, StringComparer.Ordinal);
        var hostArgs = args.Where(arg => arg is not MigrateFlag and not ValidateConfigurationFlag
            and not RotateSecretsFlag).ToArray();

        // Before anything reads a setting, so the .env file of the environment fills in what the process
        // environment leaves unset, in every mode alike.
        LoadEnvironmentFiles(hostArgs);

        if (validate)
        {
            return ValidateConfiguration(output, error);
        }

        if (migrate)
        {
            return Migrate(output, error);
        }

        if (rotate)
        {
            return RotateSecrets(hostArgs, output, error);
        }

        try
        {
            new Startup(hostArgs).CreateApplication().Run();

            return 0;
        }
        catch (InvalidConfigurationException exception)
        {
            WriteProblems(error, exception.Problems);

            return 1;
        }
    }

    private static int ValidateConfiguration(TextWriter output, TextWriter error)
    {
        var settings = ServerSettings.FromEnvironment();

        if (!settings.IsValid)
        {
            WriteProblems(error, settings.Problems);

            return 1;
        }

        output.WriteLine("The configuration is valid.");

        return 0;
    }

    private static int Migrate(TextWriter output, TextWriter error)
    {
        var reader = SettingsReader.FromEnvironment();
        var database = DatabaseSettings.Read(reader);

        if (reader.Problems.Count > 0)
        {
            WriteProblems(error, reader.Problems);

            return 1;
        }

        try
        {
            using var context = DesignTimeDbContextFactory.Create(database.ConnectionString);
            var pending = context.Database.GetPendingMigrations().ToList();

            context.Database.Migrate();

            output.WriteLine(pending.Count == 0
                ? "The database is up to date; no migration to apply."
                : $"Applied {pending.Count} migration(s): {string.Join(", ", pending)}.");

            return 0;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // The exception's type alone: a driver's message can quote the connection string's keywords, and
            // the operator has the database's own log for the rest.
            error.WriteLine($"Could not apply the migrations: {exception.GetType().Name}.");

            return 1;
        }
    }

    /// <summary>
    ///     Builds the server, without serving, so every stored secret set the use cases register is rotated, then
    ///     reports the counts. Values, encrypted or not, are never written.
    /// </summary>
    private static int RotateSecrets(string[] hostArgs, TextWriter output, TextWriter error)
    {
        WebApplication app;

        try
        {
            app = new Startup(hostArgs).CreateApplication();
        }
        catch (InvalidConfigurationException exception)
        {
            WriteProblems(error, exception.Problems);

            return 1;
        }

        using (app)
        {
            try
            {
                using var scope = app.Services.CreateScope();
                var rotation = scope.ServiceProvider.GetRequiredService<SecretRotation>();
                var version = scope.ServiceProvider.GetRequiredService<ISecretProtector>().CurrentVersion;
                var report = rotation.RunAsync(CancellationToken.None).GetAwaiter().GetResult();

                output.WriteLine($"Re-encrypted {report.ReEncrypted} secret(s) under key version {version}; " +
                                 $"{report.Remaining} remain under older versions.");

                return report.Remaining == 0 ? 0 : 1;
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                error.WriteLine($"Could not rotate the secrets: {exception.GetType().Name}.");

                return 1;
            }
        }
    }

    private static void WriteProblems(TextWriter error, IEnumerable<string> problems)
    {
        error.WriteLine("The configuration is invalid; the server will not start:");

        foreach (var problem in problems)
        {
            error.WriteLine($"  - {problem}");
        }
    }

    /// <summary>
    ///     Loads <c>Environments/.env.&lt;environment&gt;</c>, falling back to <c>.env.local</c>, without replacing a
    ///     variable the process already has: the loader <c>WebApiStartup</c> runs too, run earlier so the
    ///     operator modes and the logger see the same settings the server does.
    /// </summary>
    private static void LoadEnvironmentFiles(string[] args)
    {
        var parameters = new WebApiParameters(args);

        var environment = FirstSet(parameters.EnvironmentName,
            Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT"),
            Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT")) ?? "Production";

        new ConfigurationLoader(environment, logger: NullLogger<ConfigurationLoader>.Instance).LoadEnvironment();
    }

    private static string? FirstSet(params string?[] values) => values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
}
