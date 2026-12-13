using System.Security.Cryptography;
using ArturRios.Jwt;
using Npgsql;
using Testcontainers.PostgreSql;

namespace ArturRios.Moneta.WebApi.Tests.Support;

/// <summary>
///     What every functional test shares: a real PostgreSQL in a container, migrated through the server's own
///     <c>--migrate</c>, fake Heimdall and Hermes on local ports, a temporary log directory, and the environment the server reads its settings from. Test values
///     only; none is used anywhere else.
/// </summary>
public sealed class FunctionalFixture : IAsyncLifetime
{
    /// <summary>The master key the functional tests encrypt under: 32 bytes of 7, in base64.</summary>
    public static readonly string SecretsKey = Convert.ToBase64String(Enumerable.Repeat((byte)7, 32).ToArray());

    /// <summary>
    ///     The major version yggdrasil's stacks run in production, pinned by digest. Durability is off: nothing in it
    ///     outlives the container.
    /// </summary>
    private const string PostgresImage =
        "postgres:19-alpine@sha256:cac45fb483caee3668946088a1c0532db89d5285c28dbfeac889b4068296e06f";

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder(PostgresImage)
        .WithCommand("-c", "fsync=off", "-c", "synchronous_commit=off", "-c", "full_page_writes=off")
        .Build();

    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"moneta-functional-{Guid.NewGuid():N}");

    public FakeService Heimdall { get; } = new();

    /// <summary>Heimdall's signing key, whose public half the fake Heimdall publishes: <see cref="IssueToken" /> signs with it.</summary>
    private readonly ECDsa _signingKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    private JwtKey? _jwtKey;

    public const string ScopeId = "5f1e2d3c-4b5a-4968-8776-a5b4c3d2e1f0";
    public const string TokenIssuer = "heimdall-functional-tests";
    public const string TokenAudience = "heimdall-functional-tests-persons";

    public FakeService Hermes { get; } = new();

    public string LogDirectory => Path.Combine(_directory, "logs");

    public string ConnectionString { get; private set; } = string.Empty;

    /// <summary>The settings every test starts from: the scheduler and metrics off, every required setting set.</summary>
    public IReadOnlyDictionary<string, string?> Environment { get; private set; } = new Dictionary<string, string?>();

    public async ValueTask InitializeAsync()
    {
        Directory.CreateDirectory(_directory);

        await _postgres.StartAsync();
        await Heimdall.StartAsync();
        _jwtKey = JwtKey.FromEcPrivateKeyPem(_signingKey.ExportPkcs8PrivateKeyPem());
        var jwks = JwksDocument.From([_jwtKey.ToPublicKey()]);
        Heimdall.AnswerAlways("GET /.well-known/jwks.json", _ => new FakeAnswer(200, jwks));
        await Hermes.StartAsync();

        ConnectionString = new NpgsqlConnectionStringBuilder(_postgres.GetConnectionString()) { Database = "moneta" }
            .ConnectionString;

        Environment = new Dictionary<string, string?>
        {
            ["MONETA_DATA_CONNECTIONSTRING"] = ConnectionString,
            ["MONETA_DATA_DATABASETYPE"] = "PostgreSql",
            ["MONETA_SECRETS_KEY"] = SecretsKey,
            ["MONETA_SECRETS_KEY_VERSION"] = "1",
            ["MONETA_HEIMDALL_BASE_URL"] = Heimdall.BaseUrl.ToString(),
            ["MONETA_HEIMDALL_SCOPE_ID"] = ScopeId,
            ["MONETA_HEIMDALL_JWKS_URL"] = new Uri(Heimdall.BaseUrl, ".well-known/jwks.json").ToString(),
            ["MONETA_HEIMDALL_TOKEN_ISSUER"] = TokenIssuer,
            ["MONETA_HEIMDALL_TOKEN_AUDIENCE"] = TokenAudience,
            ["MONETA_HEIMDALL_APPLICATION_ID"] = "0a1b2c3d-4e5f-4a6b-8c7d-9e0f1a2b3c4d",
            ["MONETA_HEIMDALL_APPLICATION_SECRET"] = "functional-tests-application-secret",
            ["MONETA_CUSTOMER_SESSION_SIGNING_KEY"] = "functional-tests-customer-session-signing-key",
            ["MONETA_HERMES_BASE_URL"] = Hermes.BaseUrl.ToString(),
            ["MONETA_HERMES_API_KEY"] = "functional-tests-hermes-api-key",
            ["MONETA_EMAIL_FROM_ADDRESS"] = "billing@moneta.functional.test",
            ["MONETA_UI_BASE_URL"] = "https://moneta.functional.test/",
            ["MONETA_API_PUBLIC_URL"] = "https://moneta-api.functional.test/",
            ["MONETA_SCHEDULER_ENABLED"] = "false",
            ["MONETA_METRICS_PORT"] = "0",
            ["MONETA_LOG_PATH"] = LogDirectory
        };

        foreach (var (name, value) in Environment)
        {
            System.Environment.SetEnvironmentVariable(name, value);
        }

        var output = new StringWriter();
        var error = new StringWriter();

        if (Program.Run([Program.MigrateFlag], output, error) != 0)
        {
            throw new InvalidOperationException($"The migrations failed: {error}");
        }
    }

    /// <summary>
    ///     A person token as Heimdall signs it: a User of Moneta's scope (a member), or a Scope Admin owning it (the
    ///     platform admin); <paramref name="scopeId" /> moves either to another scope.
    /// </summary>
    public string IssueToken(Guid identityId, bool platformAdmin = false, string scopeId = ScopeId)
    {
        var claims = new Dictionary<string, string> { ["id"] = identityId.ToString(), ["name"] = "Ada" };

        if (platformAdmin)
        {
            claims["role"] = "2";
            claims["ownedScopeIds"] = scopeId;
        }
        else
        {
            claims["role"] = "3";
            claims["scopeId"] = scopeId;
        }

        return new JwtHandler(TimeProvider.System).CreateToken(
            new JwtConfiguration(3600, TokenIssuer, TokenAudience, string.Empty, claims)
            {
                Algorithm = JwtAlgorithms.ES256,
                Keys = [_jwtKey!],
                SigningKeyId = _jwtKey!.Id
            });
    }

    public async ValueTask DisposeAsync()
    {
        _signingKey.Dispose();
        foreach (var name in Environment.Keys)
        {
            System.Environment.SetEnvironmentVariable(name, null);
        }

        await Heimdall.DisposeAsync();
        await Hermes.DisposeAsync();
        await _postgres.DisposeAsync();

        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }
}

[CollectionDefinition(Name)]
public sealed class FunctionalCollection : ICollectionFixture<FunctionalFixture>
{
    /// <summary>
    ///     One collection, so the tests run one after another: they share the process environment the server reads its
    ///     settings from.
    /// </summary>
    public const string Name = "Functional";
}
