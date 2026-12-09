# Central Policy API — PoC deployment state

> **Status:** ⚠️
> **Last verification:** 2026-10-30 22:40 CET (UTC+1) — API/dashboard/local-agent files, ACLs, backup, readiness, access counts, and one normal application-version report
> **Last updated:** 2026-12-09 — local documentation only
> **Last updated by:** Copilot

> **Current-state limitation:** The latest release check covers only the PoC
> application host and its normal agent report, not every endpoint, recovery of
> policy/audit data, the DBA retention job, or current advisory readiness.
> Administrator rendering was operator-confirmed for the earlier settings
> release. After the application release, the owner reported mixed latest-check
> cards; signed-in acceptance and restricted-user tests remain open. Earlier
> findings remain historical unless rechecked.

## Purpose

Record the verified deployment state during SQL Server integration.

## Installed platform

The platform details are from the earlier inspection; the site and pool were
also rechecked during the limited application-version release on 2026-10-30.

| Item | Verified state |
|------|----------------|
| Operating system | Windows Server 2025 Datacenter |
| Web server | IIS installed and running |
| Hosting bundle | .NET 8 Hosting Bundle installed |
| Runtime | `Microsoft.AspNetCore.App 8.0.30` |
| IIS module | ASP.NET Core Module V2 present |
| Application pool | `CentralPolicyApi`, started |
| Website | `CentralPolicyApi`, started |
| Binding | `https`, TCP/443, SNI enabled |
| Firewall | Inbound TCP/443 allowed for the API |

## Security state — historical inspection

The certificate and token-file details in this section were not rechecked
during the RBAC cutover.

- The organization-issued TLS certificate matches `<API_HOST>` and has a
  private key.
- The Bearer token is stored in KeePass DEV and in:

  ```text
  C:\ProgramData\CentralPolicy\secrets\CentralPolicy__AgentToken
  ```

- The token file is readable only by Administrators, `SYSTEM`, and the
  `CentralPolicyApi` application pool identity.
- Secrets are not stored in the repository, deployment package, or
  `appsettings.json`.

## Historical endpoint verification

The following integration checks passed before the 2026-10-08 cleanup; they
are not a current configuration-recovery check.

| Request | Expected result | Verified |
|---------|-----------------|----------|
| `GET /health/live` | `200` | ✅ |
| `GET /health/ready` | `200` with the protected SQL connection configured | ✅ |
| Protected endpoint without token | `401` | ✅ |
| Ingestion with valid token and invalid contract | `400` | ✅ |
| Controlled agent ingestion with valid token | `202` | ✅ |
| Scheduled agent ingestion with DPAPI token | `202` | ✅ |
| Retrieve the accepted observation | `200` | ✅ |
| Dashboard static page | `200` | ✅ |
| Dashboard API without Windows credentials | `401` | ✅ |
| Dashboard API with an allowed domain identity | `200` | ✅ |

## Application versions deployment — 2026-10-30

The operator applied the reviewed Fix1 package in a locally elevated
administrative session on the PoC application host. Its SHA-256 was
`0E8543112FFE0EC305860ACD88AFF1F50A42877C6ACD6C579252D3757A63AB88`.
Independent verification at 22:40 CET (UTC+1) used read-only commands through
the approved WinRM hop, not the administrative writer identity.

The release replaced the API DLL/PDB, dashboard HTML, and local agent script.
The API DLL SHA-256 is
`48E44C158636F1ACA08228D75521D4E6A7D9B72F98CE9E7FBE564AE52E0A48C8`.
The HTML SHA-256 is
`876849AA451D18540D9B0A0F1636B761C66CC34067B11C561B20CB3BF797F4AA`.
It references `app.4af7a096e7932295.js` and
`styles.2300658d63d401ff.css`; existing unversioned and earlier immutable
assets remain available to open pages. The title is
**ExampleOrg Central Policy Dashboard**, with distinct system/network,
agent/service, and application baseline-attribute groups and separate optional
application facts. The owner later reported that latest-check cards remain
mixed; that separate grid has not been fixed.

All 78 baseline file entries matched their expected post-release hashes and
lengths; all original file ACLs and five directory ACLs were exact.
The two new assets matched the package and expected ACLs. The timestamped
application-version archive was `Applied`, restricted to `SYSTEM` and local
Administrators, and contained matching original backups and atomic-switch
checkpoints. The maintenance marker was absent, site/pool were started, and
readiness returned `200`.

