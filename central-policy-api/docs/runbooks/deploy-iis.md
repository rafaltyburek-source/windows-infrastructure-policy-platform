# Runbook — deploy Central Policy API to IIS

> **Status:** 🟡
> **Owner:** Infrastructure / Windows Platform team
> **Last deployment verification:** 2026-10-30 22:40 CET (UTC+1) — limited PoC
> API/dashboard/local-agent release, files/ACLs/backups, readiness, access
> counts, and normal application-version report. Signed-in acceptance of the
> latest UI and restricted-user tests remain open.
> Production writes require separate approval.

## Purpose

Publish and deploy the API to a Windows Server IIS host while keeping secrets
outside the application package.

## Prerequisites

- Windows Server with IIS and IIS Management Tools.
- IIS Windows Authentication role service for dashboard access.
- .NET 8 Hosting Bundle and ASP.NET Core Module V2.
- .NET 8 SDK and Node.js 18 or newer on the build/test machine.
- Valid TLS certificate for `<API_HOST>` in `LocalMachine\My`.
- TCP/443 allowed to the API host.
- Bearer token available from an approved secret store.
- SQL Server connection string when database integration is enabled.

## Build

```bash
dotnet restore CentralPolicy.sln
dotnet build CentralPolicy.sln -c Release --no-restore
dotnet test CentralPolicy.sln -c Release --no-build
node --test tests/dashboard-access-ui.test.cjs
dotnet publish src/CentralPolicy.Api/CentralPolicy.Api.csproj \
  -c Release -o "<NEW_STAGING_DIR>" --no-restore
```

Replace the placeholder with a new, empty staging directory. Package its
contents; do not include secret files.

## IIS layout

| Setting | Value |
|---------|-------|
| Application directory | `C:\inetpub\CentralPolicyApi` |
| Website | `CentralPolicyApi` |
| Application pool | `CentralPolicyApi` |
| Managed runtime | No Managed Code |
| Start mode | AlwaysRunning |
| Binding | `https`, TCP/443, host `<API_HOST>`, SNI |

## Secrets

Create these files outside the application directory:

```text
C:\ProgramData\CentralPolicy\secrets\CentralPolicy__AgentToken
C:\ProgramData\CentralPolicy\secrets\CentralPolicy__Dashboard__AccessMode
C:\ProgramData\CentralPolicy\secrets\CentralPolicy__Dashboard__AllowedUsers
C:\ProgramData\CentralPolicy\secrets\ConnectionStrings__PolicyDatabase
```

`CentralPolicy__Dashboard__AllowedUsers` contains a semicolon-separated list
of individual domain users for the legacy mode; group membership is not
expanded. `CentralPolicy__Dashboard__AccessMode` is either `LegacyAllowlist`
(the default) or `SqlRoles`. Protected-file values take precedence over
environment values in this application. Use environment-specific identities;
do not commit them to the repository.

Set ACLs so only these identities can read them:

- `SYSTEM`
- local Administrators
- `IIS AppPool\CentralPolicyApi`

Never print the file contents during deployment or verification.

## PoC role-aware cutover — 2026-10-28

The role-aware DLL and migration `022` were deployed, and protected
`AccessMode` was set to `SqlRoles`. Two `Admin` and two `User` assignments,
their Windows SIDs, and matching audit events were independently checked. The
fallback list was restricted to the two approved administrators. The deployed
binary hash, preserved application configuration and directory ACL, started
site/pool, and readiness `200` were checked.

An actual administrator's `/me` and access-list calls succeeded, and an
unassigned identity was denied. The two actual `User` sessions have not yet
been tested. A latest endpoint timestamp was observed after restart; this did
not verify freshness for all seven pilots.

The Data Protection registry key had the reviewed ACL and encrypted secret
material; its fingerprint persisted across a pool stop/start. An antiforgery
token issued before restart passed validation afterward. A missing-token
probe in the restart helper was invalid because Windows PowerShell retained
the previous `X-Dashboard-CSRF` header; an independent check explicitly
removing the header returned `403`.

