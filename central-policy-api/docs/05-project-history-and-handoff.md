# Central Policy — project history and portable handoff

> **Status:** 🟡
> **Owner:** Infrastructure / Windows Platform team
> **Prepared:** 2026-12-09 — local source, documentation, and session-history review only
> **Last system verification:** 2026-10-30 22:40 CET (UTC+1) — limited PoC release; see [deployment evidence](01-poc-deployment.md)
> **Last updated by:** Copilot

## Purpose and how to use this document

This is the portable entry point for a human or any language model continuing
the project on another computer. It records the important decisions, evidence,
unresolved work, safety limits, and local setup. It is not a verbatim transcript
and does not assert that historical server state is still current.

Read this file first, then the two component `AGENTS.md` files, the relevant
code and runbook, and the latest dated evidence before taking action. The
owner decides which open task to resume and approves each operational change
separately. No work described as pending, in progress, or blocked is running
in the background merely because it appears here.

## Project layout and purpose

Keep both project directories next to each other under a workspace:

```text
<WORKSPACE>/
  central-policy-api/       API, SQL migrations, dashboard, and central docs
  windows-endpoint-agent/   PowerShell endpoint collector and installer
```

The original goal is to observe configuration across about 500 Windows Server
VMs and a few physical servers, detect drift centrally, and eventually support
AI-assisted investigation and carefully approved changes. The pilot has seven
endpoints; the target count is not a deployment count.

| Component | Starting points |
|-----------|-----------------|
| Endpoint agent | [README](../../windows-endpoint-agent/README.md), [agent guidance](../../windows-endpoint-agent/AGENTS.md), [runtime script](../../windows-endpoint-agent/src/WindowsEndpointAgent.ps1), [offline smoke tests](../../windows-endpoint-agent/tests/Invoke-SmokeTest.ps1) |
| API, SQL, dashboard | [README](../README.md), [API guidance](../AGENTS.md), [architecture](00-architecture.md), [`src/CentralPolicy.Api`](../src/CentralPolicy.Api), [`database`](../database) |
| Decisions and operations | [Documentation index](README.md), [deployment evidence](01-poc-deployment.md), [roadmap](02-roadmap.md), [attribute policies](03-attribute-policies.md), [remediation workflow](04-remediation-workflow.md), [troubleshooting](troubleshooting.md) |
| Safety-critical runbooks | [IIS deployment and rollback](runbooks/deploy-iis.md), [SQL TLS](runbooks/configure-sql-tls.md), [observation retention](runbooks/observation-retention.md) |

Neither project directory was a usable Git worktree in the reviewed WSL
environment on 2026-12-09. Do not assume a remote, commits, a clean tree, or
that a cloud-synchronized folder contains every required file. This record is
not a substitute for version control or a tested backup. On the next computer,
inspect the actual directories and Git status before changing anything.

## Architecture and boundaries

1. The endpoint agent runs through Windows Task Scheduler, collects Windows
   Firewall, Zabbix, Qualys, IP, pending-reboot, uptime, configured service,
   and optional Chrome/Notepad++ observations, and posts JSON over HTTPS.
   The initial request was a 30-minute interval; the last verified pilot setup
   used a five-minute task and a centrally allocated unique millisecond slot
   within each reporting window. A local spool retries undelivered observations.
2. The ASP.NET Core/.NET 8 API runs under IIS on Windows Server, validates
   agent Bearer authentication, stores reports and normalized attributes in
   SQL Server, and serves the Windows-authenticated operator dashboard.
   Secrets and live baseline files are outside the web root and source tree.
3. Deterministic attribute evaluation uses a reviewed per-FQDN JSON baseline
   when available and SQL-assigned policies as a compatibility fallback.
   Firewall inventory has its own manually approved baseline and reports
   added, removed, and changed inbound rules. An observation or a fresh API
   response does not itself prove a correct or recovered baseline.
4. The Semantic Kernel/vLLM/Qwen 32B pilot provides bounded, validated
   advisory analysis and an API-generated PowerShell preview. AI does not
   approve, deploy, or execute scripts. Generating new policies, analyzing
   exceptions, suggesting changes, and evaluating their impact were target
   capabilities, not a claim that all are operational.
