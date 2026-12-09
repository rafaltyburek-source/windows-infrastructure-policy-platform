# Central Policy API

Central Policy API for observations collected by the Windows Endpoint Agent.
The API stores raw payloads, normalized check results, and audited one-time
Windows service remediation commands in SQL Server. A guarded advisory pilot
uses Semantic Kernel, vLLM, and Qwen; the model cannot approve or execute
changes, and automatic execution remains disabled.

## Requirements

- .NET 8 SDK
- Node.js 18 or newer for dashboard UI tests
- Python 3 available as `python3` for the local dashboard UI test server
- SQL Server 2019 or newer
- HTTPS certificate for deployment

## Configuration

Do not put a real token or password in `appsettings.json`. Configure values
through environment variables or the protected key-per-file directory:

```powershell
$env:ConnectionStrings__PolicyDatabase = "Server=<SQL-SERVER>;Database=CentralPolicy;Trusted_Connection=True;"
$env:CentralPolicy__AgentToken = "<TOKEN>"
$env:CentralPolicy__Dashboard__AccessMode = "LegacyAllowlist"
$env:CentralPolicy__Dashboard__AllowedUsers = "<DOMAIN\USER>;<DOMAIN\USER>"
dotnet run --project src/CentralPolicy.Api
```

On Windows/IIS, the default secrets directory is:

```text
C:\ProgramData\CentralPolicy\secrets
```

Each file name is a configuration key with `__` representing `:`:

```text
CentralPolicy__AgentToken
CentralPolicy__Dashboard__AccessMode
CentralPolicy__Dashboard__AllowedUsers
ConnectionStrings__PolicyDatabase
```

Grant read access only to the application pool identity and Administrators.

Apply `database/001-initial-schema.sql` to the target database before starting
the API. Apply `database/002-attribute-policies.sql` before deploying a build
that writes observed attributes, followed by `database/003-endpoint-fqdn.sql`
for per-endpoint FQDN identity and `database/004-report-schedule-slots.sql`
for the central report allocator. Apply `database/005-pending-reboot-attribute.sql`
and `database/006-pending-reboot-observation-only.sql` for the Windows Update
operational fact, then `database/007-machine-uptime-and-check-names.sql` to
canonicalize check names and keep `MachineUpTime` observation-only. Apply
`database/008-winlogbeat-service-status.sql` to add the `WinLogBeat`
service attributes and the default pilot baselines
`WinLogBeat.Status="Running"` and
`WinLogBeat.StartupType="Automatic (Delayed Start)"`. Apply
`database/009-pilot-winlogbeat-policy.sql` to assign the dedicated
two-attribute baseline to the pilot servers. Apply
`database/014-add-demo-endpoint-08-to-pilot-baseline.sql` to include demo-endpoint-08.example.invalid in the
same pilot baseline and deployment scope. Apply
`database/010-winlogbeat-startuptype-human-value.sql` if an environment already
received the earlier canonical `WinLogBeat.StartType` attribute. The API
does not create or alter production databases automatically. Apply
`database/015-remediation-commands.sql` before enabling the approved remediation
workflow. `database/018-firewall-rule-baselines.sql` provides the firewall
baseline schema. The older `019-observation-retention.sql` is not a supported
deployment step. Migration `020` was applied for the former application-side
runner; its audit table and supporting indexes remain in the database.
Migration `021` contains grants for that retired application principal and is
not the DBA SQL Agent setup. Current retention ownership and safety
requirements are described in
[`docs/runbooks/observation-retention.md`](docs/runbooks/observation-retention.md),
not routine API startup migrations.

The role-aware dashboard requires `database/022-dashboard-access-roles.sql`
and an approved initial mapping before enabling `SqlRoles`. This migration is
not applied automatically. Follow the staged procedure and rollback safeguards
in the [IIS deployment runbook](docs/runbooks/deploy-iis.md).

Baseline files are loaded from `CentralPolicy:BaselineDirectory`. The default
Windows location is:

```text
C:\ProgramData\CentralPolicy\baselines
```

