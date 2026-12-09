# Central Policy API documentation

> **Guidelines:** `guidelines-for-guidelines@v2.1.0` + `sections/docs@v2.1` (versions declared in `AGENTS.md`)
>
> This refresh retains the declared `v2.1` section by owner choice and uses
> that released section, not untagged guideline content. Newer local guideline
> tags exist, up to `v4.5.1`; the current remote tag could not be checked.
> No guidelines migration was performed.
>
> Deployment verification evidence was collected using read-only operations
> through a broad-permission operational account. The verifier made no server
> writes. A dedicated read-only identity is recommended for future
> documentation refreshes.

**Owner:** Infrastructure / Windows Platform team<br>
**Last verification:** 2026-10-30 22:40 CET (UTC+1) — independent API/dashboard/local-agent file, ACL, backup, readiness, access-count, and normal application-report checks on one PoC host; not a fleet, advisory, or retention refresh

The project handoff and related wording were updated from local sources on
2026-12-09. No live system was checked during that documentation work; the
verification timestamp above is unchanged.

## Documentation status

| # | Document | Status | Source → System | System → Source |
|---|----------|--------|-----------------|-----------------|
| 00 | [Architecture](00-architecture.md) | ⚠️ | ✅ Pilot architecture and role-aware deployment recorded | ⚠️ Post-cleanup recovery and current advisory readiness are not verified |
| 01 | [PoC deployment state](01-poc-deployment.md) | ⚠️ | ✅ Application-version release, protected backup, readiness, and normal 0.1.20 report verified on one host | ⚠️ Signed-in acceptance of the latest UI, restricted-user tests, and configuration recovery remain open |
| 02 | [Roadmap](02-roadmap.md) | ⚠️ | ✅ Pilot capabilities, one-host application inventory, and partial RBAC rollout are recorded | ⚠️ Agent updater, check-card grouping, User tests, vLLM recovery, SQL hardening, and retention gates remain open |
| 03 | [Attribute policies](03-attribute-policies.md) | ⚠️ | ✅ Optional application observations verified without creating a baseline | ⚠️ Latest-check cards remain mixed; general policy recovery and file-backed rollout were not rechecked |
| — | [Dashboard screenshots](dashboard-screenshots.md) | ℹ️ | ✅ Sanitized portfolio gallery for fleet overview, endpoint search, and access management | ℹ️ Illustrative UI examples; they are not current operational verification |
| 04 | [Remediation workflow](04-remediation-workflow.md) | ⚠️ | ✅ One-time workflow was previously verified | ⚠️ Post-cleanup remediation/audit data recovery is not verified |
| 05 | [Project history and handoff](05-project-history-and-handoff.md) | 🟡 | ✅ Local sources, prior evidence, portability, and open work documented | ⚠️ Current deployment, recovery, and fleet state were not rechecked |
| — | [IIS deployment runbook](runbooks/deploy-iis.md) | 🟡 | ✅ Limited API/dashboard/agent release, ACL regression fix, backup, and failed-install recovery verified | ⚠️ Signed-in acceptance, SQL hardening, and rollback of a fully applied release remain open |
| — | [SQL Server TLS runbook](runbooks/configure-sql-tls.md) | 🟢 | ✅ Trusted certificate and validated connection were previously confirmed | ℹ️ TLS state was not rechecked in this refresh |
| — | [Observation retention runbook](runbooks/observation-retention.md) | ⚠️ | ✅ Application task, runner, and installer removed; migration 020 schema objects retained | ⚠️ DBA SQL Agent job definition, execution identity, restored-copy test, 14-day schedule, and alerting are not verified |
| — | [Troubleshooting](troubleshooting.md) | ⚠️ | ✅ Checkpoint ACL false mismatch resolved; earlier findings retain their evidence dates | ⚠️ Actual User tests, vLLM readiness, lockout state, and data recovery remain unverified |

## Symbol legend

| Symbol | Meaning |
|--------|---------|
| 🟢 | Complete and verified |
| 🟡 | Partial; remaining work is identified |
| ⚠️ | Known discrepancy or issue requiring attention |
| ✅ | Alignment confirmed |
| ℹ️ | Informational or intentionally planned |

## Current milestone — 2026-10-30