5. The only implemented remediation of monitored system state is an explicit
   human-approved, audited, one-time command for an allowlisted Windows
   service's `Status` or `StartupType`. The agent validates the target,
   configured service, expected value, and baseline, applies the allowed
   change, and verifies the result. It also writes its own configuration,
   spool, and logs. Arbitrary PowerShell execution and automatic firewall
   changes are not supported. See the
   [remediation workflow](04-remediation-workflow.md).

## History and evidence

| Period | Important milestone and qualification |
|--------|---------------------------------------|
| 2026-08 | Built the PowerShell collector and central .NET API, IIS/SQL persistence, HTTPS authentication, machine-scoped DPAPI token, spool, scheduled execution, and dashboard. Initial checks covered firewall, Zabbix, Qualys, and network configuration. Trusted SQL TLS and replay of the historical spool were verified. |
| 2026-08 to 2026-10 | Added typed attributes, deterministic per-FQDN baselines with SQL fallback, drift views, search/CSV, Warsaw-local display, and centralized scheduling. The cadence evolved from 30 to 15 to 5 minutes. Expanded the pilot to seven machines and added reboot, uptime, and configured service observations. |
| 2026-08-21 onward | Agent `0.1.19` was verified on the seven pilots. Added a strictly allowlisted, approved Windows service remediation path with audit, and a separate read-only inbound firewall inventory and approval/drift workflow. Later releases did not authorize changing firewall rules. |
| 2026 pilot | Integrated guarded Semantic Kernel/vLLM/Qwen analysis. CPU-only inference caused resource pressure and a host reset in a historical test; WSL resource limits and a larger host were used. Effective limits for a later task identity remain unverified. |
| 2026-10-08 | After a retention-related cleanup, a read-only audit found missing policy, firewall-baseline, schedule-slot, remediation, and audit rows. A later report showed all seven latest endpoint observations within 15 minutes but also a six-day history gap; freshness did not establish recovery. |
| 2026-10-14 | Removed the disabled application-host retention task and its active runner/installer after preserving verified backups. Database migration `020` and its audit table/indexes were left in place. The separate DBA SQL Agent job and restoration of lost data were not independently verified. |
| 2026-10-26 | The advisory task was failing and port 8000 was not listening. A WSL distribution registration difference between task identities was a plausible cause, not a confirmed log-based diagnosis. No WSL migration or restart was authorized or performed then. |
| 2026-10-28 to 2026-10-30 | Deployed SID-based SQL `Admin`/`User` dashboard roles, CSRF protection, access audit, and last-admin safeguards. Administrator access and denial of an unassigned identity were checked. As of the later verification there were two `Admin`, five `User`, and seven access-audit events; actual restricted-user acceptance remained open. |
| 2026-10-30 | Deployed dashboard settings and operator-confirmed their appearance in an administrator session. Added Chrome/Notepad++ checks, application facts, and the **ExampleOrg Central Policy Dashboard** title in a limited API/dashboard/local-agent release. The first attempt failed on an NTFS checkpoint `AUTO_INHERITED` ACL comparison; Fix1 recovered the failed attempt and was applied. |
| 2026-10-30 22:40 CET | Independent limited verification found API readiness `200`, expected files/ACLs and backup, unchanged configuration/task, and one normal `0.1.20` report with Chrome `156.0.8078.76` and Notepad++ `8.9.8.1` matching registry data. No SQL migration, role change, forced run, or update of the other six pilots was made. Recovery from the failed attempt was tested; rollback of a fully applied release was not. |
| After the release | The owner reported, with a screenshot, that endpoint check cards still mix application, agent/service, and system checks. A safe agent updater and the missing check-card grouping were explicitly recorded as future work, not deployed fixes. |
| 2026-11-02 | The session backlog snapshot contained 8 pending, 2 in-progress, and 5 blocked entries. These are historical labels, not evidence that work continued in the background. Related entries are consolidated below. |
| 2026-12-09 | Prepared this handoff from local sources and retained historical evidence only. No live API, endpoint, SQL Server, IIS, role, backup, or model state was checked for this handoff. |

