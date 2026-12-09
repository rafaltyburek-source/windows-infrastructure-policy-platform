# Windows Endpoint Agent

The canonical agent version is defined in `src/WindowsEndpointAgent.ps1` and
must be updated for every agent generation. The current runtime is `0.1.20`
and its version is included in every observation. A normal report from the
PoC application host was independently verified on 2026-10-30 at 22:40 CET
(UTC+1); this release has not been rolled out to the other six pilot endpoints.

Lightweight PowerShell agent for Windows Server VMs and physical servers. It
collects read-only observations every 5 minutes and sends JSON to a central
HTTPS API at a centrally allocated, unique millisecond slot. The only supported
change to a monitored Windows service is the separately approved, allowlisted
remediation described below.

All seven pilot endpoints were synchronized to `0.1.19` on 2026-08-21.
That is historical rollout evidence, not the current version of every pilot.
The limited `0.1.20` update preserved the local configuration and task
definition; it did not authorize a fleet rollout.

## Current scope

The collector implements:

- `FirewallRules` — firewall profiles and configured required rules
- `ZabbixVersion` — Zabbix Agent version from the standard executable path
- `QualysVersion` — Qualys Agent version from configurable registry keys
- `ChromeVersion` — machine-wide Google Chrome version, only when installed
- `NotepadPlusPlusVersion` — machine-wide Notepad++ version, only when installed
- `IPConfiguration` — active adapters, IPv4 addresses, gateways, and DNS;
  gateway objects without a `NextHop` property are handled safely
- `PendingReboot` — Windows Update restart requirement, observation-only
- `MachineUpTime` — elapsed time since the last restart as `days hours minutes` (for example `6 dni 18 godzin 50 minut`), observation-only
- Configured Windows services — status and startup type for each entry in
  `WindowsServices`; the initial template contains `WinLogBeat` / `winlogbeat`
  and absent services are omitted from observations

Application discovery reads the explicit 64-bit and 32-bit HKLM uninstall
registry views. It does not scan user hives, portable applications, or
`Win32_Product`; Chrome Beta/Dev/Canary are not matched. Distinct installed
versions are sorted and joined with `, `. Missing applications emit no result,
not a failed check. An unreadable installed version produces a named `Error`;
a registry-read failure produces `InstalledApplications` `Error`, with logging.
The shared registry reader also preserves the Qualys fallback.

The central API normalizes successful application checks to
`software.google.chrome.version` and `software.notepadplusplus.version`.
The dashboard displays these latest-report facts without requiring a baseline,
under **Aplikacje**, separately from baseline **Agenty i usługi** attributes.
The separate latest-check card grid is still mixed; its requested grouping
remains open. No application installation, update, baseline, or remediation is
automatically created.

If the API is unavailable, observations are written to a local spool directory
and retried during the next run. During the same normal cycle, the agent may
pull one approved, one-time Windows service command. It validates the endpoint
identity, configured service, attribute, baseline reference, and current value
before applying and verifying only that service change.

## Installation

**Initial installation only:** Do not use this installer to update an existing
agent. It copies the script, overwrites `agent.json`, and changes directory ACLs
before attempting to create the scheduled task; an existing task can make the
last step fail even without `-Force`. A configuration-preserving updater,
including backup and rollback, remains future work.

Run PowerShell as Administrator on the endpoint:

```powershell
.\install\Install-WindowsEndpointAgent.ps1 `
  -CentralApiUrl "https://<CENTRAL-HOST>"
