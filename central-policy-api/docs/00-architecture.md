# Architecture — Central Policy API

**Status:** ⚠️ Pilot runs, but post-cleanup configuration recovery is not verified<br>
**Owner:** Infrastructure / Windows Platform team<br>
**Environment:** PoC (`https://<API_HOST>`)<br>
**Management:** ASP.NET Core application deployed through IIS<br>
**Last updated:** 2026-12-09 — local documentation only; system evidence retains its original dates

## Purpose

Receive observations from approximately 500 Windows endpoints, validate the
contract, and persist both the original JSON and normalized check results.

## Current state

The approximately 500 endpoints are the target scope; the pilot inventory
contains seven endpoints. On 2026-10-28, the role-aware build and `SqlRoles`
were deployed, liveness and readiness returned HTTP `200`, and an
administrator and an unassigned identity were checked. The newest endpoint
timestamp subsequently observed was 18:16:35 CET (UTC+1); the operation did
not check freshness for every endpoint.

The last complete seven-endpoint freshness query on 2026-10-08 found all seven
endpoints' latest observations within 15 minutes, 127 observations for that
UTC date, and none in the preceding six UTC dates. Neither that result nor a
later report establishes that configuration and audit data lost in the
cleanup have been restored.

The post-cleanup audit found policy, firewall-baseline, report-slot, and
remediation/audit rows missing. Their recovery or recreation has not been
independently verified. A 2026-10-26 diagnosis found the advisory listener
unavailable; model readiness was not rechecked during the RBAC deployment.

Migration `020` was applied to `ExampleOrg_CM` on 2026-10-08. On 2026-10-14, the
disabled `CentralPolicy-ObservationRetention` task and its active runner and
installer were removed after verified backups. No SQL cleanup or schema
change was performed during that withdrawal; the `RetentionRuns` table and
supporting indexes remain. The DBA SQL Agent job was last reported disabled
on 2026-10-08, but its current state and definition have not been
independently verified. API health and endpoint freshness were not checked
during the retention withdrawal.

## Target architecture

```text
Approximately 500 Windows Servers
        |
        v
Local .NET / PowerShell Agent
        |
        | HTTPS + Bearer token
        v
Central Policy API
        |
        +--> SQL Server
        |
        +--> Operator dashboard
        |       |
        |       +--> IIS Windows Authentication
        |
        +--> Deterministic attribute policy evaluator
        |       |
        |       +--> Centrally managed FQDN baseline JSON files
        |       +--> SQL effective-policy compatibility store
        |       +--> Drift and proposed-action results
        |
        +--> Central report schedule allocator
                |
                +--> SQL unique millisecond slots per endpoint FQDN

        +--> Semantic Kernel
                 |
                 +--> vLLM
                          |
                          +--> Qwen 32B
```

The agent, API, SQL persistence, IIS deployment, operator dashboard, and
advisory integration exist in the current pilot. Automatic execution remains
disabled.

## Current PoC components

| Component | Responsibility |
|-----------|----------------|
| Windows Endpoint Agent | Collects firewall, Zabbix, Qualys, IP, reboot, uptime, configured service status/startup, and optional machine-wide Chrome/Notepad++ version observations |
| IIS | TLS termination and ASP.NET Core process hosting |
| ASP.NET Core API | Authentication, contract validation, health checks, persistence, and dashboard queries |
| ASP.NET Core Module V2 | Starts and monitors the .NET API process |
| Agent token | Shared PoC authentication secret stored outside source control |
| SQL Server | Endpoint inventory and observation history in schema `central_policy` |
| Baseline file store | API supports reviewed JSON baselines per endpoint FQDN, outside `wwwroot`; live file-backed rollout was not rechecked |
| Operator dashboard | Fleet overview, node history, check details, and grouped firewall inventory/drift review |
| Windows Authentication | Domain identity authentication; `SqlRoles` authorizes individual user SIDs from SQL. Legacy mode grants full privileges to all listed identities; the 2026-10-30 list included identities without an `Admin` role |
| Attribute policy evaluator | Converts check results to attributes and compares them with a JSON baseline or SQL-assigned fallback |
| Report schedule allocator | Assigns stable, unique millisecond slots in the 5-minute reporting window; post-cleanup slot state is not verified |
| Advisory service | Validates structured drift analysis through Semantic Kernel and vLLM |
| vLLM/Qwen runtime | CPU-only `Qwen2.5-32B-Instruct-AWQ` advisory pilot; current model readiness unverified |

## Deployed runtime — historical evidence

