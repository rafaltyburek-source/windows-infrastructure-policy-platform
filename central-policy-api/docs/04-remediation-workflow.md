# Approved Windows service remediation workflow

> **Status:** ⚠️
> **Last verification:** 2026-08-21 18:41 CEST (UTC+2)
> **Last updated:** 2026-10-28 — role-aware build note only
> **Last updated by:** Copilot

> **Current data note (2026-10-08):** A post-cleanup audit found remediation
> command and audit rows missing. Their restoration has not been verified.
> The latest endpoint-freshness query did not inspect remediation state; the
> successful lifecycle below is historical, not a current data-integrity check.
> The role-aware build was deployed and hash-verified on 2026-10-28, but
> current remediation data and a new end-to-end command lifecycle were not
> verified during that deployment.

## Safety boundary

The dashboard can approve only a currently drifted, configured Windows service
attribute. The API allowlist maps service attribute prefixes to Windows service
names. The only permitted attributes are `Status` and `StartupType`, with these
values:

- `Status`: `Running`, `Stopped`
- `StartupType`: `Automatic`, `Automatic (Delayed Start)`, `Manual`, `Disabled`

The API never executes PowerShell and never accepts scripts or arbitrary
commands.

## Flow

1. An authenticated dashboard administrator opens endpoint details and selects
   **Approve remediation to baseline** on a drifted service attribute.
2. The API re-evaluates the latest observation against the active baseline,
   validates the configured service and value allowlists, and records the
   approver, baseline reference, expected observed value, and expiry.
3. The command is stored as `Pending` and can be claimed once by the matching
   endpoint through `POST /api/v1/endpoint-remediation/pull`.
4. During its normal reporting cycle, the endpoint validates its computer name,
   FQDN, configured service definition, attribute, baseline reference, and
   current observed value before changing the local service.
5. The agent applies only the requested service status or startup type, reads
   the service again, and posts a success or failure result.
6. The API changes the command to `Succeeded` or `Failed` and appends audit
   events for approval, claim, and completion.

Commands expire after 24 hours and active duplicate commands for one endpoint
attribute are rejected. A claimed command is not reused after completion.
While a command is `Pending` or `Claimed`, the dashboard disables approval for
that attribute and displays the estimated execution time. After `Succeeded`,
the dashboard displays `Remediacja wykonana` and keeps approval disabled; the
same completed command cannot be submitted again through the UI. A `Failed`
command may still be retried explicitly.

Claims older than 30 minutes are treated as abandoned. The API reconciles
them to `Failed`, stores an explanatory result, and appends an audit event.
This prevents a lost endpoint execution from leaving the dashboard
permanently in `Claimed`.

In the role-aware build deployed on 2026-10-28, dashboard GET routes do not
trigger reconciliation. An API background worker checks stale claims once
per minute while the process is running; an explicit approval also reconciles
before creating a command. An atomic status check prevents reconciliation from
overwriting a concurrently reported result. The worker can write independently
of a GET request. An older rollback build may still reconcile from
`attributes` and `remediation-drifts` GET requests; verify its version before
using those routes for read-only diagnostics.

In `SqlRoles` mode only `Admin` may approve remediation. `User` can inspect
drift and status but cannot submit an approval. `LegacyAllowlist` retains the
previous equal permissions for every allowlisted identity.

The dashboard also provides a **Drifty konfiguracji** view listing all
remediable service attributes across endpoints, their observed and baseline
values, current approval status, and the approval action.
The view supports filtering by endpoint, attribute, observed value, and
baseline, plus CSV export of the filtered rows. Approval from this view
refreshes the row in place without opening endpoint details. Event propagation
is stopped for remediation buttons so approval cannot open the endpoint-details
dialog.

The workflow was deployed on the seven pilot endpoints; their current versions
and an end-to-end remediation were not rechecked during the RBAC deployment.
A pilot issue in which agents received `401 Unauthorized` while pulling
commands was resolved by synchronizing the protected agent token and
deploying explicit Bearer-header handling. No arbitrary PowerShell payload is
accepted.

The workflow was revalidated on 2026-08-20 using demo-endpoint-08. The approved
`WinLogBeat.StartupType` change completed successfully through
`Pending → Claimed → Succeeded`, and the endpoint verified
`Automatic (Delayed Start)`.

## API contracts

Agent requests use the existing bearer token:

```text
POST /api/v1/endpoint-remediation/pull
POST /api/v1/endpoint-remediation/<COMMAND_ID>/result
GET  /api/v1/dashboard/remediation-drifts
```

Dashboard approval uses authenticated Windows dashboard access:

```text
POST /api/v1/dashboard/endpoints/<COMPUTER_NAME>/remediation-approvals
{"attributeName":"WinLogBeat.Status"}
```

The SQL objects are created by
`database/015-remediation-commands.sql` and
`database/016-remediation-estimated-execution.sql`.