```

The installer creates `C:\ProgramData\WindowsEndpointAgent`, copies the
non-secret configuration, and registers a scheduled task running as `SYSTEM`.
The pilot deployment inventory is maintained in
`config/pilot-endpoints.json`; inclusion does not authorize an update to every
listed endpoint. Validate a release on one approved non-production host before
a separately approved wider rollout, preserving endpoint-specific settings.
The task repeats every 5 minutes from a common five-minute boundary. On the
first run, the agent requests a unique slot from
`POST /api/v1/endpoint-schedules` and persists the returned
`ReportScheduleSlotMilliseconds` in `agent.json`. Every run waits for that
slot within the aligned 5-minute UTC window before sending queued and current
observations. This removes collisions caused by the former 30-slot minute hash.

Provision the API token separately. The helper stores it encrypted with
Windows DPAPI using machine scope:

```powershell
.\install\Set-WindowsEndpointAgentToken.ps1
```

The token is never stored in this repository or in the plain-text
configuration file.

## Configuration

Edit the deployed `agent.json` only through the approved deployment process.
The checked-in file in `config/agent.example.json` is a template and contains
no credentials.

The central endpoint is expected to accept:

```text
POST /api/v1/endpoint-observations
Content-Type: application/json
Authorization: Bearer <TOKEN>
```

The schedule request contains only the endpoint FQDN. The API returns a stable
slot in the range `0..299999` milliseconds. A valid persisted slot is reused
after retries or agent restarts. If the stored slot or window is stale or
invalid, the agent requests an assignment again.

The API should return a 2xx response for a successfully accepted observation.
Each observation includes the endpoint FQDN. The central policy service uses
that value to select the matching baseline file named `<fqdn>.json`.

The remediation endpoints are configured as:

```text
POST /api/v1/endpoint-remediation/pull
POST /api/v1/endpoint-remediation/<COMMAND_ID>/result
```

The command contains no PowerShell and is never evaluated as code. The agent
accepts only the configured `WindowsServices` entries, `Status` values
`Running`/`Stopped`, and `StartupType` values `Automatic`, `Automatic (Delayed
Start)`, `Manual`, or `Disabled`. A failed validation or local verification is
reported to the API.

### Adding a Windows service check

Add an entry to the deployed `agent.json` through the approved rollout process:

```json
{
  "AttributePrefix": "MSSQLSERVER",
  "ServiceName": "MSSQLSERVER"
}
```

The agent then reports `MSSQLSERVER.Status` and
`MSSQLSERVER.StartupType`. It never starts, stops, enables, disables, or
reconfigures the service during observation. Approved remediation commands are
the only exception and are limited to the validated service workflow. Add the
matching expected values to a baseline
policy with `database/templates/ensure-windows-service-policy.sql`.
`StartupType` values are `Automatic`, `Automatic (Delayed Start)`, `Manual`,
or `Disabled`. If the service is not installed, it is omitted from the
observation.

## Local files

| Path | Purpose |
|------|---------|
| `C:\ProgramData\WindowsEndpointAgent\agent.json` | Runtime configuration |
| `C:\ProgramData\WindowsEndpointAgent\token.bin` | DPAPI-protected token |
| `C:\ProgramData\WindowsEndpointAgent\spool\` | Observations waiting for delivery |
| `C:\ProgramData\WindowsEndpointAgent\logs\agent.log` | Operational log |

## Security boundaries

The agent reads local configuration state and performs HTTPS requests to the
configured central API. It never executes server-provided scripts or arbitrary
PowerShell, modifies firewall rules, or installs software. It writes its local
configuration, spool, and logs; the only supported change to monitored service
state is a reviewed status/startup change from an approved one-time command.

## Application-version verification — 2026-10-30

At 22:40 CET (UTC+1), independent read-only verification confirmed the deployed
`0.1.20` script, unchanged configuration/task definition, API readiness `200`,
and a normal report collected at 22:35:01 CET and received at 22:36:35 CET.
`ChromeVersion` reported `Pass` with `156.0.8078.76`;
`NotepadPlusPlusVersion` reported `Pass` with `8.9.8.1`. Both normalized SQL
attributes matched current machine-wide registry values. No task was forced,
no baseline/migration was added, and no other endpoint was updated.

Offline smoke checks passed on PowerShell 7.6.4 and native Windows PowerShell
5.1. The combined API/dashboard release also passed its contract and UI tests.
Signed-in browser acceptance remains separate; these checks do not establish
other pilot versions/freshness or post-cleanup policy recovery.

## PoC verification — historical

A controlled test followed by scheduled-agent cutover verified the
pre-WinLogBeat scope. This historical result is not a current full-fleet or
post-cleanup data-recovery check:

- all six checks completed with `Pass`;
- the API accepted the observation with HTTP `202`;
- the observation and six results were persisted in SQL Server;
- the accepted observation was retrievable through the API;
- all 517 historical spool observations were accepted and removed only after
  individual successful responses;
- the deployed API URL and DPAPI `LocalMachine` token were active;
- a validation run under the scheduled task's `SYSTEM` identity returned code
  `0`;
- the first subsequent automatic 5-minute run also returned code `0` and
  persisted one observation with six passing results;
- the spool remained empty after the validation run.

Later pilot versions added configured Windows service checks and approved
remediation. Before a further rollout, verify `WinLogBeat` status and startup
type or record an explicit per-server baseline exception, and recheck central
baseline recovery. Current pilot versions were not rechecked during the RBAC
deployment.

## Documentation

- [Architecture](docs/00-architecture.md)
- [Specification](spec.md)
- [Project history and handoff](../central-policy-api/docs/05-project-history-and-handoff.md)
  in the sibling API directory

## Release discipline

Every functional agent generation increments the semantic patch version during
the pilot (`0.1.x`). The canonical value is maintained in
`src/WindowsEndpointAgent.ps1`; keep `config/agent.example.json` aligned.
The runtime/report value is authoritative, not older `AgentVersion` metadata
in a preserved deployed `agent.json`. Do not replace endpoint configuration
merely to align that field during a script-only update. Each approved rollout
must verify the deployed script SHA-256 and the next reported `AgentVersion`
on every endpoint in its actual scope.