Detailed evidence, scope, and timestamps are in the
[PoC deployment record](01-poc-deployment.md); the
[documentation index](README.md) maintains the status of each topic. Later
observations override earlier assumptions only within the scope actually
checked.

## Known issues and open work

These are a portable consolidation of the historical backlog and safety gates,
not an authorization to implement or deploy any of them.

### 1. Safe endpoint-agent update — pending

Build and test a dedicated updater before updating additional nodes. The
existing [`Install-WindowsEndpointAgent.ps1`](../../windows-endpoint-agent/install/Install-WindowsEndpointAgent.ps1)
is an **initial installer, not a safe updater**: it copies the agent, rewrites
`agent.json`, and changes directory ACLs before attempting scheduled-task
creation. Even without `-Force`, an existing task can make the final step
fail only after those earlier changes. Do not rerun it on an existing agent
as an upgrade procedure.

The future updater must preserve endpoint-specific configuration, the
machine-bound DPAPI `token.bin`, scheduled-task definition and unique slot,
spool, logs, and intended ACLs. Define preflight checks, version and SHA-256
verification, idempotency, backup and recoverable rollback, failure handling,
and compatible UTF-8-with-BOM output for Windows PowerShell 5.1. Test failure
and rollback paths offline and on an explicitly approved non-production
endpoint; verify the next normal report before separately approved expansion.
Do not copy a DPAPI token from one machine to another.

### 2. Dashboard grouping of endpoint checks — pending

The baseline-attribute renderer groups **System i sieć**, **Agenty i usługi**,
and **Aplikacje**; separate application facts can also appear without a
baseline. However, endpoint details currently pass all latest check results to
`renderChecks` as one ungrouped card grid. Thus an application can appear in
a distinct facts section while its `ChromeVersion` or `NotepadPlusPlusVersion`
check card is still mixed with Zabbix, Qualys, and system checks. The owner's
screenshot exposed this mismatch; the earlier browser tests covered the facts
and baseline groups, not this specific card layout.

Implement the owner's requested distinction for the actual endpoint-detail
cards without losing checks or introducing misleading application entries.
Add focused browser/regression tests covering installed and absent
applications, mixed system/service/application checks, and existing access
behavior. Perform signed-in acceptance after any separately approved
deployment. The local documentation update does not fix or deploy the UI.

### 3. RBAC, security, and account investigation — pending or blocked

- **Blocked: real `User` acceptance.** Test the intended users in their own
  normal Windows sessions: permitted views, restricted administrative actions,
  CSRF handling, and no actual remediation. Obtain the test identities from
  the owner or approved access inventory; this document does not record
  personal accounts. Administrator and unassigned-user checks do not replace
  these tests.
- **Blocked: legacy allowlist cleanup.** On 2026-10-30 the retained
  `AllowedUsers` list still included identities without an `Admin` role.
  `LegacyAllowlist` grants full privileges to all listed identities, so a
  fallback or old-build rollback could unintentionally elevate them. Confirm
  the current configuration and obtain separate approval for cleanup or
  rollback; do not infer safety from the earlier admin-only snapshot.
- **Pending: least privilege and audit.** Review API/SQL identities and grants,
  token distribution and rotation, dashboard access-audit protection,
  SQL transaction/concurrency behavior, and authorization boundaries before
  any wider rollout.
- **Blocked: service-account lockout diagnosis.** Historical events did not
  establish the source of stale credentials, and a later directory read was
  denied. An authorized operator must provide a new approved read-only
  investigation path. Do not retry rejected credentials or infer current
  lockout state from old events.

### 4. Data recovery and DBA retention — not verified

Reconcile the post-cleanup policy, firewall-baseline, report-slot, and
remediation/audit losses from an approved backup or recreate and reapprove
them without overwriting newer observations. A successful current report does
not recover lost history.

