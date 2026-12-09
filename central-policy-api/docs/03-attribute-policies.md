# Attribute policies — baseline and drift

> **Status:** ⚠️
> **Last verification:** 2026-10-30 22:40 CET (UTC+1) — optional application observations on one PoC host; general policy recovery was not rechecked
> **Last updated:** 2026-12-09 — local documentation only
> **Last updated by:** Copilot

## Purpose

The attribute model provides a deterministic equivalent of endpoint facts for
configuration control. A check result is normalized into a named attribute,
then compared with the baseline value assigned to the endpoint. The first
implementation uses `ManualApproval`. Service drift can now be approved through
the controlled workflow described in
[04-remediation-workflow](04-remediation-workflow.md); all other attributes
remain observation-only.

The last post-cleanup audit found policy rows missing. Their restoration or
recreation has not been independently verified. Neither the earlier endpoint
freshness query nor the latest application-observation check establishes
policy recovery; do not treat historical in-sync results as the current state.

## Data model

| Table | Responsibility |
|-------|----------------|
| `central_policy.ObservationAttributes` | Normalized attributes observed in one report |
| `central_policy.AttributePolicies` | Named baseline policy and enforcement mode |
| `central_policy.PolicyAttributes` | Expected attribute values in JSON form |
| `central_policy.EndpointPolicyAssignments` | Active policy assignment per endpoint |

The migration is `database/002-attribute-policies.sql`. It was applied to
`ExampleOrg_CM` using the approved deployment path, backfilled 4,175 observed
attributes, and seeded one demonstration policy assignment for `demo-endpoint-08.example.invalid`.
Those are historical pre-cleanup results; general policy recovery has not been
verified after the DBA cleanup.

## Per-endpoint baseline files

The evaluator supports a centrally managed JSON file for each endpoint,
stored outside `wwwroot` in the API data directory configured by
`CentralPolicy:BaselineDirectory`. The file name is the normalized endpoint
FQDN with a `.json` suffix, for example `server.example.com.json`. The live
file-backed rollout was not rechecked during this refresh.

The endpoint agent reports `FullyQualifiedDomainName` with each observation.
The API uses that identity to select the matching file and validates both the
file name and `targetFqdn` before evaluating drift. A missing file temporarily
falls back to the existing SQL policy assignment during migration; an invalid
file is rejected explicitly.

JSON was selected instead of YAML because it has unambiguous types, native
support in PowerShell and .NET, and straightforward schema validation. Baseline
files must be changed through a reviewed, version-controlled deployment
process. They must not contain tokens, passwords, or remediation commands.

When no valid JSON file is present, the evaluator falls back to an active SQL
policy assignment. The SQL policy tables remain the compatibility store during
this transition. Recover or recreate and approve the post-cleanup policy data
before resuming drift or remediation workflows; importing files is not a
substitute for that recovery review.

`PendingReboot` and `MachineUpTime` are observation-only operational facts.
They are displayed from the latest observation but are deliberately excluded
from baseline comparison and remediation. Migration
`database/007-machine-uptime-and-check-names.sql` also canonicalizes the
reported check names by removing the `Test-` prefix.

## Installed application facts

Agent `0.1.20` adds optional `ChromeVersion` and `NotepadPlusPlusVersion`
results for machine-wide registered Google Chrome and Notepad++ installations.
The extractor emits `software.google.chrome.version` and
`software.notepadplusplus.version` only for `Pass` results with
`Installed=true` and a nonblank string `Version`. It also accepts the existing
`Test-` check-name prefix for compatibility.

Collection reads the explicit 64-bit and 32-bit HKLM uninstall registry views,
not per-user hives, portable applications, or `Win32_Product`. Chrome
Beta/Dev/Canary are not matched. Multiple installed versions are distinct,
sorted, and joined with `, `. An absent application produces no result or
attribute; an unreadable installed version or registry failure produces an
explicit error instead of a fabricated version.

These are informational facts by default. The dashboard reads them from the
endpoint's latest observation even when no baseline is assigned. If that
observation omits an application, the previous version is not carried forward.
The release adds no SQL migration, baseline expectation, application
installation/update, or remediation command. Any future baseline is a separate
reviewed policy change.

At 22:40 CET (UTC+1) on 2026-10-30, the normal PoC report contained both
passing checks and normalized attributes, matching registry versions Chrome
`156.0.8078.76` and Notepad++ `8.9.8.1`. SQL contained no application policy
attributes. These are observed versions, not recommended baseline values;
the other six pilot endpoints were not upgraded or rechecked.

## Configured Windows service attributes

