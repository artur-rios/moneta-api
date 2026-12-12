# Contributing

How work reaches this repository. The process across Moneta's repositories, its issue statuses and stage gates, is
the [Development Workflow Document](https://git.techcraftsmen.net/artur-rios/moneta-docs/src/branch/develop/docs/requirements/Development%20Workflow%20Document.md);
how tests are written is the
[Testing Specification Document](https://git.techcraftsmen.net/artur-rios/moneta-docs/src/branch/develop/docs/requirements/Testing%20Specification%20Document.md).

## Prerequisites

- The .NET 10 SDK (`global.json`).
- Docker, for the functional tests (Testcontainers starts PostgreSQL) and the image.
- Python 3, for `scripts/` (the coverage gate, the vulnerability scan and the OpenAPI document; standard library
  only).

## Project structure

```
src/
├── Domain/ArturRios.Moneta.Domain                     entities, enums
├── Application/ArturRios.Moneta.Command               commands and their handlers
├── Application/ArturRios.Moneta.Query                 queries, their handlers, the health report
├── Application/ArturRios.Moneta.Shared                contracts shared by the layers: identity, email, payments,
│                                                      scheduling, rate limits, secrets
├── Infrastructure/ArturRios.Moneta.Data               EF Core: AppDbContext, maps, migrations
├── Infrastructure/ArturRios.Moneta.Infrastructure     settings, Heimdall and Hermes clients, secrets, the gateways'
│                                                      registration, the scheduler, health checks
└── Presentation/ArturRios.Moneta.WebApi               startup, controllers, authentication, metrics, OpenAPI
tests/                                                 one test project per source project
tools/ArturRios.Moneta.OpenApiGen                      writes docs/openapi/moneta.json (scripts/openapi.py)
```

## Build, format and test

```bash
cd src
dotnet build ArturRios.Moneta.sln
dotnet format ArturRios.Moneta.sln --exclude-diagnostics CS8618      # what the test check verifies
dotnet test ArturRios.Moneta.sln --filter "Category=Unit"
dotnet test ArturRios.Moneta.sln --filter "Category=Functional"
```

- Write the failing test first, then the code.
- Name tests `GivenX_WhenY_ThenZ`, with `// Arrange`, `// Act` and `// Assert`.
- Mark every test `[UnitFact]`/`[UnitTheory]` or `[FunctionalFact]`/`[FunctionalTheory]` (ArturRios.Util.Test), so
  it has a Category: the test check fails on a test without one.
- Functional tests run the whole API in memory (`WebApiHost<Program>`) against a real PostgreSQL and fake Heimdall
  and Hermes servers. They configure the API through environment variables, so they share one collection and run
  one class at a time.

### The OpenAPI document

`docs/openapi/moneta.json` is committed: moneta-ui generates its API client from it and moneta-docs publishes it.
After changing a controller or a type it answers, rewrite it with `python3 scripts/openapi.py` and commit the result
in the same pull request. The `check` check fails when it is out of date.

### Coverage

`python3 scripts/coverage.py` runs the suites with coverage and writes the HTML report to `docs/coverage-report`
(ignored by git). It needs ReportGenerator (`dotnet tool install --global dotnet-reportgenerator-globaltool`). The
build fails under 90% merged line coverage, in CI and locally alike.

## Migrations

The schema is EF Core's, with snake_case names. After changing an entity or its map:

```bash
cd src
MONETA_DATA_CONNECTIONSTRING="Host=localhost;Database=moneta;Username=placeholder" \
  dotnet ef migrations add <Name> \
  --project Infrastructure/ArturRios.Moneta.Data \
  --startup-project Infrastructure/ArturRios.Moneta.Data \
  --output-dir Migrations
```

Nothing connects to that connection string. `dotnet tool restore` installs the pinned `dotnet-ef`. The test check
fails when the model has changes no migration holds. The API applies migrations with `--migrate`, which the
image's entrypoint runs before it starts.

## Branches and pull requests

```
feature/<name> ─┐
fix/<name> ─────┴─▶ develop ──▶ release/x.y.z ──▶ main  (tag vx.y.z)
```

- `develop` and `main` are protected. Work branches from `develop` as `feature/uc-##-use-case-name`,
  `feature/<topic>` or `fix/<topic>`, and arrives through a pull request into `develop`.
- A pull request says what changes and why, how it was tested, and what the owner must do after merging.
- Jenkins runs every check of `yggdrasil.yml` and posts it as a commit status.
- The owner reviews and merges with a merge commit. A pull request that changes `yggdrasil.yml` is merged by the
  owner.
- Every use case has one issue, in moneta-docs, which holds the backlog. Its pull request here references it
  (`artur-rios/moneta-docs#<n>`); the owner closes it once every pull request of the use case is merged.

## Commits and the changelog

- Commit messages are lowercase [Conventional Commits](https://www.conventionalcommits.org/) (`feat`, `fix`,
  `docs`, `chore`, `build`, `test`, `refactor`).
- The subject is at most 50 characters in the imperative, followed by a blank line and a body wrapped at 72 that
  says why.
- Every change a client or an operator would notice goes under `## [Unreleased]` in [CHANGELOG.md](CHANGELOG.md),
  in the pull request that makes it.

## Versioning and releases

The API follows [Semantic Versioning](https://semver.org/spec/v2.0.0.html). Its public surface is the App API's and
the webhooks' HTTP contract, its configuration and its database.

- Major: a change that breaks it.
- Minor: a backwards-compatible addition.
- Patch: a fix.

The version is `<Version>` in `Directory.Build.shared.props`, which `GET /api/about` reports.

1. On `develop`, through a normal pull request, rename `## [Unreleased]` to `## [x.y.z] - <yyyy-mm-dd>` above a
   fresh `## [Unreleased]`, and set `<Version>` to match. `AboutControllerTests` fails when the two differ.
2. Push `release/x.y.z` from `develop`. Jenkins deploys it to homologation.
3. Open its pull request into `main`.
4. With every check green, Jenkins waits for the owner's approval, deploys to production, merges and tags `vx.y.z`.

Releases, merges into `main` and tags are never made by hand.