| Item | Recorded state |
|------|---------------|
| Host OS | Windows Server 2025 Datacenter |
| demo-endpoint-08.example.invalid resources | 96 vCPU, 1 TB RAM, no compute GPU |
| Web server | IIS |
| Application pool | `CentralPolicyApi`, `No Managed Code`, `AlwaysRunning` |
| Runtime | `Microsoft.AspNetCore.App 8.0.30` |
| Protocol | HTTPS on TCP/443 with SNI |
| Certificate | Organization-issued certificate matching `<API_HOST>` |
| Liveness | Returned `200` during the 2026-10-28 RBAC deployment |
| Readiness | Returned `200` during and after the 2026-10-28 RBAC deployment |
| Dashboard | Admin grant and access list succeeded; an unassigned identity received `403` on 2026-10-28; restricted-user sessions are untested |
| Dashboard authentication | IIS Windows Authentication and SQL-backed SID role assignments; Anonymous remains enabled for agents |
| Advisory model | `Qwen2.5-32B-Instruct-AWQ` through the vLLM OpenAI-compatible API |
| vLLM resource cap | Historical prior-identity settings: WSL2 256 GB RAM, 16 GB swap, 36 processors; CPU KV cache 8 GB. Effective settings for the new service identity are unverified |
| Advisory execution | Guarded analysis pilot; port 8000 was not listening at the 2026-10-26 diagnosis; current model readiness is unverified and automatic execution remains disabled |
| Firewall baseline | Read-only baseline capability is deployed; post-cleanup recovery is not verified; no firewall remediation |

## Operational boundaries

- Agent-facing requests use the shared Bearer token to submit observations
  and service-command results, request a report slot, and pull an explicitly
  approved one-time service command.
- Non-dashboard API read endpoints require the same Bearer token in this MVP.
- Dashboard endpoints require an authenticated individual domain identity
  with an SQL-backed `Admin` or `User` assignment. SQL lookup failures return
  `503`, without falling back to legacy permissions. The legacy mode grants
  full privileges to all listed identities.
- HTTP `GET` does not guarantee that a handler is read-only. The role-aware
  build deployed on 2026-10-28 moves stale-claim reconciliation from
  `attributes` and `remediation-drifts` GET handlers to a background worker
  and explicit approval. The worker may write independently; an older
  rollback build may still write through the GET handlers.
- SQL Server is not exposed to endpoint machines.
- Production deployment must use HTTPS and a managed secret store.
- The API does not execute PowerShell or accept arbitrary remote commands. It
  issues only audited, one-time, allowlisted Windows service commands after
  dashboard approval.
- AI-generated policies and scripts remain advisory. The model does not execute
  PowerShell or create arbitrary remediation commands.
- The current baseline evaluator is deterministic. `ManualApproval` produces a
  proposed action; only the separate controlled service workflow can create a
  command, and the endpoint agent verifies the local change.
- Baseline files are centrally managed and validated by endpoint FQDN. Endpoint
  copies are not authoritative and are not required for evaluation.
- The advisory status endpoint authenticates and probes `/v1/models`. The
  dashboard shows a green vLLM indicator only after a successful readiness
  response and disables analysis buttons while the model is unavailable.
- Advisory natural-language output is requested in Polish. Technical names,
  configuration values, and PowerShell previews remain unchanged.
- Firewall inventory is separate from the attribute-policy evaluator. The
  latest observation is used to prepare a versioned per-endpoint snapshot;
  approval is explicit and records the Windows-authenticated approver.
- Read-only drift detection compares the current inventory with the latest
  approved endpoint baseline and reports added, removed, and changed rules.
  There is no firewall remediation route.
- Firewall details use collapsed per-rule disclosure controls. The dashboard
  groups inventory and drift in one bordered panel and keeps the five-rule
  preview plus expandable full-list behavior.

## Source-to-system alignment

| Repository definition | Deployed state | Status |
|-----------------------|----------------|--------|
| .NET 8 API | Role-aware build published to IIS; health returned `200` on 2026-10-28 | ✅ |
| Bearer authentication | Token loaded from protected key-per-file storage | ✅ |
| HTTPS | Organization certificate was verified on the deployed binding; no certificate recheck in this refresh | ✅ |
| SQL Server persistence | Latest endpoint timestamp was observed after the 2026-10-28 deployment; the prior six-day history gap and data recovery remain unresolved | ⚠️ |
| Operator dashboard | SQL roles enabled; Admin and unassigned-identity checks passed, while real User tests remain open | ⚠️ |
| Attribute policy evaluator | Code deployed; post-cleanup policy rows were found missing; restoration is not verified | ⚠️ |
| Report schedule allocator | Code deployed; post-cleanup slot rows were found missing; current allocator state is not verified | ⚠️ |
| Windows service remediation | Workflow deployed; post-cleanup command/audit rows were found missing; restoration is not verified | ⚠️ |
| Firewall baseline comparison | Code deployed; post-cleanup baseline recovery is not verified | ⚠️ |
| Semantic Kernel / vLLM / Qwen | Guarded pilot was previously verified; listener unavailable on 2026-10-26, current readiness unverified | ⚠️ |
| DBA-owned observation retention | Application task, runner, and installer removed; migration `020` schema retained; DBA SQL Agent job not verified | ⚠️ |