The application-version release updates the API, dashboard, and only the
local PoC agent to `0.1.20`. Independent verification at 22:40 CET (UTC+1)
confirmed readiness `200`, the expected deployed files and preserved ACLs,
valid original backups/checkpoints, and no maintenance marker. A normal
scheduled report collected at 22:35:01 CET and received at 22:36:35 CET
contained passing Chrome and Notepad++ checks. Their normalized attributes
matched the live machine-wide registry: Chrome `156.0.8078.76` and Notepad++
`8.9.8.1`.

The dashboard is branded **ExampleOrg Central Policy Dashboard**. It groups baseline
system/network, agent/service, and application attributes and shows optional
application facts without a baseline; SQL contained no application policy
attributes. The owner later reported that latest-check cards still mix these
categories; correcting that separate grid remains open.
Configuration, task definition, and existing access counts were preserved
(`2 Admin`, `5 User`, access-audit count `7`). No SQL migration, role change,
forced agent execution, or fleet rollout was performed.

The first installer encountered a false atomic-checkpoint ACL mismatch after
the original bytes had been restored, leaving its owned maintenance marker.
Recovery with the reviewed Fix1 package was independently verified before the
new apply. Fix1 normalizes only the checkpoint's `AUTO_INHERITED` metadata;
original target ACL checks remain exact. Eighteen native PowerShell 5.1
offline installer/recovery tests, five JavaScript regressions, ten packaged
Chromium scenarios, and the targeted API contract/access tests passed
(61 passed, one pre-existing Windows-only test skipped).

