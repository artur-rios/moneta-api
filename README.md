# Moneta API

The back end of [Moneta](https://git.techcraftsmen.net/artur-rios/moneta-docs): card and Pix payments, subscriptions
and invoices for small sellers, through each seller's own account with the payment companies. It serves three
surfaces: the **App API** (`/api/v1/`) for the sellers' apps, the **UI API** (the rest of `/api/`) for
[moneta-ui](https://git.techcraftsmen.net/artur-rios/moneta-ui), and the payment companies' **webhooks**
(`/webhooks/`).

The requirements, use cases and operations of the whole product live in
[moneta-docs](https://git.techcraftsmen.net/artur-rios/moneta-docs/src/branch/develop/docs/requirements); this repository's part is the API.

- .NET 10 and ASP.NET Core, layered as Domain, Application (Command, Query, Shared), Infrastructure (Data,
  Infrastructure) and Presentation (WebApi), on the `ArturRios.*` libraries.
- PostgreSQL through EF Core, snake_case names. Stored secrets are encrypted with AES-GCM under a versioned key.
- Heimdall for members' and the platform admin's identities, Hermes for email, and the payment companies through
  the `ArturRios.Billing` gateways (Stripe first).

## Endpoints

| Endpoint | Port | Who | What |
| --- | --- | --- | --- |
| `GET /healthcheck` | 8080 | Anyone | `{"status":…,"checks":{"database":…,"secrets":…}}`: `200` when both answer, `503` when one does not |
| `GET /api/about` | 8080 | Anyone | `{"version":"x.y.z"}` |
| `/api/v1/…` | 8080 | A seller's app | The App API, with an integration's API key as a bearer token |
| `/api/…` | 8080 | moneta-ui | The UI API, with Heimdall's token (a member, or the platform admin) or a customer session's |
| `/webhooks/…` | 8080 | Payment companies | Their notifications, verified by each handler |
| `GET /metrics` | 9464 | Prometheus | Prometheus text format |
| `GET /internal/health` | 9464 | Monitoring | Every check with its duration: the database, the secrets key, the scheduler, Heimdall and Hermes. A stalled scheduler is `Unhealthy`; Heimdall or Hermes down is `Degraded` |

Each surface accepts its own credential only: a member's token never opens the App API, and an API key never opens
the UI API. The metrics port is told apart by the connection's local port, never by a header, and is never
published. Swagger UI is served at `/swagger` in the Local and Development environments; the same document is
committed as [docs/openapi/moneta.json](docs/openapi/moneta.json).

## Configuration

The API reads `Environments/.env.<environment>` next to its assembly and the process environment, which wins
(§3 of the [Operations & Infrastructure Document](https://git.techcraftsmen.net/artur-rios/moneta-docs/src/branch/develop/docs/requirements/Operations%20%26%20Infrastructure%20Document.md)). Secrets
come only from the host's protected environment, never from a committed file. A normal start refuses to run while
a setting is missing or wrong, and says which, never its value.

```bash
dotnet ArturRios.Moneta.WebApi.dll --validate-configuration   # exit 0, or 1 with the list of problems
dotnet ArturRios.Moneta.WebApi.dll --migrate                  # apply the migrations and exit
dotnet ArturRios.Moneta.WebApi.dll --rotate-secrets           # re-encrypt the stored secrets under the current key
```

| Concern | Keys | Default |
| --- | --- | --- |
| Database | `MONETA_DATA_CONNECTIONSTRING` (secret), `MONETA_DATA_DATABASETYPE` | required; `PostgreSql` |
| Secrets at rest | `MONETA_SECRETS_KEY` (secret, 256 bits in base64), `MONETA_SECRETS_KEY_VERSION`, `MONETA_SECRETS_KEY_PREVIOUS`, `MONETA_SECRETS_KEY_PREVIOUS_VERSION` | the first two required; the previous pair only during a rotation |
| Heimdall | `MONETA_HEIMDALL_BASE_URL`, `MONETA_HEIMDALL_SCOPE_ID`, `MONETA_HEIMDALL_JWKS_URL`, `MONETA_HEIMDALL_TOKEN_ISSUER`, `MONETA_HEIMDALL_TOKEN_AUDIENCE`, `MONETA_HEIMDALL_APPLICATION_ID`, `MONETA_HEIMDALL_APPLICATION_SECRET` (secret), `MONETA_HEIMDALL_CALLER_KEY` (secret) | required, but the caller key (optional, 32 characters at least) |
| Customer sessions | `MONETA_CUSTOMER_SESSION_SIGNING_KEY` (secret, 32 characters at least), `MONETA_CUSTOMER_SESSION_SIGNING_KEY_PREVIOUS` (secret), `MONETA_CUSTOMER_LINK_MINUTES`, `MONETA_CUSTOMER_SESSION_IDLE_MINUTES` | the key required; 15 and 30 minutes |
| Hermes | `MONETA_HERMES_BASE_URL`, `MONETA_HERMES_API_KEY` (secret) | required |
| Public addresses | `MONETA_UI_BASE_URL`, `MONETA_API_PUBLIC_URL` | required |
| Scheduler | `MONETA_SCHEDULER_ENABLED`, `MONETA_SCHEDULER_INTERVAL_SECONDS` | `true`, 60 |
| Billing timing | `MONETA_PIX_CHARGE_DAYS_AHEAD`, `MONETA_YEARLY_RENEWAL_REMINDER_DAYS` | 5, 7 |
| Outbound webhooks | `MONETA_WEBHOOK_TIMEOUT_SECONDS`, `MONETA_WEBHOOK_RETRY_HOURS` | 10, 72 |
| Idempotency | `MONETA_IDEMPOTENCY_RETENTION_HOURS` | 24 |
| Outbound HTTP | `MONETA_HTTP_TIMEOUT_SECONDS`, `MONETA_HTTP_MAX_RESPONSE_BYTES` | 10, 1 MiB |
| Rate limits | `MONETA_RATE_LIMIT_ADDRESS_PERMIT_LIMIT`, `…_ADDRESS_WINDOW_SECONDS`, `…_TARGET_PERMIT_LIMIT`, `…_TARGET_WINDOW_SECONDS` | 20 per 60 s per address, 5 per 300 s per target |
| Server | `MONETA_LOG_PATH`, `MONETA_LOG_RETENTION_DAYS`, `MONETA_METRICS_PORT` (`0` turns metrics off), `MONETA_CORS_ORIGINS`, `MONETA_TRUSTED_PROXIES`, `MONETA_CLOUDFLARE_PROXIED` | `logs`, 30, 9464, none, none, `false` |

`MONETA_CORS_ORIGINS` lists moneta-ui's origins, comma-separated. `MONETA_TRUSTED_PROXIES` lists the reverse
proxies, as addresses or networks (`10.0.0.0/8`), whose `X-Forwarded-For` the API believes: the rate limits count
the address it names. With none, the header is ignored. Set `MONETA_CLOUDFLARE_PROXIED=true` when Cloudflare's proxy
stands in front of them, so the visitor Cloudflare reports is counted rather than its edge address, which unrelated
visitors share.

Moneta's e-mails come from the sender of the Hermes client its API key belongs to: the address is set in Hermes.

### Rotating the secrets key

1. Generate a new 256-bit key (`openssl rand -base64 32`), and keep the old one.
2. Deploy with the new key as `MONETA_SECRETS_KEY` under a higher `MONETA_SECRETS_KEY_VERSION`, and the old pair as
   `MONETA_SECRETS_KEY_PREVIOUS` and `MONETA_SECRETS_KEY_PREVIOUS_VERSION`.
3. Run `--rotate-secrets`. It exits 0 when nothing remains under the old version, 1 while something does.
4. Remove the previous pair.

## Heimdall's Moneta scope (IR-22)

Members and the platform admin sign in through Heimdall, in one scope its administrator creates once in each
environment, with these settings. People never see Heimdall: they create their account, sign in and reset their
password on moneta-ui, and the email Heimdall still sends them comes from Moneta's sender.

| Setting | Value |
| --- | --- |
| Name | `Moneta` |
| Owner | The platform admin: Heimdall's Scope Admin owning the scope is Moneta's platform admin (BR-04) |
| Registration mode | `InviteOnly`: a seller's member joins by invitation |
| Invitation link base (`RegistrationInvitationUrl`) | Empty: Heimdall no longer mails Moneta's invitees, it gives Moneta the code (FR-AU-14) |
| Password-reset link base (`PasswordResetUrl`) | moneta-ui's reset page, `https://<moneta-ui host>/reset-password` (for example `https://moneta.techcraftsmen.net/reset-password`) |
| Sender (`senderName`, `senderAddress`) | `Moneta` at Moneta's address on the environment's mail domain, such as `moneta@techcraftsmen.net`. Only a Heimdall System Admin may set it, and the address must first be listed for Heimdall's client in Hermes (`SENDERS`) |

Its id goes into `MONETA_HEIMDALL_SCOPE_ID`. Moneta is then registered as an **application** of the scope, with a
secret: its id goes into `MONETA_HEIMDALL_APPLICATION_ID` and its secret into `MONETA_HEIMDALL_APPLICATION_SECRET`.
When an invitee creates their account (`POST /api/invitations/{token}/account`), the application asks Heimdall for a
registration code delivered to Moneta (`delivery: caller`, one hour) and spends it in the same request; the code is
never stored or logged. This needs the scope's owner to allow the application to send registration invitations
(IR-23, [heimdall-api#341](https://git.techcraftsmen.net/artur-rios/heimdall-api/issues/341), heimdall-api 8.4.0)
and caller delivery (heimdall-api 8.5.0, [heimdall-api#356](https://git.techcraftsmen.net/artur-rios/heimdall-api/pulls/356)).

A member's token is genuine when its ES256 signature checks out against the keys Heimdall publishes
(`MONETA_HEIMDALL_JWKS_URL`), and its issuer and audience are `MONETA_HEIMDALL_TOKEN_ISSUER` and
`MONETA_HEIMDALL_TOKEN_AUDIENCE`. A User of the scope is a member; the Scope Admin owning it is the platform admin;
anyone else is refused.

## Build and test

Requires the .NET 10 SDK (`global.json`) and, for the functional tests, Docker: they start PostgreSQL through
Testcontainers.

```bash
dotnet build src/ArturRios.Moneta.sln
dotnet test src/ArturRios.Moneta.sln --filter "Category=Unit"
dotnet test src/ArturRios.Moneta.sln --filter "Category=Functional"
```

To run it from source, put the settings in `src/Presentation/ArturRios.Moneta.WebApi/Environments/.env.local`
(ignored by git), then `dotnet run --project src/Presentation/ArturRios.Moneta.WebApi -- --migrate` once and
`dotnet run --project src/Presentation/ArturRios.Moneta.WebApi`.

CI (Jenkins, through `yggdrasil.yml`) runs three checks, which also run on a machine of your own:

- `test` (`ci/test.sh`): the helper scripts' tests, the vulnerability scan, `dotnet format`, the build, the
  pending-migrations check, every test, and the coverage report with its 90% merged line minimum
  (`scripts/coverage.py`).
- `docker` (`ci/docker.sh`): the image still builds.
- `check` (`ci/check.sh`): the committed OpenAPI document is the one the controllers describe
  (`scripts/openapi.py --check`; `python3 scripts/openapi.py` rewrites it).

The image runs as a non-root user on ports 8080 (the API) and 9464 (metrics), and applies its migrations before it
starts (`MONETA_RUN_MIGRATIONS=false` skips that). The production database's backup and restore:
[docs/operations/backup-and-restore.md](docs/operations/backup-and-restore.md).

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md) and [CHANGELOG.md](CHANGELOG.md).

## License

[Artur Rios Attribution License](LICENSE).
