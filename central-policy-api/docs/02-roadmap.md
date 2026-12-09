# Central Policy API — roadmap

> **Status:** ⚠️
> **Last updated:** 2026-12-09 — local documentation only
> **Last updated by:** Copilot

## Purpose

Define the staged path from the current ingestion PoC to the target policy and
AI-assisted platform.

## Milestones

| Milestone | Scope | Status |
|-----------|-------|--------|
| 1. Endpoint collector | PowerShell checks, local spool, HTTPS delivery to seven pilot endpoints | 🟡 Normal 0.1.20 report verified on one PoC host on 2026-10-30; the other six versions/freshness were not rechecked |
| 2. API runtime | ASP.NET Core, IIS, TLS, Bearer authentication | 🟢 |
| 3. SQL persistence | Database schema, runtime identity, ingestion storage | ⚠️ Latest endpoint timestamp was observed after the 2026-10-28 deployment; a six-day history gap was found on 2026-10-08 |
| 4. End-to-end PoC | Scheduled observations stored and returned by API | 🟡 All seven endpoints had a report within 15 minutes on 2026-10-08; no full-fleet freshness check was made during the later deployment |
| 5. Operator dashboard | Fleet state, reports, filters, Windows Authentication | 🟡 Admin access and unassigned-user denial checked on 2026-10-28; real restricted-user tests remain open |
| 6. Policy model | Baseline attributes, policy attributes, endpoint assignments | ⚠️ Code is deployed; post-cleanup policy rows were found missing and recovery is not verified |
| 7. Drift detection | Deterministic comparison before AI analysis | ⚠️ Previously verified in the pilot; current baseline/policy state is not verified |
| 8. AI analysis | Semantic Kernel, vLLM, Qwen 32B advisory pilot | ⚠️ vLLM listener was absent on 2026-10-26; current readiness unverified; automatic execution disabled |
| 9. Approval workflow | Human review of drifted Windows service attributes | ⚠️ Workflow deployed; post-cleanup command and audit data recovery is not verified |
| 10. Controlled remediation | One-time allowlisted service execution with verification and audit | ⚠️ Workflow deployed; post-cleanup command and audit data recovery is not verified |
| 11. Firewall inventory | Enabled inbound rule snapshots with reviewable baselines | ⚠️ Inventory capability deployed; post-cleanup baseline recovery is not verified |
| 12. DBA-owned observation retention | 30-day UTC cleanup with latest/baseline-source protections and audited SQL Agent execution | ⚠️ Application task and scripts retired; migration 020 schema retained; DBA job implementation not verified |
| 13. Dashboard access roles | Admin/User roles, SID-based assignments, audit, access management, and read-only viewer operations | 🟡 Deployed in the PoC; Admin and unassigned-identity checks passed; User-session tests and SQL hardening remain open |
| 14. Optional application inventory | Machine-wide Chrome/Notepad++ versions, grouped baseline attributes, ExampleOrg dashboard branding | 🟡 One-host release and real attributes verified; latest-check card grouping and signed-in acceptance remain open; wider rollout is not authorized |

## Next local implementation work

1. Build a safe agent updater that preserves configuration, token, task, slot,
   spool, logs, and ACLs with tested backup and rollback. The current installer
   is not an update procedure.
2. Separate service/agent and application cards in the actual endpoint
   latest-check grid; baseline-attribute and application-fact grouping alone
   does not meet the owner's request.