The local agent is `0.1.20`; its UTF-8-with-BOM deployed script SHA-256 is
`8B8005E92047A897F4BA26C9FF874E9403CFB35F9DBD3D21C5639FE89702A482`.
A normal scheduled report collected at 22:35:01 CET and received at
22:36:35 CET contained `Pass` results for `ChromeVersion` (`156.0.8078.76`)
and `NotepadPlusPlusVersion` (`8.9.8.1`). The corresponding
`software.google.chrome.version` and `software.notepadplusplus.version`
attributes matched a fresh machine-wide registry read. They are informational;
no application policy attributes existed in SQL.

Agent configuration bytes and scheduled-task XML matched preflight.
`SqlRoles` remained active with two `Admin` and five `User` assignments and
access-audit count `7`. The package did not replace configuration/tokens,
change roles/tasks, apply a SQL migration, force an agent run, or update the
other six pilot endpoints.

The original installer failed because its checkpoint ACL comparison treated
the NTFS `AUTO_INHERITED` control bit as a permission change. Original file
bytes had already been restored, but the same false mismatch prevented the
automatic recovery from removing its owned maintenance marker. Fix1 recovery
was independently verified at 22:30 CET before the new apply. Only internal
checkpoint comparison normalizes this control bit; target ACL pinning remains
exact. Eighteen native PowerShell 5.1 offline installer/recovery tests passed,
including the protected-parent regression. Recovery of this failed install was
tested live; rollback of a fully applied release was not.