The operator accepted the disclosed PoC risks: no new SQL backup, no isolated
SQL Server transaction/concurrency test, unverified DBA retention-job
exclusions, and broad application SQL permissions that can alter access audit
rows. A timestamped pre-cutover application directory was reported retained,
but its continued existence and restorability were not independently tested.
Do not treat this partial verification as evidence that the future rollout
gates below have been met.

## Role-aware rollout gates

The build supports `LegacyAllowlist` for compatibility and `SqlRoles`
for `Admin`/`User` assignments. In legacy mode **all** listed users retain the
old full dashboard privileges, the role-management UI is unavailable, and the
compatibility build does not require antiforgery validation for mutations.
Do not claim restricted access until `SqlRoles` is enabled and verified.

1. Before any production write, identify the actual IIS host, application
   package, effective protected configuration, SQL instance and database.
   Review a current backup and the known-good rollback package. Obtain a
   separately approved change and maintenance window.
2. Privately inventory every existing allowlisted account and agree whether
   it becomes `Admin`, `User`, or loses access. Do not silently elevate,
   remove, or add identities. Confirm that at least one approved, enabled
   individual domain user can sign in as administrator.
3. Have the DBA review migration `022` and both access templates. Confirm the
   actual application SQL principal and its effective permissions, including
   inherited roles. It needs `SELECT`, `INSERT`, `UPDATE`, and `DELETE` on
   `central_policy.DashboardAccessAssignments`, and `SELECT` and `INSERT`
   on `central_policy.DashboardAccessAuditEvents`. It must not be able to
   update or delete access audit rows. Preserve the existing permissions needed
   by ingestion and remediation; the stale-claim worker also needs remediation
   command update and audit-insert permissions.
4. Verify that every retention or cleanup job excludes both dashboard access
   tables as well as the other protected configuration and audit tables.
   Review the job's actual definition and execution identity; do not assume
   that a disabled or previously reviewed job still has the correct scope.
5. On an isolated, restored database copy, apply
   `database/022-dashboard-access-roles.sql` and test the bootstrap,
   authorization, audit, concurrent last-admin changes, and recovery templates
   under the intended identities. Validate SQL Server transactions and grants,
   not only the SQLite-based automated tests. Verify backup and restore first.
6. Resolve each proposed account against the intended AD domain and verify
   the account is enabled and is a user, not a group, computer, local, or
   built-in identity. Compare its SID with the approved mapping. SID
   translation alone does not establish account type. Copy
   `database/templates/dashboard-access-bootstrap.sql` to a protected
   location outside the repository, replace the placeholders and add only
   the reviewed assignments. The template refuses to overwrite an existing
   assignment set and records a bootstrap audit event for each account.
7. Verify IIS Windows Authentication, the installed .NET Hosting Bundle and
   approved package versions. Confirm the ASP.NET Core Data Protection key
   ring persists across app-pool restarts and is protected from unauthorized
   access. Multiple app instances require a shared protected key ring and
   consistent application name. An ephemeral or inaccessible key ring can
   invalidate antiforgery tokens.
8. After isolated testing and separate production approval, the DBA applies
   the reviewed migration and bootstrap to the verified production database.
   Check assignments and audit events before switching the application. Do
   not store actual SIDs or account mappings in this repository.
9. Deploy the approved binary and set the protected
   `CentralPolicy__Dashboard__AccessMode` file to `SqlRoles` during the
   change window. Restart the application according to the deployment
   procedure. Changing assignments afterward takes effect on the next request
   without an app-pool restart.
10. Using approved test identities, verify the admin can view and manage
    assignments, and the restricted user can view and export intended data
    but receives `403` for access-management, baseline actions, remediation,
    and AI analysis. Confirm an unassigned identity is denied; test removal
    and re-addition only when specifically approved. Verify audit entries,
    normal ingestion, API readiness, and antiforgery after an app-pool restart.
    Do not execute real remediations as a routine access test.