Windows service checks are configured in the endpoint agent with an
`AttributePrefix` and a Windows `ServiceName`. The endpoint lookup is
case-insensitive and read-only. Each result is normalized to
`<AttributePrefix>.Status` and `<AttributePrefix>.StartupType`. The canonical
delayed-start representation is the Windows display wording
`StartupType="Automatic (Delayed Start)"`. The initial `WinLogBeat` policy
uses `AttributePrefix="WinLogBeat"` and `ServiceName="winlogbeat"`.
Migration `database/008-winlogbeat-service-status.sql` backfills observed
service values, canonicalizes legacy `Test-WinLogBeat` result names, and seeds
missing active policy attributes with pilot baselines:
`WinLogBeat.Status="Running"` and
`WinLogBeat.StartupType="Automatic (Delayed Start)"`. The reusable SQL
template `database/templates/ensure-windows-service-policy.sql` creates the
same idempotent policy shape for future services. Migration
`database/010-winlogbeat-startuptype-human-value.sql` migrates any existing
`WinLogBeat.StartType` SQL attributes to the human `WinLogBeat.StartupType`
representation.
Migration `database/009-pilot-winlogbeat-policy.sql` originally created the
dedicated `Pilot-WinLogBeat-baseline` policy and assigned it to the pilot
servers, including demo-endpoint-08. Migration
`database/011-pilot-zabbix-services-policy.sql` extended the same pilot policy
with `ZabbixAgent.*` and `ZabbixAgent2.*`, avoiding a second active policy
assignment per endpoint. Post-cleanup restoration remains unverified.
Corrective migration `database/012-remove-zabbix-agent2-baseline.sql` removes
the `ZabbixAgent2.*` expectations because that service is not installed on the
pilot endpoints; observations may still retain the service fact without a
baseline expectation.

## Initial attributes

Core baseline-capable attributes include:

- `software.zabbix.agent.version`
- `software.qualys.agent.version`
- `network.default_gateway.present`
- `network.dns.servers`
- `firewall.profile.domain.enabled`
- `firewall.profile.private.enabled`
- `firewall.profile.public.enabled`
- `firewall.required_rules.missing`
- `WinLogBeat.Status`
- `WinLogBeat.StartupType`

It also extracts the optional application facts
`software.google.chrome.version` and `software.notepadplusplus.version`,
without automatically adding either to a baseline.

Array comparison is independent of element order. Endpoint-specific IP
addresses are intentionally not baseline attributes.

## Evaluation states

| State | Meaning | Proposed action |
|-------|---------|-----------------|
| `InSync` | Observed value equals the baseline | None |
| `Drift` | Observed value differs from the baseline | Recommend the expected value; only configured Windows service attributes can be remediated after approval |
| `Missing` | No observed value was reported | Review the missing fact; there is no generic remediation |
| `NotConfigured` | No policy or baseline file is resolved | Recover, recreate, and approve the required policy before use |

The evaluator does not execute proposed actions. Only an authenticated
dashboard approval can create a one-time allowlisted service command; arbitrary
commands are never accepted.

## API and dashboard

The API exposes:

```text
GET /api/v1/dashboard/endpoints/{computerName}/attributes
GET /api/v1/dashboard/endpoints/{computerName}
```

The role-aware build deployed and hash-verified on 2026-10-28 no longer
reconciles stale remediation claims from `attributes` or `remediation-drifts`
GET handlers. A background worker can still update stale claims and audit rows
independently, and explicit approval also reconciles claims. An older rollback
build can still write through these GET routes; verify the deployed version
before choosing a read-only diagnostic.

Endpoint details in the operator dashboard display the assigned policy,
enforcement mode, observed value, baseline value, state, and proposed action.

![Endpoint details and latest checks](screenshots/endpoint-details.png)

*Endpoint details with current status and recent Windows Firewall observations.*

![Observed endpoint attributes](screenshots/endpoint-attributes.png)

*Attribute cards for endpoint state and installed software. Identifying network values are obscured.*

Baseline attributes are grouped into **System i sieć**, **Agenty i usługi**,
and **Aplikacje**. Application facts remain visible without a baseline; a fact
already represented by a baseline row is not duplicated as an informational
card. These groups separate Zabbix, Qualys, and configured Windows services
from application versions in the attribute/fact sections. The latest-check
cards are a separate mixed grid; grouping them remains
[open work](05-project-history-and-handoff.md#2-dashboard-grouping-of-endpoint-checks--pending).
Drifted service attributes display an approval button. The API rechecks the
current drift before creating a command, and the endpoint agent validates and
verifies the local change.

## Verification

Historical local verification:

```text
dotnet test CentralPolicy.sln -c Release
37 passed, 0 failed
node --check src/CentralPolicy.Api/wwwroot/dashboard/app.js
```

Historical pre-cleanup live verification completed through the IIS deployment
path:

- `/health/live` returned `200`;
- `/health/ready` returned `200`;
- the attribute endpoint returned `200`;
- the demonstration policy was `ManualApproval`;
- all eight `demo-endpoint-08.example.invalid` attributes were `InSync`, with zero `Drift` and zero
  `Missing` states.

The post-cleanup audit later found policy rows missing. The 2026-10-08
12:36 CEST observation-freshness query did not inspect those rows, so the
historical in-sync result must not be treated as current. The remediation
capability was deployed to the seven-endpoint pilot; its current data state
and broader production rollout remain unverified.
