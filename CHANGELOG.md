# Changelog

All notable changes to this project are documented here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and the project uses
[Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added

- The API's foundation (moneta-docs#1): the solution, its configuration with `--validate-configuration`,
  `--migrate` and `--rotate-secrets`, and PostgreSQL through EF Core.
- Stored secrets encrypted with AES-GCM under a versioned key, re-encrypted by `--rotate-secrets`.
- Authentication per surface: API keys on the App API (`/api/v1/`), Heimdall's and customer sessions' tokens on
  the UI API (`/api/`); the webhooks (`/webhooks/`) anonymous.
- Clients for Heimdall and Hermes, and the payment companies' gateways (Stripe).
- Rate limits for the anonymous endpoints, per address and per target.
- A scheduler running the scheduled work every interval.
- `GET /healthcheck`, `GET /api/about`, and `/metrics` and `/internal/health` on the private metrics port; the
  detailed report also lists its checks as `services`, the form yggdrasil's status API reads.
- Structured JSON logs that keep tokens, links and secrets out.
- The OpenAPI document, committed as `docs/openapi/moneta.json` and served by Swagger in Local and Development.
- The Docker image, and the `test`, `docker` and `check` CI checks.
- The OpenAPI document copied into moneta-docs' API reference on every push to `main`.