Both tasks remain pending and require independent validation; deployment and
rollout require separate approval. See the
[project handoff](05-project-history-and-handoff.md#known-issues-and-open-work)
for the complete consolidated backlog.

## Current verified state

On 2026-10-30 at 22:40 CET (UTC+1), the limited API/dashboard/local-agent
release was independently verified on the PoC application host. Its normal
`0.1.20` report contained Chrome and Notepad++ versions matching the registry
and normalized SQL attributes. Readiness was `200`; configuration/task
definition and access counts were preserved. No migration, automatic baseline,
or other endpoint update occurred. Signed-in acceptance of the latest UI is
not yet recorded. See the [deployment evidence](01-poc-deployment.md#application-versions-deployment--2026-10-30).

On 2026-10-28, migration `022`, the role-aware IIS build, `SqlRoles`, and an
admin-only fallback were in place. By 2026-10-30 the retained fallback list
included identities without an `Admin` role, which legacy mode would grant full
privileges. The Admin grant and access list succeeded,
an unassigned identity received `403`, and the latest post-restart endpoint
timestamp found was 18:16:35 CET (UTC+1). Tests in both actual `User` sessions
and SQL least-privilege hardening remain open.

At 12:36:48 CEST on 2026-10-08, a read-only SQL query found 127 observations
received on that UTC date, none in the preceding six UTC dates, and all seven
endpoints' latest observations within 15 minutes. Neither this historical
full-fleet check nor the later latest timestamp confirms that policy,
baseline, schedule, or remediation/audit data were restored after the cleanup.

On 2026-10-26, the vLLM task was configured under a different service
identity, which lacked the Ubuntu distribution registration found for the
previous identity; port 8000 was not listening. This is a plausible cause,
but the startup error was not confirmed in logs. No WSL migration or restart
was performed, and current model readiness remains unverified.

The operator reports that the pre-cleanup backup was verified and isolated-copy
dry-run and apply tests were completed. These reports have not been
independently inspected and do not verify the current DBA SQL Agent job. The
operator also reported that the DBA cleanup job is disabled; its current SQL
Agent state and definition have not been independently verified.

Migration `020` was applied to `ExampleOrg_CM` on 2026-10-08. The disabled
`CentralPolicy-ObservationRetention` task and its active runner and installer
were removed on 2026-10-14 after timestamped backups were verified. No
observation deletion, SQL login/grant change, or schema rollback occurred;
the `RetentionRuns` table and supporting indexes remain.

## Recovery and rollout gates

1. Reconcile the missing policy, Firewall baseline, report-slot, and
   remediation/audit data from the pre-cleanup backup, or recreate and approve
   the required configuration. Do not overwrite current observations.
2. Have the DBA inspect the SQL Agent job in `msdb`; verify its exact command,
   target database, execution identity, enabled/running state, recurrence,
   retry policy, output logging, and failure notifications. Keep it disabled
   until review and testing pass.
3. Test the reviewed job with its intended execution context on an isolated
   restored copy. Verify the 30-day UTC cutoff, delete allowlist, newest
   observation and baseline-source protections, per-batch audit, and
   small-transaction limits. Compare protected configuration and audit rows
   before and after.
4. Take and verify a current full backup, review dry-run counts and date
   ranges, and obtain separate approval before one supervised production run.
5. Only after that run is accepted, enable a genuine 14-day SQL Agent schedule
   with failure alerting and post-run health checks. Do not recreate the
   Windows task or configure recurring file shrink.

Separately, test both restricted users from their own normal Windows sessions
with a valid antiforgery token; verify allowed views and denied administrative
operations without running a real remediation. Review the application SQL
principal's broad permissions and protect the access audit rows. Complete
isolated SQL Server concurrency and transaction tests before a wider rollout.

Recheck the advisory task, per-user WSL registration and effective resource
limits before proposing recovery. Export, import, startup, or task changes
require separate approval; preserve the existing distribution until a tested
recovery plan is accepted.

Expansion beyond the seven-endpoint pilot and any broader advisory rollout
remain out of scope until configuration recovery, reporting history, and
current vLLM readiness have been revalidated.

## Historical pilot plan (superseded by the 2026-10-08 cleanup)

> The following paragraphs record pre-cleanup plans and deployments. They are
> retained as history, not as the current next-action list.

The deterministic policy milestone was being finalized:

1. `database/002-attribute-policies.sql` remains applied and verified;
2. `database/003-endpoint-fqdn.sql` adds the endpoint identity required for
   per-server baselines;
3. one centrally managed JSON baseline file is selected by endpoint FQDN;
4. typed values are validated and compared without AI;
5. the SQL policy assignment remains a migration fallback;
6. service remediation is limited to the approved one-time workflow with audit records;
7. the live rollout still requires importing and verifying the approved
   baseline file for each pilot endpoint.

Firewall inventory migration `database/018-firewall-rule-baselines.sql` is
applied in the live database. Agent `0.1.19` is deployed on all seven pilot
endpoints with the identical verified script hash. Each pilot has reported a
passing `FirewallRules` result containing `EnabledInboundRules`; baseline
capture and approval remain intentionally manual, and firewall remediation is
not enabled.

The operator dashboard now presents firewall inventory and drift in one
bordered panel. Individual rules remain collapsed until selected, while the
existing five-rule preview and expandable full-list control limit scrolling.

The next scope is to extend policies to endpoint groups and exceptions. This
must preserve deterministic evaluation and the current `ManualApproval`
boundary.

The advisory pilot is available for a drifted attribute through the dashboard.
It is bounded to structured JSON, validates the model response, and uses
deterministic API-generated PowerShell previews. It cannot execute scripts,
approve remediation, or change endpoint state. Broader rollout requires
additional stability monitoring. At the time, the WSL2 memory/CPU cap was
intended to reserve host capacity; its effective value for the later service
identity has not been verified.

The dashboard shows vLLM readiness next to the API/SQL health status and
disables advisory buttons until an authenticated `/v1/models` probe succeeds.
Advisory prose is requested in Polish; PowerShell previews remain unchanged.

The firewall inventory milestone is read-only. It captures all enabled inbound
`Allow` and `Block` rules, presents five lines with an expandable full list,
and requires explicit approval before a snapshot becomes the endpoint
baseline. Automated firewall remediation is out of scope.

The current stage also compares the latest report with the approved baseline
and classifies rule additions, removals, and property changes without changing
endpoint state. Pilot collection and source/exception review remain required
before any future firewall remediation design.

The next approved dashboard work includes:

1. ~~a search field matching case-insensitive fragments of endpoint names or
   attribute names, with immediate result filtering~~ — 🟢 deployed on
   demo-endpoint-08.example.invalid;
2. ~~CSV export of the filtered endpoint list~~ — 🟢 deployed on demo-endpoint-08.example.invalid;
3. ~~an explicit `Approve remediation to baseline` action for Windows service
   attributes only~~ — 🟢 deployed on the seven pilots;
4. ~~configuration drift view with filtering and CSV export~~ — 🟢 deployed on
   demo-endpoint-08.

The remediation workflow creates an auditable, one-time API command. The
endpoint agent pulls the command, validates the approved endpoint, attribute,
and baseline value, applies only the allowed Windows service `StartupType` and
`Status` changes, verifies the result, and reports success or failure.
Arbitrary PowerShell received from the API remains prohibited.

The reporting pilot also includes migration `004-report-schedule-slots.sql`
and the central allocator endpoint. Before rollout beyond the pilot, apply the
migration, install the common five-minute task anchor, and verify that each pilot
FQDN retains one unique slot after retries and agent restarts.

## Design constraints

- Deterministic policy evaluation must precede LLM interpretation.
- LLM output is advisory and cannot directly trigger endpoint changes.
- Remediation requires explicit approval, audit records, and rollback.
- Endpoint agents never receive arbitrary executable content from the API.