Store one reviewed file per endpoint, named `<fqdn>.json`, outside the web
root. The checked-in `baselines/example.server.example.com.json` demonstrates
the format and contains no production identity or secret.

## API

```text
POST /api/v1/endpoint-schedules
POST /api/v1/endpoint-observations
GET  /api/v1/observations/{id}
GET  /api/v1/endpoints/{computerName}/latest
GET  /api/v1/endpoints/{computerName}/history?limit=20
GET  /api/v1/dashboard/overview
GET  /api/v1/dashboard/endpoints/{computerName}
GET  /api/v1/dashboard/endpoints/{computerName}/attributes
GET  /api/v1/dashboard/endpoints/{computerName}/firewall-inventory
GET  /api/v1/dashboard/endpoints/{computerName}/firewall-drift
GET  /api/v1/dashboard/remediation-drifts
GET  /api/v1/dashboard/advisory/status
GET  /api/v1/dashboard/me
GET  /api/v1/dashboard/antiforgery
GET  /api/v1/dashboard/access/users
POST /api/v1/dashboard/access/users
PUT  /api/v1/dashboard/access/users/{id}
DELETE /api/v1/dashboard/access/users/{id}
POST /api/v1/dashboard/endpoints/{computerName}/firewall-baseline
POST /api/v1/dashboard/endpoints/{computerName}/firewall-baseline/{baselineId}/approve
POST /api/v1/dashboard/endpoints/{computerName}/advisory-analysis
POST /api/v1/dashboard/endpoints/{computerName}/remediation-approvals
GET  /api/v1/dashboard/observations/{id}
POST /api/v1/endpoint-remediation/pull
POST /api/v1/endpoint-remediation/{commandId}/result
GET  /health/live
GET  /health/ready
```

In the role-aware build deployed on 2026-10-28, the `attributes` and
`remediation-drifts` GET routes do not reconcile claimed commands. A
background worker performs that maintenance independently, and explicit
approval still checks stale claims. Older or rolled-back builds may still
write through these GET routes; verify the deployed version before using
them for read-only diagnostics.

`POST /api/v1/endpoint-schedules` is authenticated with the agent bearer token.
It accepts an endpoint FQDN and returns the stable millisecond slot assigned in
the aligned 5-minute window. The SQL unique constraint prevents two FQDNs
from receiving the same slot. Repeated requests for the same FQDN are
idempotent.

Ingestion requests require:

```http
Authorization: Bearer <TOKEN>
Content-Type: application/json
```

Successful ingestion returns `202 Accepted` and an observation identifier.
Remediation pull and result requests use the agent bearer token. Dashboard
approval uses authenticated Windows dashboard access. The API never executes
PowerShell or accepts arbitrary commands.

## Dashboard

The central operator dashboard is available at:

```text
https://<API_HOST>/dashboard/
```

The source supports two explicit access modes. `LegacyAllowlist` preserves the
startup-loaded list of individual domain identities and gives each listed
identity the existing full dashboard capabilities; the compatibility mode does
not require antiforgery validation for mutations. `SqlRoles` uses Windows user
SIDs and checks SQL on every request without falling back to the legacy list
when SQL is unavailable. Role changes take effect on the next request.

In `SqlRoles`, `User` can view and export visible dashboard data, including
IP and firewall details, but cannot approve remediation or firewall baselines,
start AI analysis, or manage accounts. `Admin` can perform those dashboard
operations and manage roles, subject to the existing remediation allowlists.
Only individual domain users can be assigned; Windows groups are not expanded.
All role changes are audited, and the last administrator cannot be removed or
demoted through the dashboard. Mutating dashboard API calls require an
antiforgery cookie and `X-Dashboard-CSRF` token obtained from the dashboard
antiforgery endpoint. The browser handles this automatically.