PowerShell smoke checks on 7.6.4 and native 5.1, targeted API contract/access
tests (61 passed, one pre-existing Windows-only skipped), five JavaScript
regressions, and ten Chromium scenarios passed. Browser scenarios used the
exact packaged assets with synthetic APIs. The owner later reported a
signed-in check-card grouping issue; passing acceptance of this release is
not claimed. The read identity has no dashboard assignment.
Restricted-user acceptance, other endpoint versions/freshness, broader data
recovery, model readiness, and retention remain outside this check.
See the [limited release procedure](runbooks/deploy-iis.md#limited-api-dashboard-and-local-agent-update).

## Dashboard settings deployment — 2026-10-30

The operator deployed the reviewed dashboard-only package in an interactive,
locally elevated administrative process. The script rechecked the actual
writer identity and required an explicit change confirmation. Independent
verification used the non-ADM WinRM identity through the approved jump host.

The deployment added `app.175c4ee424957dba.js` and
`styles.e3a81ba12805f1fb.css`, then atomically replaced `index.html`.
The deployed HTML SHA-256 is
`2D26B81106D8FA75CB38888C40CFD7F2D7A9834270826C336736C0485F342A7C`.
The new assets are byte-identical to the tested source files; only the HTML
resource URLs were rewritten during packaging. The original `app.js` and
`styles.css` remain unchanged for older open pages and rollback.

At 20:44 CET (UTC+1), independent read-only checks confirmed all deployed
hashes and ACLs, the unchanged original assets, and the timestamped UI backup.
The backup contains the three original files, the exact HTML displaced at
the atomic switch, and a matching deployment manifest. Its directory has
protected access for `SYSTEM` and local Administrators. Backup bytes were
verified; no live restore was performed.

The site and pool remained started, readiness returned `200`, and the API DLL
hash and IIS worker were unchanged. No `app_offline.htm` was present.
`SqlRoles` still had two `Admin` and five `User` assignments, the three
replacement-tester mappings and audit records matched preflight, and no new
assignment-audit event occurred after the preflight. The legacy list was
intentionally left unchanged: six entries, including four without an `Admin`
assignment. It must not be enabled as a restricted-user fallback.

Ten native Windows offline deployment/rollback tests and eight Chromium UI
scenarios passed against the packaged assets. The browser APIs were synthetic.
The read identity has no dashboard assignment, so the independent verifier
did not claim an automated authenticated administrator browser check or grant
itself access. The operator subsequently reported visible UI changes after
refreshing a normal administrator Windows session and confirmed that no
roles were changed. This confirms page rendering, not a production role-mutation
test. Actual restricted-user acceptance remains open.
See the [dashboard-only procedure](runbooks/deploy-iis.md#dashboard-only-ui-deployment).

## RBAC cutover and partial verification — 2026-10-28

- Migration `database/022-dashboard-access-roles.sql` was applied. Two
  `Admin` and two `User` assignments, their Windows SIDs, and matching audit
  events were independently checked. A guarded SQL-only script added the
  second `User`; it did not alter the legacy list or recycle the pool.
- The first bootstrap attempt failed with SQL error `468` because its
  verification compared role values with incompatible collations. The
  session-only bootstrap helper was corrected to use the role column's
  `Latin1_General_100_BIN2` collation; the repository migration was unchanged.
  The corrected bootstrap committed before independent verification. Do not
  rerun bootstrap against an existing assignment set.
- A persistent IIS Data Protection registry key was provisioned with the
  reviewed access for `SYSTEM`, local Administrators, and the application-pool
  identity. The key contained encrypted secret material, and its fingerprint
  remained unchanged across a pool stop/start.
- The role-aware API was deployed with protected `AccessMode=SqlRoles` and an
  admin-only legacy fallback list. The deployed `CentralPolicy.Api.dll`
  SHA-256 was
  `566FBE98C77FB9546D4415EFDCCABBB786934B98C751B531F9CE48DB1EA4AF3E`.
  The existing `web.config`, `appsettings.json`, and application-directory
  ACL were preserved and checked.
- After a target-local administrative run-as attempt returned `Access is
  denied`, the approved deployment was performed in a locally elevated
  administrative session. The approved release archive was hash-verified
  before use; remote read-only checks were used for verification.
- IIS site and pool were started; liveness and readiness returned `200`.
  An administrator successfully obtained the `Admin` grant and listed access
  assignments; an unassigned identity received `403`. Access from the two
  actual `User` identities, their view/export rights, and administrative
  denial have not yet been tested in their own sessions.
- An antiforgery token obtained before the pool restart passed validation
  afterward: a deliberately malformed JSON request reached the `400` parsing
  response. The restart helper's subsequent missing-token check reused a
  retained Windows PowerShell session header and was invalid; a separate
  check with that header explicitly removed returned `403`.
- The latest endpoint timestamp observed after the deployment and restart was
  `2026-10-28T17:16:35.1772084Z` (18:16:35 CET, UTC+1). This does not prove
  that all seven endpoints were fresh or that historical data were recovered.

The operator accepted the disclosed PoC cutover risks: no new SQL backup was
created, an isolated SQL Server transaction/concurrency test was not
completed, the DBA retention-job exclusions were not inspected, and the
application SQL login retains broad roles that can alter access audit rows.
The deployment reported retaining a timestamped pre-cutover application
directory, but its continued existence and restorability were not independently
tested. Do not treat those accepted PoC risks as cleared rollout prerequisites.

## Historical seven-endpoint freshness check — 2026-10-08

At 11:38 CEST, `/health/live`, `/health/ready`, and the dashboard returned
HTTP `200`. A read-only SQL query at 12:36:48 CEST found 127 observations
received on 2026-10-08 UTC, none in the preceding six UTC dates, and the
latest observation for each of the seven pilot endpoints was within 15
minutes (10:26–10:36 UTC). At that time this verified recent reporting only;
it did not verify policy, baseline, schedule, remediation, or audit data.

An earlier WinRM refresh failure was an access limitation at the bastion, not
an API or SQL error. No API or SQL request was made in that attempt.

## Remaining deployment and recovery work

- Reconcile missing Firewall baselines, attribute policies and assignments,
  report schedule slots, remediation commands/audit events, and retention
  audit data from a pre-cleanup backup, or recreate and approve the required
  configuration.
- Have the DBA inspect the current SQL Agent retention job in `msdb`, including
  its SQL, database context, execution identity, enabled/running state,
  schedule, retries, output, and failure notifications. Do not assume the
  previously reported disabled state is still current.
- Test the reviewed DBA job and execution context against an isolated restored
  copy. Verify the 30-day UTC cutoff, delete allowlist, latest-per-endpoint
  and baseline-source protections, audit behavior, small committed batches,
  and 14-day schedule requirements in the retention runbook.
- Verify a current backup and dry-run evidence, then obtain separate DBA
  approval before any supervised production deletion.
- Review the broad runtime database roles before production.
- Complete restricted-user checks of allowed views and denied administrative
  operations in their own normal Windows sessions. Protect access audit rows
  from update/delete by the application SQL principal and test concurrent
  last-administrator changes on an isolated SQL Server copy.
- Recheck vLLM readiness and the service identity's WSL registration. The
  2026-10-26 diagnosis found port 8000 closed and an unregistered Ubuntu
  distribution for that identity; the precise startup error was not verified.
  Any migration, service start, or task change needs separate approval.
- Expand the guarded advisory pilot or endpoint rollout only after
  configuration recovery, current reporting history, and model readiness
  have been revalidated.

## Firewall inventory pilot verification — historical, pre-cleanup

The following inventory and baseline review predates the cleanup. It does not
verify that the observed rules or approved baselines remain current.

- Migration `database/018-firewall-rule-baselines.sql` is applied to the live
  `CentralPolicy` database.
- Agent `0.1.19` is deployed on all seven pilot endpoints with one verified
  SHA-256 script hash.
- All seven endpoints reported `FirewallRules` with
  `EnabledInboundRules`; no firewall state was modified.
- Baseline capture and approval remain manual. Firewall remediation is not
  implemented.
- A live read-only source inspection through the approved WinRM jump host
  classified all enabled inbound rules on all seven pilots as
  `PolicyStoreSourceType=Local`, sourced from `PersistentStore`.
- No enabled inbound rule was classified as `GroupPolicy`, `Dynamic`, or an
  unknown source during that inspection.

| Endpoint | Enabled inbound | Local | GroupPolicy | Other |
|----------|----------------:|------:|------------:|------:|
| BASTIONOSZ | 303 | 303 | 0 | 0 |
| BASTIONWR | 455 | 455 | 0 | 0 |
| GRC-APP-TST | 200 | 200 | 0 | 0 |
| GRC-DB-TST | 169 | 169 | 0 | 0 |
| ADMIN-TOOLS | 323 | 323 | 0 | 0 |
| ADMIN-TOOLS2 | 246 | 246 | 0 | 0 |
| demo-endpoint-08.example.invalid | 160 | 160 | 0 | 0 |

### First approved-baseline drift review

| Endpoint | Added | Removed | Changed | Assessment |
|----------|------:|--------:|--------:|------------|
| BASTIONOSZ | 1 | 1 | 0 | Edge WebView mDNS rule added; Feedback Hub rule removed |
| BASTIONWR | 2 | 0 | 0 | Edge WebView mDNS rule plus a deliberate TCP/8080 baseline test rule |
| GRC-APP-TST | 1 | 0 | 0 | Edge WebView mDNS rule added after application update |
| GRC-DB-TST | 0 | 0 | 0 | In sync |
| ADMIN-TOOLS | 2 | 1 | 0 | Edge/WebView mDNS creation and GUID rotation |
| ADMIN-TOOLS2 | 1 | 1 | 0 | Equivalent Edge mDNS rule recreated under a new GUID |
| demo-endpoint-08.example.invalid | 0 | 0 | 0 | In sync |

The TCP/8080 rule is local, applies to every profile and remote address, has no
program or service restriction, and is described as a baseline-comparison
test. No process was listening on TCP/8080 during the review. The rule should
not be absorbed into a new baseline. Edge/WebView drift should remain visible
until application-generated rule churn is handled without hiding meaningful
firewall changes.

## Advisory pilot deployment — historical

These settings and successful tests describe the previous service identity.
They were not revalidated for the new identity after the 2026-10-26 outage.

- The advisory API is enabled and deployed on demo-endpoint-08.
- Semantic Kernel uses the OpenAI-compatible vLLM connector.
- The served model is `Qwen2.5-32B-Instruct-AWQ` on vLLM CPU `0.27.1`.
- The advisory endpoint accepts structured drift input and returns validated
  JSON; automatic execution remains disabled.
- The model output is limited to diagnosis, likely cause, risk, impact,
  recommendation, validation steps, and a deterministic PowerShell preview
  generated by the API allowlist.
- WSL2 was capped at 256 GB RAM, 16 GB swap, and 36 processors.
- The historical launcher used 36 CPU threads, an 8 GB KV cache, 4096-token
  context, 512 maximum batched tokens, one sequence, eager execution, and
  `MALLOC_ARENA_MAX=2`.
- demo-endpoint-08.example.invalid has 96 vCPU, 1 TB RAM, and no compute GPU. The WSL cap reserves
  capacity for Windows and IIS.
- Verification: short completion `OK` in 2.6 seconds; controlled
  `ADMIN-TOOLS` drift analysis completed in 65.6 seconds with HTTP `200`.
- vLLM readiness returned HTTP `200`, API tests passed `36/36`, and the
  controlled Zabbix drift was restored to `DelayedAutoStart=1` afterward.
- A previous long inference caused a hard VM reset when memory approached the
  allocation limit. CPU-only Qwen analysis is therefore treated as a guarded
  pilot capability.
- The dashboard now displays vLLM readiness beside `API i SQL gotowe`; the
  indicator is green only after an authenticated `/v1/models` probe succeeds.
- Advisory natural-language fields are requested in Polish; PowerShell
  previews remain technical commands.
- A 17:58 advisory request returned 503 during a demo-endpoint-08.example.invalid reboot and vLLM
  reload. The API logged `connection refused (127.0.0.1:8000)`, and the
  request was not retried automatically.

## Alignment

| Area | Repository state | System state | Result |
|------|------------------|--------------|--------|
| API binary | .NET 8 project | Role-aware build published and hash verified on 2026-10-28 | ✅ |
| Authentication | Bearer middleware | Protected endpoints verified | ✅ |
| TLS | HTTPS required | Organization certificate previously verified; current certificate state not rechecked | 🟡 |
| SQL persistence | EF Core and SQL schema prepared | Readiness healthy and a latest endpoint timestamp observed on 2026-10-28; historical recovery unverified | ⚠️ |
| Agent ingestion | Observation contract and retry spool implemented | A post-deployment endpoint timestamp was observed; all-endpoint freshness and spool state were not checked | 🟡 |
| Operator dashboard | Static UI and dashboard API | `SqlRoles` deployed; Admin and unassigned identity checked; User sessions pending | 🟡 |
| Attribute policies | Code, tests, SQL migration, backfill, and IIS deployment were verified before cleanup | The historical eight-attribute in-sync result is not current; policy rows were found missing after cleanup | ⚠️ |
| Advisory analysis | Semantic Kernel, vLLM, Qwen, strict response validation | Earlier controlled analysis verified; listener unavailable on 2026-10-26 and current readiness unverified | ⚠️ |

## SQL integration findings — historical

These findings record the earlier integration, not a current certificate or
SQL configuration inspection.

- DNS resolution and TCP/1433 connectivity from the API host are working.
- Both SQL Logins authenticate successfully when certificate validation is
  bypassed for diagnosis.
- A suitable organization-issued certificate is already installed in the
  Local Computer certificate store. Its FQDN, Server Authentication EKU,
  private key, validity period, and trust chain were verified.
- `Force Encryption` was disabled at the earlier inspection. Recheck the
  effective setting and do not change it without a separate policy decision.
- Clients using an IP address, short hostname, or alias require compatibility
  review because the certificate SAN contains the SQL Server FQDN.
- The organization-issued certificate is assigned to SQL Server and trusted
  encrypted connections succeed with `TrustServerCertificate=False`.
- `database/001-initial-schema.sql` was applied using the migration identity.
- The runtime connection string is stored outside the application directory
  with access limited to Administrators, `SYSTEM`, and the IIS application
  pool identity.
- The deployed API binary uses schema `central_policy`.
- Attribute migration `002-attribute-policies.sql` was applied through the
  protected target connection using `central_policy_api`, whose PoC role
  includes `db_ddladmin`; a dedicated migration identity remains preferred
  before production hardening.
- `/health/live` and `/health/ready` returned HTTP 200.
- Broad runtime database roles were explicitly retained for the PoC; the
  access-audit update/delete permission was confirmed again during the RBAC
  rollout and should be removed through a separately approved hardening task.

## Post-cleanup retention state — 2026-10-08

> Historical snapshot: this application-side deployment was superseded by the
> DBA-owned handoff on 2026-10-14. The task and active scripts described below
> have since been removed.

- An earlier 11:38 CEST snapshot found seven endpoint rows and 52
  observations, with the newest `ReceivedAtUtc` at 09:31 CEST. The later
  12:36:48 CEST query found 127 observations for 2026-10-08 UTC and all seven
  endpoints' latest reports within 15 minutes. Recent reporting resumed, but
  the preceding six UTC dates had no observations; the earlier reporting gap
  remains a historical data gap.
- Live rows for `FirewallBaselines`, `AttributePolicies`, `PolicyAttributes`,
  `EndpointPolicyAssignments`, `ReportScheduleSlots`, `RemediationCommands`,
  `RemediationCommandAuditEvents`, and `RetentionRuns` were absent in the
  post-cleanup audit. Restore them from a pre-cleanup backup where possible;
  otherwise recreate and approve required configuration.
- The operator reported the DBA SQL Agent job disabled, the pre-cleanup backup
  verified, and isolated restored-copy dry-run/Apply testing completed. These
  reports have not been independently inspected and do not verify the current
  DBA job. The SQL application account cannot inspect job metadata in `msdb`;
  DBA confirmation is the source of truth until read-only visibility is
  provided.
- Migration `database/020-safe-observation-retention.sql` was applied to
  `ExampleOrg_CM` at 17:55 CEST. The retention runtime and installer were deployed,
  and `CentralPolicy-ObservationRetention` was registered with a dry-run
  action and verified disabled. The previous task definition and script were
  preserved in timestamped backups.
- The deployment preflight found the protected
  `ConnectionStrings__RetentionDatabase` file missing and stopped before the
  SQL retention dry-run. As of that deployment, the separate
  `central_policy_retention` SQL login, its grants, and protected connection
  file were still pending. The exact-principal isolated-copy test and
  production dry-run were open gates; no production purge or Apply-mode
  schedule activation had occurred.
- The batch-500 application runner was unsafe to reuse and was removed during
  the 2026-10-14 handoff. Current DBA-job acceptance gates are in
  [`runbooks/observation-retention.md`](runbooks/observation-retention.md).

## Retention ownership handoff — 2026-10-14

The disabled `CentralPolicy-ObservationRetention` task was unregistered, and
the active runner and installer were removed after timestamped copies of the
task XML and both scripts were preserved and verified. No observations were
deleted and no SQL login, grant, or schema change was made during this
withdrawal. Migration `020` and its `RetentionRuns` table and supporting
indexes remain in place.

The DBA-owned SQL Agent job was last reported disabled on 2026-10-08. Its
current definition and state have not been independently verified. Do not run
or enable it until a DBA has reviewed the job and completed the restored-copy,
backup, audit, and alerting gates in
[`runbooks/observation-retention.md`](runbooks/observation-retention.md).

## Controlled agent test — historical

- The test used an isolated temporary configuration, token, log, and empty
  spool directory.
- IIS recorded HTTP `202` for the ingestion request.
- SQL contains one new observation with four associated check results.
- Firewall, IP configuration, Qualys, and Zabbix checks all returned `Pass`.
- The observation retrieval endpoint returned HTTP `200`.
- The isolated test spool remained empty after delivery.
- The 516 existing historical spool files were fingerprinted before and after
  the test and remained unchanged.
- The scheduled task was restored to its prior enabled state.

## Historical replay and scheduled-agent cutover

- A scheduled run added one observation after the controlled test, increasing
  the historical spool from 516 to 517 valid files.
- All 517 files were submitted sequentially. Each local file was removed only
  after the API returned HTTP `202`.
- SQL increased by 517 observations and 2,068 check results during the replay.
- The deployed `agent.json` now points to the approved HTTPS API URL.
- The API token is protected with Windows DPAPI `LocalMachine` scope. The token
  file grants read access to `SYSTEM` and full control to Administrators.
- A manual scheduled-task run as `SYSTEM` completed with result code `0`.
- The validation run added one observation and four check results; all checks
  returned `Pass`.
- The first subsequent automatic run at 10:41 CEST also completed with result
  code `0`, added one observation and four results, and left the spool empty.
- The retry spool remained empty and the 5-minute scheduled task is enabled.
- SQL contained 520 observations and 2,080 check results after the automatic
  validation.

## Firewall inventory

- The agent reports all enabled inbound firewall rules, including both
  `Allow` and `Block`, in the existing read-only `FirewallRules` check.
- The central API stores baseline revisions through migration
  `database/018-firewall-rule-baselines.sql`.
- Baseline capture is initially `PendingApproval`; dashboard approval records
  the authenticated approver. No firewall rule is modified by this workflow.
- The endpoint dialog previews five rules and expands to the complete list.
- Each rule is collapsed by default behind a disclosure triangle. Opening a
  rule shows its normalized filters and other collected fields without forcing
  the operator to scroll through all rule details.
- The dashboard also exposes read-only firewall drift with counts for added,
  removed, and changed rules. No firewall write operation is exposed.
- Inventory and drift are enclosed in one bordered dashboard panel with the
  same spacing and visual accent as the remaining check cards.
- Firewall fact rendering is lazy: the endpoint dialog initially builds only
  compact rule summaries. Detailed fact rows and the expanded full list are
  generated on demand after the corresponding disclosure is opened.

## Operator dashboard

- The dashboard is deployed at `https://<API_HOST>/dashboard/`.
- IIS Windows Authentication is enabled while Anonymous Authentication remains
  enabled for agent Bearer requests.
- In the deployed `SqlRoles` mode, dashboard API authorization uses SQL
  assignments for authenticated individual Windows SIDs. Anonymous requests
  are challenged; assigned users receive their role on `/api/v1/dashboard/me`.
  Only administrators can manage access or submit dashboard mutations.
- The protected `CentralPolicy__Dashboard__AllowedUsers` file is the legacy
  fallback, not the role store. As verified during cutover, it contains only
  the two approved administrators; every listed identity would receive full
  legacy privileges if the old mode or binary were restored.
- The overview exposes fleet counters, failed and unreported nodes, an
  eight-day observation chart, endpoint filters, report history, and detailed
  check results.
- Dashboard dates and times are rendered in the `Europe/Warsaw` time zone.
- UTC timestamps without an explicit offset are normalized as UTC in the
  dashboard before local-time conversion.
- Existing Bearer API access remained functional after enabling Windows
  Authentication.
- The IIS Windows Authentication role service is installed and protected
  dashboard settings are stored outside the application package.
- Earlier dashboard and attribute deployments recorded timestamped rollback
  directories and an eight-attribute `InSync` result. These are historical;
  neither restorability nor post-cleanup policy recovery has been verified.

## Final dashboard and remediation verification — historical

- The dashboard startup failure was caused by `exportDrifts` being scoped
  inside `refreshDrifts`; this raised a browser `ReferenceError` before the
  initial API request. The function was moved to the correct scope.
- The fixed dashboard asset was deployed with the cache-busting reference
  `app.js?v=20260820-1745-dashboard-startup-fix`.
- The dashboard deployment backup is
  `CentralPolicyApi-backup-dashboard-20260820-174638`.
- IIS application pool `CentralPolicyApi` was restarted and verified as
  started.
- Final checks returned HTTP `200` for liveness, readiness, the dashboard
  page, and the authenticated overview API. The overview reported `7/7`
  healthy endpoints.
- The latest dashboard package was published to IIS and verified with HTTP
  `200`; the `CentralPolicyApi` application pool is started and serves the
  grouped firewall panel.
- The lazy firewall rendering package was published to IIS and verified with
  HTTP `200`; the application pool remains started.
- Stale remediation claims older than 30 minutes are reconciled to
  `Failed` with an audit event. demo-endpoint-08.example.invalid subsequently completed the approved
  remediation with `Pending → Claimed → Succeeded`; the endpoint verified
  `WinLogBeat.StartupType=Automatic (Delayed Start)`.
- A 24-hour stability monitoring period was started after this verification.

## Final attribute-policy milestone — historical, pre-cleanup

The policy and rollback state below has not been revalidated after the
cleanup or the 2026-10-28 cutover.

- SQL migration `database/002-attribute-policies.sql` is applied in `ExampleOrg_CM`.
- Historical observations were backfilled with 4,175 normalized attributes.
- The demonstration policy `demo-endpoint-08-demonstration-baseline` is active for
  `demo-endpoint-08.example.invalid`.
- The deployed API loads the latest observation attributes explicitly before
  evaluating policy state.
- Drift evaluation is deterministic and read-only. `ManualApproval` creates a
  proposed action but does not execute PowerShell or modify endpoint state.
- The rollback directory recorded at that time was
  `CentralPolicyApi-backup-attribute-fix-20260818-131011`.
- The five-minute deployment rollback directory recorded at that time was
  `CentralPolicyApi-backup-5min-20260820-145656`.

The five-minute API deployment was recovered and redeployed on `demo-endpoint-08.example.invalid`
after an incomplete staging copy. At that time the package contained
`CentralPolicy.Api.dll`, the application pool was started, `/health/live` and
`/health/ready` returned HTTP `200`, and the allocator returned
`WindowMilliseconds=300000`. Protected double-underscore secret files were
mapped to the expected configuration keys.