In `SqlRoles` mode, dashboard API mutations require the antiforgery cookie and
`X-Dashboard-CSRF` header from `GET /api/v1/dashboard/antiforgery`. The
dashboard obtains these itself. SQL lookup failures return `503` rather than
falling back to the legacy allowlist.

## Restricted-user validation

Both pilot `User` tests remain pending. Run each test from that person's normal
Windows session, not an administrator session. Verify that
`GET /api/v1/dashboard/me` reports `User`, intended views and exports work,
and `GET /api/v1/dashboard/access/users` returns `403`. For administrative
mutation checks, use a reviewed no-write harness or an isolated test system,
obtain a valid antiforgery cookie/token, and verify that the `403` response
actually identifies the missing administrator permission. Do not approve a
baseline, submit remediation, or start analysis as a routine access test.

Some endpoints can perform a write without parsing a request body. Sending
malformed JSON is therefore not a general no-write safeguard if the account
unexpectedly has `Admin` privileges. Stop on any unexpected success and
investigate the effective role before proceeding.

For a separate CSRF check, use a verified `Admin` session and a reviewed
no-write request to an endpoint that requires JSON, such as
`POST /api/v1/dashboard/access/users` with deliberately malformed JSON. With
a valid cookie and token the request should reach JSON parsing and return
`400`; after removing the token header it should return `403` with the
request-verification-token error. Stop if either response differs.

In Windows PowerShell, a reused `WebRequestSession` can retain a previously
supplied header even when a later request omits the `-Headers` argument.
Explicitly remove `X-Dashboard-CSRF` from the session before the
missing-token check, or use a fresh authenticated session without the header.

## Administrator recovery

If no assigned administrator can sign in, do not disable authorization or
automatically fall back to the legacy list. Obtain separate DBA approval,
verify the target database and a valid approved domain-user SID, and copy
`database/templates/dashboard-access-recovery.sql` to a protected location.
The reviewed script requires an explicit `RECOVER` confirmation, adds or
promotes that one administrator, and records the database execution identity
in the audit event. Verify access and the audit row, then remove the protected
working copy according to local procedures. This is break-glass recovery,
not a replacement for the dashboard's last-admin protection.

## Dashboard-only UI deployment

Use this narrower procedure when the approved change affects only dashboard
HTML, JavaScript, and CSS and the deployed API already provides the required
routes. Do not republish the API, change protected settings, or apply SQL
migrations for a UI-only change.

1. Verify the current IIS site, physical root, API DLL, `SqlRoles`, readiness,
   source asset hashes, and ACLs through the approved read-only WinRM path.
   Verify the reviewed package SHA-256 after transfer as well as before it.
2. Obtain approval for the exact file and backup scope. Use an interactive,
   locally elevated process with the approved administrative identity for
   every server write, including transfer, staging, backup, and cleanup.
   Recheck that identity in the actual writing process. Do not authenticate
   WinRM as the administrative identity or stage files as the read identity.
3. Run the reviewed package without `-Apply` first. Its default mode verifies
   the writer identity and embedded payload only; it does not inspect the
   live IIS configuration or replace the separate read-only preflight.
4. After approval, run the package with `-Apply` and explicitly confirm
   `DEPLOY SETTINGS demo-endpoint-08.example.invalid`. It checks the original three hashes and ACLs,
   creates a timestamped backup under
   `C:\ProgramData\CentralPolicy\dashboard-backups`, writes immutable
   hash-versioned JavaScript/CSS, and atomically replaces `index.html`.
   The previous `app.js` and `styles.css` remain untouched. This avoids
   mixing old HTML with new script contents without using `app_offline.htm`
   or restarting the application.
5. Independently compare deployed bytes and ACLs against the reviewed
   package. Verify the three backup files, atomic-switch checkpoint,
   manifest, readiness, API DLL/worker, assignments, and access audit.
   Perform these reads as the WinRM identity, not the administrative writer.