The role-aware build and migration `022` were deployed to the PoC on
2026-10-28, with `SqlRoles` configured in protected settings. Independent
checks confirmed two administrator and two restricted-user assignments,
their Windows SIDs, and matching audit records. An administrator's grant and
access-management request succeeded, and an unassigned identity was denied.
Sign-in and administrative-denial tests in the restricted users' own sessions
remain outstanding. At cutover, the legacy fallback list contained only the
two approved administrators; on 2026-10-30 it also contained identities without
an `Admin` role. Every listed identity receives full privileges if
`LegacyAllowlist` is enabled. Verify and obtain approval before cleanup or
fallback. Agent ingestion uses the Bearer token and Anonymous Authentication
remains enabled in IIS.

The dashboard includes fleet status counters, unreported-node detection,
daily observation volume, endpoint filtering, report history, and detailed
check results. Endpoint details also show baseline attributes, deterministic
drift state, and an approval button for configured Windows service attributes.
Approved commands are one-time and allow only service `Status` and
`StartupType` values. It refreshes automatically every 30 seconds. All
dashboard dates and times are displayed in the `Europe/Warsaw` time zone.

See the [dashboard screenshots](docs/dashboard-screenshots.md) for sanitized
portfolio views of the fleet overview, endpoint search, and access management.