Have the DBA independently inspect the current SQL Agent job's complete
definition, target, owner, identity, state, recurrence, logging, and alerts.
The last reported disabled state was historical, not a current guarantee.
Keep any proposed cleanup disabled until the reviewed 30-day UTC retention,
delete allowlist, newest-observation and baseline-source protections,
transaction/audit behavior, full backup, and restored-copy test pass. Obtain
separate approval for a supervised run and, later, a true 14-day schedule.
Do not revive the retired application-host runner or use broad deletion,
`TRUNCATE`, or recurring shrink as shortcuts. Follow the
[retention runbook](runbooks/observation-retention.md).

### 5. Advisory availability and observation — pending

Recheck the current approved task identity, its WSL registration and effective
resource limits, startup logs, authenticated model readiness, and capacity
without assuming the historical hypothesis is correct. If recovery requires
export/import of a distribution, configuration changes, task changes, or a
restart, prepare a preflight/backup plan and obtain separate approvals before
acting; preserve the original distribution. Reverify readiness and behavior
after an approved recovery. An unauthenticated `401` from the model endpoint
is not proof of readiness or outage.

The session also recorded advisory integration and a 24-hour observation
period as in progress. No complete 24-hour monitoring evidence was retained
here, so check the evidence and current state before restarting or declaring
either complete. Automatic execution remains disabled.

### 6. Wider pilot and production rollout — gated

Confirm per-endpoint versions, fresh normal reports, scheduling, recovered
policies, RBAC, backup, retention, SQL security, and advisory readiness as
applicable. The one-host `0.1.20` release is not approval for the remaining
pilot or approximately 500 target servers. Obtain explicit scope and approval
for every stage.

## Safety and operator preferences

- Work locally by default. A server, database, role, schedule, secret, release,
  or deployment change requires the exact target and scope to be explicitly
  approved. For this project, remote connections have been read-only through
  an approved jump host; writes require a separately approved, locally
  verified elevated administrative process on the intended target. Never
  authenticate WinRM using the administrative change identity.
- The owner previously preferred a reviewed standalone `.ps1` placed in
  `C:\tmp` and manually run in the target's elevated session. Confirm this
  delivery and exact scope for the next change; a prepared file or old
  approval is not permission to run it.
- Stop on authorization failure; do not retry failed credentials, switch
  identity or bastion to bypass denial, weaken TLS, change `TrustedHosts`,
  or reveal secrets. Use approved credential-management procedures and never
  ask for credentials in chat.
- A dashboard `GET` is not automatically side-effect free: older builds can
  reconcile stale remediation claims from some GET handlers, and the newer
  background worker may write independently. Verify deployed behavior before
  planning a strictly read-only diagnostic.
- `SqlRoles` fails closed when SQL role lookup fails. In contrast,
  `LegacyAllowlist` treats every listed identity as fully privileged. Check
  the actual effective mode and list before any fallback or rollback.
- Use a timestamped verified backup and an explicitly reviewed recovery path
  for approved changes. Preserve failed deployment evidence; never assume
  the previous release package or a full-release rollback has been tested.

## Move to another computer

1. Inventory the two directories above, including the actual source, tests,
   migrations, documentation, examples, and any owner-approved project
   artifacts. Confirm the copy method and destination are approved. Preserve
   file names, encodings, directory structure, and sibling layout; verify
   hashes or a manifest after copying. If a valid Git checkout later exists,
   preserve or recreate it through an approved process rather than assuming
   one exists now. Do not initialize a new remote or publish code implicitly.
2. Review and exclude secrets and machine-specific or generated data:
   real `agent.json` files, `token.bin`, `.kdbx` files, connection strings,
   credentials, certificates/private keys, live baselines, logs, spools,
   database dumps, and production configuration. Normally rebuild
   `node_modules`, `bin`, `obj`, publish directories, and test results instead
   of copying them. Inspect any `artifacts` directory before excluding it:
   separately archive an approved, irreplaceable release or recovery artifact
   in protected storage when it is needed. Never copy the whole assistant
   session directory without a sensitive-data review.