6. In an approved user's normal Windows session with dashboard role `Admin`,
   refresh with `Ctrl+F5` and open **Ustawienia** beside **Odśwież**.
   Confirm the access-management section opens without making real role
   changes. Do not grant the verifier a dashboard role just to obtain a test.
   Actual restricted-user tests remain a separate acceptance requirement.

The 2026-10-30 release passed the independent technical checks at 20:44 CET
(UTC+1): deployed hashes/ACLs and backup contents matched, readiness was `200`,
the API DLL and worker were unchanged, and no new access-assignment audit
events occurred after preflight. The store still contained two `Admin` and
five `User` assignments. The operator subsequently confirmed visible changes
after refreshing a normal administrator Windows session, without changing
roles; production role mutations were not exercised. Ten native Windows
offline deployment/rollback tests and eight
Chromium scenarios with synthetic APIs passed; no live rollback was exercised.

### Dashboard-only rollback

Obtain separate rollback approval and reverify the actual local writer.
Retain the reviewed deployment package and the verified backup directory.
Run:

```powershell
& '<REVIEWED_PACKAGE_PATH>' -Apply -RollbackFrom '<VERIFIED_UI_BACKUP_DIRECTORY>'
```

Confirm `ROLLBACK SETTINGS demo-endpoint-08.example.invalid`. The package refuses to overwrite a page
changed independently after deployment. It restores only the verified prior
HTML, leaving original and versioned assets available to already-open pages.
It does not roll back API binaries, configuration, SQL, or authorization.
Verify the restored HTML and readiness through the read-only path afterward.
Do not use a pre-RBAC full-application rollback for this UI-only change.

## Limited API, dashboard and local-agent update

Use the reviewed, baseline-pinned application-version package for the approved
PoC host only. This is not a fleet installer or a replacement for the general
full-directory deployment below. It changes the API DLL/PDB, dashboard HTML,
two new immutable assets, and the local agent to `0.1.20`. It requires no SQL
migration and must not replace protected settings, agent configuration/token,
roles, or task definitions.

1. Recheck the target, HTTPS binding, deployed files/ACLs, dependencies,
   readiness, access mode/counts, and local agent/task through the approved
   read-only hop. Review the exact release and compare its SHA-256 before and
   after transfer. A pinned package must refuse a changed baseline.
2. Transfer and execute only in the approved locally elevated interactive
   administrative process on the target. Recheck the actual writer identity;
   never authenticate WinRM as ADM or stage files as the operational reader.
   The package without `-Apply` verifies identity and embedded payload only;
   it does not replace live preflight.
3. Run the reviewed package with `-Apply` and confirm
   `DEPLOY APPLICATION VERSIONS demo-endpoint-08.example.invalid`. It creates a protected timestamped
   archive under `C:\ProgramData\CentralPolicy\application-version-backups`
   and an owned `app_offline.htm`, waits for the API to unload, and atomically
   replaces only the pinned mutable files while preserving target ACLs.
   Retain unversioned and earlier immutable dashboard assets.
4. On success, the package removes only its verified maintenance marker,
   allowing IIS to restart the API. Do not interpret `ApiRestartRequired=true`
   as an instruction to perform an additional manual pool restart.
5. Independently verify expected file bytes and preserved ACLs, the new asset
   references, original backup/checkpoint contents, protected archive and
   `Applied` manifest, absence of the marker, and readiness `200`. Confirm
   configuration/task fingerprints and access counts are unchanged.
6. Wait for a normal scheduled report; do not force the task or post synthetic
   ingestion data. Check the report's runtime `AgentVersion`, collection and
   receipt timestamps, `ChromeVersion`/`NotepadPlusPlusVersion` results, and
   their normalized attributes against current machine-wide registry values.
   Missing applications should have no application fact. No baseline is
   required.
7. In an approved user's normal Windows session, refresh with `Ctrl+F5` and
   check **ExampleOrg Central Policy Dashboard**, **Agenty i usługi**, **Aplikacje**,
   and the installed application versions. Do not grant the verification
   identity a dashboard role just to obtain a test.