The browser title and sidebar branding are **ExampleOrg Central Policy Dashboard**.
Baseline attributes are grouped into **System i sieć**, **Agenty i usługi**,
and **Aplikacje**; latest application facts can also appear separately without
a baseline. The latest-check cards are still shown in one mixed grid, as
reported by the owner after deployment. Separating those cards remains open.
Machine-wide Google Chrome and Notepad++ installations appear as
`software.google.chrome.version` and
`software.notepadplusplus.version`. These informational facts come from the
latest observation and do not require a baseline. An absent application is
omitted; per-user and portable installations are outside collection scope.
See [application facts](docs/03-attribute-policies.md#installed-application-facts).

An administrator with access-management capability opens
**Ustawienia** beside **Odśwież**. The extensible settings dialog contains
**Zarządzanie dostępem** for adding domain users, selecting `User` or `Admin`,
changing roles, and revoking access. It replaces the former sidebar entry,
protects unsaved changes, and closes when access-management permission is lost.
The settings dialog was deployed to the PoC on 2026-10-30 as a dashboard-only
release: two hash-versioned assets and an atomic HTML replacement, without an
API restart or changes to roles. Independent file, ACL, backup, readiness, and
access-audit checks passed. The operator subsequently confirmed that the
updated UI renders after refreshing a normal administrator Windows session,
without changing any roles. Automated browser tests use synthetic APIs;
no production role-mutation exercise was performed for this deployment.
See the [dashboard-only deployment procedure](docs/runbooks/deploy-iis.md#dashboard-only-ui-deployment).

## Last verified PoC state

At the last recorded release check, the API ran behind IIS on a Windows
Server PoC host with:

- .NET 8 Hosting Bundle and ASP.NET Core Module V2;
- a dedicated `CentralPolicyApi` application pool and website;
- HTTPS using an organization-issued certificate;
- a Bearer token stored outside the application directory;
- an inbound firewall rule for TCP/443.

The ~500 Windows endpoints remain the target architecture; the current pilot
contains seven endpoints.

On 2026-10-30 at 22:40 CET (UTC+1), the application-version release was
independently verified on the PoC application host only. API/dashboard bytes,
all 78 previously fingerprinted file ACLs, five directory ACLs, the protected
backup, and readiness `200` were verified. A normal scheduled `0.1.20` report
persisted Chrome `156.0.8078.76` and Notepad++ `8.9.8.1`; both normalized
attributes matched the installed registry versions. Agent configuration and
task definition were unchanged. `SqlRoles` still had two `Admin` and five
`User` assignments, with access-audit count `7`. No migration or application
baseline was added. The other six pilots were not upgraded or rechecked;
signed-in browser acceptance of this release remains outstanding.
See the [limited release procedure](docs/runbooks/deploy-iis.md#limited-api-dashboard-and-local-agent-update).

On 2026-10-30 at 20:44 CET (UTC+1), the dashboard-only deployment was
independently verified. Readiness returned `200`, the API DLL and IIS worker
were unchanged, and the access store still contained two `Admin` and five
`User` assignments with no new assignment-audit events since preflight.
The legacy fallback list was not changed; `SqlRoles` remains active.
This check did not refresh endpoint reporting, advisory, or retention state.

On 2026-10-28, the role-aware deployment returned `200` for `/health/live`
and `/health/ready`; a later independent readiness check also returned `200`.
The newest endpoint timestamp observed in SQL was 18:16:35 CET (UTC+1),
after the deployment and app-pool restart. This is not a freshness check for
every pilot endpoint. The last seven-endpoint freshness query on 2026-10-08
found all seven within 15 minutes, 127 observations for that UTC date, and
none in the preceding six UTC dates. Recent reporting does not establish
recovery of historical data.

A post-cleanup audit found missing policy, firewall-baseline, schedule, and
remediation/audit rows. Their restoration has not been independently verified;
fresh endpoint reports do not prove those records are present. The DBA-owned
cleanup job was reported disabled by the operator, but its current state is
unverified. The application-host task, runner, and installer were removed on
2026-10-14; see the DBA-owned retention runbook.

The operator reports that the pre-cleanup backup was verified and the
restored-copy dry-run and apply tests were completed. These reports have not
been independently inspected and do not verify the current DBA SQL Agent job.
Migration `020` was applied on 2026-10-08. On
2026-10-14, the disabled application-host task was removed after confirming
that no other scheduled task referenced its runner. The active runner and
installer were removed only after timestamped copies of the task XML and both
scripts were saved and verified in the existing backup directory. This
withdrawal performed no observation deletion and made no SQL login, grant, or
schema changes; the migration `020` audit table and indexes remain.

The DBA SQL Agent job was last reported disabled on 2026-10-08. Its current
definition, execution identity, schedule, and notifications have not been
independently inspected. The application SQL login also retains broad
permissions, including the ability to alter dashboard access audit rows;
hardening remains a separate task. See the
[DBA-owned observation retention runbook](docs/runbooks/observation-retention.md).

## Local validation

```bash
dotnet restore
dotnet build
dotnet test
node --test tests/dashboard-access-ui.test.cjs
```

For the full UI suite (renderer regressions and headless Chromium interactions):

```bash
npm ci
npx playwright install --with-deps chromium
npm run check:dashboard
npm run test:ui
```

Browser dependencies are development-only. On Linux, installing the browser's
system libraries may require administrator privileges. Under WSL, use a checkout
on the Linux filesystem if dependency extraction under a Windows/Nextcloud mount
produces corrupted package files. The tests use a static
server bound to `127.0.0.1:8923` and synthetic API responses; they do not contact
a deployed dashboard or SQL Server. They do not replace Windows-authentication
tests in users' own sessions on IIS.

## Documentation

Detailed system documentation is available in [`docs/`](docs/README.md):

| Document | Description |
|----------|-------------|
| [Documentation index](docs/README.md) | Status, architecture, deployment, roadmap, and troubleshooting |
| [Architecture](docs/00-architecture.md) | Target design and current pilot boundaries |
| [PoC deployment state](docs/01-poc-deployment.md) | Verified deployment and dated operational history |
| [Roadmap](docs/02-roadmap.md) | Recovery and rollout gates |
| [Attribute policies](docs/03-attribute-policies.md) | Baseline attributes, drift states, and rollout prerequisites |
| [Remediation workflow](docs/04-remediation-workflow.md) | Approved one-time Windows service remediation |
| [Project history and handoff](docs/05-project-history-and-handoff.md) | Timeline, open work, safety boundaries, and setup on another computer |
| [IIS deployment runbook](docs/runbooks/deploy-iis.md) | Publish, deploy, verify, and roll back the API |
| [SQL Server TLS runbook](docs/runbooks/configure-sql-tls.md) | Configure and verify trusted SQL Server TLS |
| [Observation retention runbook](docs/runbooks/observation-retention.md) | DBA-owned SQL Agent requirements for 30-day observation cleanup |
| [Troubleshooting](docs/troubleshooting.md) | Known operational issues and safe diagnostics |