The latest UI has not passed signed-in acceptance; the owner reported the
mixed check-card issue, while automated browser scenarios used synthetic APIs.
Other pilot versions/freshness, policy recovery,
advisory readiness, and retention were not rechecked. See
[deployment evidence](01-poc-deployment.md#application-versions-deployment--2026-10-30)
and the [limited release procedure](runbooks/deploy-iis.md#limited-api-dashboard-and-local-agent-update).

## Dashboard settings milestone — 2026-10-30

The dashboard settings dialog was deployed through a reviewed local
administrative process, using immutable JavaScript/CSS and an atomic HTML
switch. Independent read-only checks confirmed the new hashes and preserved
ACLs, unchanged original assets, valid timestamped backup, readiness `200`,
and the unchanged API DLL and worker. `SqlRoles` still contained two `Admin`
and five `User` assignments; no new assignment-audit event occurred after
preflight.

The legacy list was intentionally unchanged and still contains six entries,
including four without an `Admin` assignment. Do not interpret that list as
an approved restricted-user fallback. The technical verification did not
exercise a signed-in administrator browser session: the read identity has no
dashboard assignment. The operator subsequently confirmed visible changes
after refreshing a normal administrator Windows session and reported no role
changes. Actual restricted-user tests remain open; automated browser tests
used synthetic APIs. See the
[dashboard-only procedure](runbooks/deploy-iis.md#dashboard-only-ui-deployment).
Fleet freshness, data recovery, advisory readiness, and retention were not
rechecked by this UI deployment.

## RBAC milestone — 2026-10-28

The role-aware API was deployed to the PoC IIS host and the protected
configuration was set to `SqlRoles`. Migration `022`, two `Admin` and two
`User` assignments, their Windows SIDs, and matching audit events were
independently verified. An authenticated administrator received the `Admin`
grant and could list access assignments; an unassigned identity received
`403`. Tests in the two actual `User` sessions remain outstanding. The legacy
fallback was reduced to the approved administrators before cutover.

The deployed binary and preserved application-configuration hashes were
verified, and readiness returned `200`. The latest endpoint timestamp found
after deployment and the pool restart was 2026-10-28 18:16:35 CET (UTC+1);
the freshness of every pilot endpoint was not checked in that operation.
The encrypted Data Protection key was present before and after the restart,
with an unchanged fingerprint; a pre-restart antiforgery token was accepted
after restart. The restart test's subsequent missing-token check was flawed
because Windows PowerShell retained the request header; a separate
missing-header check returned `403`. See the
[IIS runbook](runbooks/deploy-iis.md) for the remaining validation.

A read-only advisory diagnosis on 2026-10-26 found no vLLM listener and a
failed startup task. Its service identity did not have the Ubuntu
distribution registered, while the previous identity did. This is a
plausible startup cause, not a confirmed error from the vLLM log. No WSL
migration or vLLM restart was performed, and current model readiness was not
rechecked. See [troubleshooting](troubleshooting.md).

On 2026-10-14, the application-host task was confirmed disabled, idle, and the
only scheduled task referencing the runner. The task was unregistered, and
the active runner and installer were removed after the task XML and both
scripts were copied to the existing backup directory and hash-verified. A
separate post-change check confirmed the task and active files are absent, no
scheduled task references the retention scripts, and the backups remain
valid. No database cleanup, SQL login/grant change, or schema rollback was
performed; migration `020` and its audit table/indexes remain.

The operator last reported the DBA SQL Agent job disabled on 2026-10-08. Its
current definition, state, owner, schedule, and notifications have not been
independently verified. Configuration and audit recovery from the earlier
cleanup also remains unverified. Follow the ordered recovery gates in
[the roadmap](02-roadmap.md) and the
[DBA-owned observation-retention runbook](runbooks/observation-retention.md).

## Historical pilot implementation notes (pre-cleanup unless dated)

The complete scheduled path from endpoint agent through HTTPS API to SQL Server
was verified at the time. The historical spool was replayed successfully, the permanent token
is protected with DPAPI machine scope, and a scheduled-task validation run as
`SYSTEM` completed with all four checks passing and no queued files. The
reporting cadence is 5 minutes.

The attribute model is implemented in the API and dashboard. It extracts
normalized observed attributes from each report, compares them with an
assigned baseline policy, and reports `InSync`, `Drift`, or `Missing`.
Remediation now has an approved, one-time workflow for configured Windows
service attributes. It is deployed and verified on the seven pilot endpoints;
broader production rollout remains a separate scope.

Firewall inventory migration `018-firewall-rule-baselines.sql` was applied in
the live database. Agent `0.1.19` was synchronized across all seven pilot
endpoints on 2026-08-21, and each reported enabled inbound rule inventory then.
Baseline preparation and approval remain operator-controlled; no firewall write
operation is enabled.

Windows service attributes are now generic: the endpoint agent receives
`AttributePrefix` and `ServiceName` entries under `WindowsServices`, while the
API normalizes each result to `.Status` and `.StartupType`. Future service
baselines can be created from
`database/templates/ensure-windows-service-policy.sql` without adding new
extractor code.

The final attribute-aware deployment was verified after applying migration
`002-attribute-policies.sql` and backfilling historical observations. demo-endpoint-08.example.invalid
is included in the pilot endpoint inventory and uses the
`Pilot-WinLogBeat-baseline` policy in `ManualApproval` mode.
The rollback package recorded for that deployment was
`CentralPolicyApi-backup-attribute-fix-20260818-131011`.
The five-minute API package was recovered and redeployed after an incomplete
IIS staging copy. Liveness and readiness both return HTTP `200`, and the live
allocator returns `WindowMilliseconds=300000`. Runtime secrets are loaded
from protected secret files while the deployed `appsettings.json` retains
placeholders.
The central operator dashboard is deployed with IIS Windows
Authentication and preserves Bearer authentication for endpoint agents.
Dashboard dates and times are rendered explicitly in the `Europe/Warsaw` time
zone, including `Last seen` and observation history.

The dashboard normalizes UTC timestamps without an explicit `Z` suffix as UTC
before converting them to Warsaw local time. The versioned dashboard script
reference prevents browsers from reusing an older cached formatter.

The firewall endpoint detail view groups the inventory and read-only drift
sections inside one bordered panel with the same spacing and green accent as
the other check cards. Each rule uses a native expandable disclosure control:
the collapsed row shows the action, name, and protocol, while the expanded
content shows the normalized rule fields and filters. The full-list disclosure
remains available for inventories larger than five rules.

Firewall rule details are rendered lazily in the browser. Opening an endpoint
does not build the fact panels for every rule; individual facts and the full
list are created only after the operator expands them.

The historical source review on all seven pilot endpoints found that every
enabled inbound rule reported `PolicyStoreSourceType=Local` and
`PolicyStoreSource=PersistentStore`. No `GroupPolicy`, `Dynamic`, or unknown
source was detected then. This finding does not establish the current state
or by itself approve the rules as intended baseline content.

The first post-approval drift review found two endpoints in sync and five with
drift. Most differences are Microsoft Edge/WebView mDNS rule creation or GUID
rotation after application updates. One broad local TCP/8080 rule is explicitly
described as a baseline-comparison test and has no active listener; it is not
recommended for inclusion in a new baseline. No firewall change was performed
during the review.

Deterministic baseline evaluation now supports one centrally managed JSON file
per endpoint FQDN. The API validates the file identity and typed attribute
values before comparing them with the latest observation. SQL policy
assignments remain as a migration fallback until all approved baseline files
are imported and revision-tracked.

The WinLogBeat migrations add `WinLogBeat.Status` and
`WinLogBeat.StartupType` as baseline service attributes with default pilot
values `"Running"` and `"Automatic (Delayed Start)"`. Migration
`database/009-pilot-winlogbeat-policy.sql` assigns the dedicated
two-attribute policy to the pilot servers. Migration
`database/014-add-demo-endpoint-08-to-pilot-baseline.sql` includes demo-endpoint-08.example.invalid in the same
pilot baseline and deployment scope. The demo-endpoint-08.example.invalid agent configuration also
requires `ScheduleEndpointPath` for the
central slot allocator. Migration
`database/010-winlogbeat-startuptype-human-value.sql` migrates any earlier
`WinLogBeat.StartType` SQL data. Observation and drift evaluation are
read-only for the service; approved service remediation is a separate,
restricted workflow.

Migration `database/011-pilot-zabbix-services-policy.sql` extended the pilot
policy with `ZabbixAgent.*` and `ZabbixAgent2.*`. At that time the pilot
endpoints had `Zabbix Agent` installed as `Automatic` and did not have
`zabbix_agent2`. Corrective migration
`database/012-remove-zabbix-agent2-baseline.sql` removes both `ZabbixAgent2.*`
attributes from the baseline. Current agent and API behavior omits uninstalled
services from observations entirely.

Report timing now uses a central SQL-backed allocator. The scheduled task is
anchored to a common five-minute boundary, while the API assigns each
endpoint FQDN a stable unique slot in the `0..299999` millisecond range. The
endpoint agent persists that slot locally and reuses it after retries or
restarts. Migration `017-report-schedule-5-minute-window.sql` migrates
existing assignments to the shorter window.

Pilot deployment updates (historical):

- demo-endpoint-08.example.invalid is now the seventh pilot endpoint and uses the same agent,
  5-minute schedule, service configuration, and `Pilot-WinLogBeat-baseline`
  as the other pilot endpoints.
- Migration `014-add-demo-endpoint-08-to-pilot-baseline.sql` moved demo-endpoint-08.example.invalid to the
  shared pilot policy. Its legacy agent configuration was completed with
  `ScheduleEndpointPath`.
- Windows service observations omit services that are not installed. The
  agent no longer emits `Failed` results for absent services, and the API
  ignores legacy `NotInstalled` service results.
- The agent was deployed to all seven pilots and the API to the central host.
  Agent and API hashes were verified then; API tests passed `32/32` and the
  PowerShell smoke test passed.
- The approved Windows-service remediation workflow is deployed to the seven
  pilot endpoints and central API. It supports allowlisted service
  `Status`/`StartupType` changes, one-time commands, endpoint verification,
  audit events, and dashboard approval state.
- Migrations `015-remediation-commands.sql` and
  `016-remediation-estimated-execution.sql` create the command/audit schema and
  estimated execution timestamp.
- The dashboard now contains `Drifty konfiguracji`, with endpoint/attribute
  filtering, observed/baseline values, approval status, approve buttons, and
  CSV export of the filtered list.
- Approval from the drift list refreshes the list without opening endpoint
  details. Overview status cards also render the matching interactive server
  list.
- Pilot agent token synchronization and explicit Bearer-header handling were
  deployed after `401 Unauthorized` remediation-pull failures were diagnosed.
- The dashboard left navigation now contains `Wyszukiwanie`. It matches
  case-insensitive fragments of endpoint names or attribute names from the
  latest observation and exports the filtered results as CSV. The export uses
  the endpoint FQDN.
- Navigation now includes `Strona główna`, which restores the complete
  dashboard. Selecting `Przegląd`, `Serwery`, or `Wyszukiwanie` hides the
  other dashboard sections.

## Final stabilization update — 2026-08-20

- The dashboard outage was traced to a browser-side
  `ReferenceError: exportDrifts is not defined`. The function had been
  accidentally nested inside `refreshDrifts`, so dashboard initialization
  failed before the first overview request.
- `app.js` was corrected, the asset reference was cache-busted with
  `app.js?v=20260820-1745-dashboard-startup-fix`, and the package was
  redeployed to IIS. The rollback directory is
  `CentralPolicyApi-backup-dashboard-20260820-174638`.
- Final validation returned HTTP `200` for `/health/live`,
  `/health/ready`, the dashboard page, and the authenticated overview API.
  The overview contained seven healthy pilot endpoints.
- Remediation reconciliation now marks a `Claimed` command older than 30
  minutes as `Failed`, records the explanatory result, and appends an audit
  event. Existing stale commands were reconciled.
- demo-endpoint-08.example.invalid remediation completed successfully:
  `Pending → Claimed → Succeeded`. The endpoint verified
  `WinLogBeat.StartupType=Automatic (Delayed Start)`.
- A 24-hour stability-monitoring period is in progress for API health,
  dashboard availability, pilot report freshness, and remediation lifecycle.

## Advisory pilot and resource safeguards — historical

The following runtime settings and successful tests were recorded for the
previous WSL service identity. They are not verified as effective for the
new service identity; see the 2026-10-26 diagnosis above.

- `Microsoft.SemanticKernel.Connectors.OpenAI` version `1.80.0` is used for
  the OpenAI-compatible vLLM connector.
- The deployed model is `Qwen2.5-32B-Instruct-AWQ` on vLLM CPU `0.27.1`.
- demo-endpoint-08.example.invalid has 96 vCPU and 1 TB RAM and no compute GPU.
- WSL2 was capped at 256 GB RAM, 16 GB swap, and 36 processors. The
  memory-safe launcher used 36 CPU threads (`0-35`), an 8 GB KV cache,
  4096-token context, 512 maximum batched tokens, one sequence,
  `MALLOC_ARENA_MAX=2`, and eager execution. Prefix caching is not treated as
  a host-memory limit.
- Advisory output is limited to validated diagnosis, cause, risk, impact,
  recommendation, validation steps, and a deterministic allowlisted
  PowerShell preview.
- `MaxTokens` is capped at 320 for the advisory request.
- A short smoke test returned `OK` in 2.6 seconds. A full controlled drift
  analysis completed in 65.6 seconds without a subsequent VM reset.
- The vLLM `/v1/models` readiness endpoint returned HTTP `200`; API tests
  passed `36/36`, and the deployed API health endpoints returned HTTP `200`.
- The dashboard shows the vLLM readiness state beside `API i SQL gotowe` and
  disables AI analysis buttons until the authenticated readiness probe
  succeeds.
- Natural-language advisory fields are requested in Polish; technical names,
  values, and PowerShell commands remain unchanged.
- A 17:58 advisory request returned HTTP `503` during a demo-endpoint-08.example.invalid reboot. The
  API logged `connection refused (127.0.0.1:8000)` while vLLM was restarting;
  this was a runtime-availability event, not a dashboard defect.
- The controlled `ADMIN-TOOLS` drift was restored after analysis; the
  endpoint returned to `DelayedAutoStart=1`.
- A prior long CPU-only inference caused a hard reset under severe memory
  pressure; this is documented as a deployment limit, not as a supported
  automatic remediation path.
- Successful remediation now displays `Remediacja wykonana` and cannot be
  approved again in the dashboard; failed remediation remains retryable.

At the earlier pilot rollout, agent `0.1.19` was synchronized across seven
endpoints. It included defensive `IPConfiguration` gateway parsing for
Windows objects without `NextHop` and a canonical runtime version field.
The later one-host `0.1.20` release is recorded in the current milestone above.

The advisory dashboard probes the authenticated vLLM `/v1/models` endpoint.
The green indicator beside `API i SQL gotowe` means that the model is ready
for inference; loading, timeout, authentication, and connection states remain
non-ready and disable the AI analysis buttons. Advisory model text is
requested in Polish, while technical names and PowerShell commands remain
unchanged.

The remediation UI no longer opens endpoint details after approval and blocks
duplicate approval after `Succeeded`, displaying `Remediacja wykonana`.
Remediation click handling stops event propagation so approval cannot trigger
the endpoint-details handler.

demo-endpoint-08.example.invalid was expanded to 96 vCPU and 1 TB RAM. The previous WSL2 setup was
capped at 256 GB RAM, 16 GB swap, and 36 processors. Its vLLM launcher used 36 bound
CPU threads (`0-35`), `OMP_NUM_THREADS=36`, an 8 GB CPU KV cache,
`max-model-len=4096`, `max-num-batched-tokens=512`, `max-num-seqs=1`,
eager execution, and `MALLOC_ARENA_MAX=2`. This preserves host capacity for
Windows and IIS rather than allowing the model runtime to consume the full
machine.

An advisory attempt at 17:58 returned HTTP 503 because demo-endpoint-08.example.invalid rebooted at
17:58:20 and vLLM was still loading when IIS handled the request. Application
logs recorded `connection refused (127.0.0.1:8000)`, not a model response or
dashboard defect. The readiness indicator was added to make this state
visible before another analysis is started.

Firewall inventory is implemented as a read-only capability in agent `0.1.19`.
After rollout, the
`FirewallRules` result includes all enabled inbound `Allow` and `Block` rules,
their normalized filters, and a stable SHA-256 rule key. The dashboard shows
the first five rules with an expandable full list. A current snapshot can be
prepared as a pending baseline and explicitly approved by a domain user; the
approver is recorded and no firewall remediation is enabled.

The first four rollout stages are implemented as read-only behavior: collect
the seven-endpoint pilot, review `Local/GPO` source and exceptions, then
compare each current inventory with the latest approved baseline. Drift is
classified as added, removed, or changed rules; no firewall rule can be
modified by this flow.

## Database retention incident and replacement — 2026-10-08

> Historical snapshot: the application-side task and scripts described below
> were removed on 2026-10-14. See the current milestone above and the
> DBA-owned retention runbook for current requirements.

- The DBA-owned `ExampleOrg_CM_Retention` job completed a cleanup that also removed
  Firewall baselines, attribute policies and assignments, report schedule
  slots, remediation commands/audit events, and retention audit rows. These
  configuration and audit records must be recovered from a pre-cleanup backup
  or recreated; observation retention does not recreate them.
- The job was reported disabled by the operator. The application account
  cannot independently read SQL Agent schedule metadata in `msdb`.
- The updated `CentralPolicy-ObservationRetention` task was registered
  disabled with a dry-run action and later removed on 2026-10-14. Its task
  definition and active scripts were preserved in verified timestamped
  backups; the batch-500 runner must not be reused.
- An earlier 11:38 CEST snapshot found seven endpoint rows and 52
  observations, with the newest `ReceivedAtUtc` at 09:31 CEST. The later
  12:36:48 CEST read-only query found 127 observations for that UTC date and
  all seven endpoints' latest reports within 15 minutes. The later result
  confirms recent reporting only; it does not restore the missing history or
  configuration.
- The database had approximately 143 GB allocated to its data file and a
  12.9 GB log file after cleanup. Do not configure recurring shrink. DBA
  should review internal free space and log reuse separately.
- Migration `database/020-safe-observation-retention.sql` was applied to
  `ExampleOrg_CM` at 17:55 CEST. The deployed runner defaults to read-only preview,
  refuses databases other than `ExampleOrg_CM`, protects Firewall baseline source
  observations and each endpoint's latest observation, and deletes only
  eligible observation results/attributes and parent observations in small
  committed batches. It is guarded by the dedicated SQL principal and
  object-level permissions rather than the API login.
- The operator reported that the pre-cleanup backup was verified and that
  dry-run/Apply tests completed on an isolated restored copy. These reports
  have not been independently inspected and do not verify the current DBA
  SQL Agent job. As of this historical snapshot, the application-side
  exact-principal test remained open because `central_policy_retention`, its
  grants, and the protected connection file were not provisioned.
- Migration `020` and the disabled dry-run task had been deployed at that
  time. The exact-principal isolated-copy test and production dry-run were
  still open gates; no production purge or Apply-mode schedule had been
  enabled. This application-side approach was superseded on 2026-10-14.
