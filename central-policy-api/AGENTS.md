# Central Policy API

> **Template:** `guidelines-for-guidelines@v2.1.0`
> **Repository owner:** Project Maintainers
> **Sections:** docs
> **Last updated by:** Copilot

## Purpose

ASP.NET Core API that accepts observations from the Windows Endpoint Agent,
stores them in SQL Server, evaluates deterministic policy drift, and serves
an operator dashboard. A guarded AI advisory pilot and an explicitly approved,
allowlisted Windows service remediation workflow are also implemented.

## Safety

- Never commit tokens, connection strings containing passwords, certificates,
  or production hostnames.
- The API must never execute PowerShell. It may issue only the reviewed,
  one-time, allowlisted Windows service remediation commands described in the
  remediation workflow documentation.
- Do not infer that an HTTP `GET` is read-only. The role-aware source removes
  stale-claim reconciliation from dashboard GET handlers, but an older deployed
  build may still write through `attributes` or `remediation-drifts`. Verify the
  deployed version before using either route for read-only diagnostics.
- Keep the ingestion endpoint authenticated and HTTPS-protected in deployment.
- Do not enable automatic database creation in production.

## Runtime and validation

- Target runtime: .NET 8.
- Restore and build: `dotnet restore && dotnet build`.
- Tests: `dotnet test`.
- Local development without SQL Server uses the API contract tests only.

## Repository map

| Path | Purpose |
|------|---------|
| `src/CentralPolicy.Api` | API, contracts, persistence |
| `tests/CentralPolicy.Api.Tests` | API contract tests |
| `database` | SQL Server schema and attribute-policy migration scripts |
| `docs` | Architecture and deployment notes |

> Before changing the IIS deployment, read
> [`docs/runbooks/deploy-iis.md`](docs/runbooks/deploy-iis.md).

> Before changing SQL Server certificate, private-key permissions, encryption,
> or service state, read
> [`docs/runbooks/configure-sql-tls.md`](docs/runbooks/configure-sql-tls.md).

> For project history, open work, and cross-machine setup, read
> [`docs/05-project-history-and-handoff.md`](docs/05-project-history-and-handoff.md).

## [Docs] Documentation structure

> **Source:** `guidelines-for-guidelines@v2.1.0`, `sections/docs@v2.1`
> **Section version:** v2.1
> **Requires:** —

- Documentation must be written in English.
- `docs/README.md` is the documentation index and status source.
- Document status must match the corresponding row in `docs/README.md`.
- Operational procedures belong in `docs/runbooks/` and must be linked from
  both `README.md` and this file.
- The database retention procedure is documented in
  [`docs/runbooks/observation-retention.md`](docs/runbooks/observation-retention.md).
- API examples must use placeholders such as `<API_HOST>` and `<TOKEN>`.
- Do not store tokens, passwords, private keys, production connection strings,
  or user-specific local paths in documentation.