3. Treat deployed SQL data, IIS configuration, certificates, scheduled tasks,
   machine-bound tokens, vLLM model/runtime files, backups, and access
   assignments as separate server-side assets; copying these two source
   directories neither migrates nor restores them. Obtain approved access
   and provision any required development secrets or test databases
   independently on the new machine.
4. The exact tested Fix1 deployment script, its builder, and test harness were
   held in session-specific storage, not in these project directories.
   Merely copying the projects or knowing their hashes does not reproduce or
   transfer that package. If it is needed, locate, review, and securely
   archive the approved artifact separately; otherwise rebuild and retest a
   new package before requesting a deployment approval.
5. On the new machine, compare the copied layout, inspect the effective
   `AGENTS.md` and documented guideline version, and run the local checks
   below. Both components use the owner-selected
   `guidelines-for-guidelines@v2.1.0`; the API also declares
   `sections/docs@v2.1`. If the approved guideline release is unavailable,
   obtain it through the organization's approved channel rather than assuming
   an assistant-specific skill or an untagged version is installed. A
   standards migration needs separate owner approval.
6. Recheck which files are Git worktrees and whether changes exist; if not,
   establish an owner-approved private versioning/backup process before
   relying on history. Do not assume the previous machine's paths, active
   profiles, credentials, or running services.

The 2026-12-09 local review found that the current dashboard HTML, JavaScript,
CSS, and agent source matched their four recorded 2026-10-30 release source
hashes. This does not compare the entire backend source tree with the deployed
binary, prove current server state, or make the session-only release package
portable.

## Recreate the local development environment

Use the following for development and offline tests, not as a deployment
procedure:

- Install .NET 8 SDK, PowerShell 7, Node.js 18 or newer, and Python 3 available
  as `python3`. Verify Windows PowerShell 5.1 is available on a Windows test
  host for compatibility checks; Linux PowerShell and mocks cannot validate
  native Windows registry, DPAPI, scheduled-task, ACL, IIS, or Windows-auth
  behavior.
- SQL Server is needed for real database integration, not the offline
  contract/UI tests. Use an isolated, approved test database for integration;
  never point tests at a production database. Live IIS and endpoint acceptance
  require their own approved environments.
- From `central-policy-api`, run:

  ```bash
  dotnet restore CentralPolicy.sln
  dotnet build CentralPolicy.sln -c Release --no-restore
  dotnet test CentralPolicy.sln -c Release --no-build
  npm ci
  npx playwright install chromium
  npm run check:dashboard
  npm run test:ui
  ```

  The browser suite starts a Python server on `127.0.0.1:8923` and uses
  synthetic API responses. On Linux, Chromium may require separately
  installed system libraries. If dependency extraction is unreliable on a
  Windows/Nextcloud mount under WSL, use an approved local Linux workspace.
- From `windows-endpoint-agent`, run the offline smoke tests with PowerShell 7
  and, on Windows, with native Windows PowerShell 5.1:

  ```powershell
  pwsh -NoProfile -File tests/Invoke-SmokeTest.ps1
  powershell.exe -NoProfile -File tests/Invoke-SmokeTest.ps1 -AgentPath .\src\WindowsEndpointAgent.ps1
  ```

  The explicit `-AgentPath` is needed for Windows PowerShell 5.1 because the
  smoke test's parameter default does not resolve `$PSScriptRoot` there.

Historical local tests and historical deployment verification are described
in the [deployment record](01-poc-deployment.md); passing offline tests on a
new computer does not demonstrate current production health.

## Suggested first prompt for a new assistant

```text
Read central-policy-api/docs/05-project-history-and-handoff.md, both project
AGENTS.md files, and the source and runbook relevant to my requested task.
Treat dated server evidence as historical and inspect current local files
before making claims. Preserve the existing work and do not assume Git,
credentials, package artifacts, or deployment state exist on this computer.
Do local work only unless I identify a target and explicitly approve a
specific operational change. Never expose secrets or use an administrative
identity for WinRM. Explain the scope and verify the result.
My task is: <DESCRIBE THE TASK AND TARGET>
```