The Fix1 release SHA-256 is
`0E8543112FFE0EC305860ACD88AFF1F50A42877C6ACD6C579252D3757A63AB88`.
At 22:40 CET (UTC+1) on 2026-10-30, independent checks verified 78 baseline
file entries, their exact original ACLs, five directory ACLs, both new
assets, backups/checkpoints, readiness `200`, and a normal `0.1.20` report
with registry-matching Chrome and Notepad++ attributes. Configuration/task
definition, `SqlRoles` counts (`2 Admin`, `5 User`), and access-audit count
`7` were preserved. No other endpoint was upgraded. Signed-in acceptance
of this release remains open.

### Checkpoint ACL normalization and recovery

The original application-version installer rejected a checkpoint because
NTFS added the DACL `AUTO_INHERITED` control bit under the protected backup
parent. Owner, group, ACEs, permissions, and ACE inheritance were unchanged.
The same false mismatch blocked automatic recovery after the original bytes
were restored, leaving the API offline.

Fix1 masks only `DiscretionaryAclAutoInherited` when comparing internal
checkpoint descriptors. It still compares owner/group, DACL protection,
all other control flags, and every ACE. Source/target ACL guards remain exact;
do not weaken them or treat a real permission change as harmless.
Eighteen native PowerShell 5.1 offline installer/recovery tests passed,
including a protected-parent NTFS regression and negative permission cases.
These fixtures are not a live IIS rollback test.

If deployment fails, preserve the archive, manifest, and owned maintenance
marker. Do not blindly remove `app_offline.htm`, rerun normal apply, or use an
older full-application rollback that might restore unsafe legacy access.
After separate recovery approval, verify the local administrative writer,
the reviewed corrected package, and the exact failed archive, then run:

```powershell
& '<REVIEWED_PACKAGE_PATH>' -Apply -RollbackFrom '<VERIFIED_APPLICATION_BACKUP_DIRECTORY>'
```

Confirm `ROLLBACK APPLICATION VERSIONS demo-endpoint-08.example.invalid`. The package checks pinned
old/new file states, original backup bytes/ACL references, and marker ownership
before restoring or resuming; unknown intervening content must stop recovery.
Independently verify restored hashes/ACLs, marker absence, and readiness.
Recovery of the failed install was verified at 22:30 CET on 2026-10-30 before
the corrected apply. Rollback of a fully applied release remains untested live.

## Deployment procedure

1. Extract the new package into a staging directory under `C:\inetpub`.
2. Verify that `CentralPolicy.Api.dll`, `web.config`, and the runtime
   configuration exist and match the approved hashes.
3. Create `app_offline.htm` in both the current and staging application
   directories, then wait for the ASP.NET Core process to stop.
4. Rename the current application directory to a timestamped backup.
5. Move the staging directory to `C:\inetpub\CentralPolicyApi`.
6. Restore the restricted application directory ACL.
7. Create or update protected secret files before removing
   `app_offline.htm`.
8. Remove `app_offline.htm` from the new application directory.
9. Keep Anonymous Authentication enabled for agent Bearer requests and enable
   Windows Authentication for dashboard requests.
10. Verify:

   ```text
   GET https://<API_HOST>/health/live
   ```

11. After SQL configuration, verify:

   ```text
   GET https://<API_HOST>/health/ready
   ```
12. For read-only policy details, use the endpoint-detail route:

   ```text
   GET https://<API_HOST>/api/v1/dashboard/endpoints/<COMPUTER_NAME>
   ```

   This route requires an allowed Windows-authenticated dashboard identity.
   The role-aware build deployed on 2026-10-28 removes stale-claim writes from
   `attributes` and `remediation-drifts` GET handlers, but its background
   worker can still write independently. Older rollback builds may still
   perform these writes through GET handlers. Confirm the deployed version
   before choosing strictly read-only diagnostics.

## Expected responses

| Test | Expected |
|------|----------|
| Liveness | `200` |
| Readiness without SQL | `503` |
| Protected endpoint without token | `401` |
| Valid token with invalid payload | `400` |
| Valid observation with SQL ready | `202` |
| Dashboard static page | `200` for an assigned Windows-authenticated identity |
| Dashboard API without domain authentication | `401` |
| Dashboard API for an allowed domain identity | `200` |
| Restricted user submitting an administrative request in `SqlRoles` | `403` |
| `SqlRoles` access lookup when SQL is unavailable | `503`; no allowlist fallback |
| Existing Bearer read endpoint after enabling Windows Authentication | `200` |

## Rollback

1. Before switching to `LegacyAllowlist` or an older binary, review its
   effective allowlist. Every listed account would regain full legacy
   privileges, including users previously restricted to `User`. Prepare and
   approve a restricted admin-only legacy list, or keep the dashboard offline;
   never restore an unreviewed backup containing restricted users.
2. Stop the website and application pool.
3. Rename the failed application directory for investigation.
4. Rename the latest known-good timestamped backup to
   `C:\inetpub\CentralPolicyApi`.
5. Set the approved legacy configuration and confirm application and secret
   ACLs. A temporary loss of restricted-user access is preferable to silently
   granting administrative rights.
6. Start the application pool and website.
7. Verify `/health/live`, allowed administrator access, and denial for any
   account removed from the fallback list. Retain the SQL access and audit
   tables; investigate and recover them separately if necessary.

Rollback must not replace or expose the protected secret directory.

The API must be published with globalization-invariant mode disabled because
`Microsoft.Data.SqlClient` requires culture data when opening SQL connections.

The observation contract uses the check names `FirewallRules`,
`ZabbixVersion`, `QualysVersion`, `IPConfiguration`, `PendingReboot`,
`MachineUpTime`, and configured service names such as `WinLogBeat`.
Agent `0.1.20` adds optional `ChromeVersion` and `NotepadPlusPlusVersion`;
these application facts require the matching API but no SQL migration.
`PendingReboot` and `MachineUpTime` are
informational and are not baseline policy attributes. `WinLogBeat` is compared
with pilot baseline values `WinLogBeat.Status="Running"` and
`WinLogBeat.StartupType="Automatic (Delayed Start)"` unless an endpoint baseline
explicitly sets other values. Apply
`database/007-machine-uptime-and-check-names.sql` and then
`database/008-winlogbeat-service-status.sql`, followed by
`database/009-pilot-winlogbeat-policy.sql`. Apply
`database/010-winlogbeat-startuptype-human-value.sql` in environments that
already received `WinLogBeat.StartType`, before deploying the matching API
binary.

## Attribute-policy verification — historical result and safe current check

The earlier pre-cleanup deployment check used the attribute route and reported
10 `InSync` attributes for `demo-endpoint-08.example.invalid`. This is a historical result, not a
current expectation: policy rows were later found missing after the DBA
cleanup, and the recovery status has not been verified.

For a current read-only policy view after configuration recovery, use the
endpoint-detail route:

```text
GET https://<API_HOST>/health/live
GET https://<API_HOST>/health/ready
GET https://<API_HOST>/api/v1/dashboard/endpoints/<COMPUTER_NAME>
```

Expected checks:

| Check | Result |
|-------|--------|
| Liveness | `200` |
| Readiness | `200` |
| Endpoint details | `200` for an allowed Windows-authenticated dashboard identity |
| Policy state | Depends on recovered, approved configuration and the latest observation; do not hard-code an attribute count |

Dashboard dates and times are rendered in the `Europe/Warsaw` time zone.
UTC timestamps without an explicit offset are normalized as UTC before local
time conversion, and the versioned script reference avoids stale browser
cache.

An earlier attribute-fix rollback directory was recorded as
`CentralPolicyApi-backup-attribute-fix-20260818-131011`; it predates the RBAC
cutover and its present existence and restorability are not verified. Apply
the admin-only fallback safeguard before restoring any older binary.
