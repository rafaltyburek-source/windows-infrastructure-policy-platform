# DBA-owned observation retention

> **Status:** ⚠️ Job requirements documented; the live SQL Agent job is not independently verified<br>
> **Owner:** Database Administration / Infrastructure<br>
> **Last updated:** 2026-10-28

> **Verified withdrawal (2026-10-14):** The application-host scheduled task,
> runner, and installer were removed after the task was confirmed disabled and
> no other task referenced the runner. The task XML and both scripts were
> preserved in the existing backup directory and verified. No SQL cleanup or
> schema change was performed during this withdrawal. Migration `020` and its
> `RetentionRuns` table and supporting indexes remain in place.
>
> The DBA-owned `ExampleOrg_CM_Retention` SQL Agent job was last reported disabled
> on 2026-10-08. Its current status, definition, execution identity, schedule,
> and notifications have not been independently checked. A DBA must inspect
> the job before any run; do not assume it is safe or disabled.

This runbook defines acceptance criteria for a DBA-owned SQL Agent job. It is
not an executable SQL script or an approval to delete production data. The
Windows scheduled task, application-host runner, and installer were removed.
There is no supported application-side retention connection; do not provision
one.

## Ownership and migration history

- SQL Agent is the only supported execution path for recurring observation
  cleanup. The API and endpoint agent do not own retention.
- Migration `database/020-safe-observation-retention.sql` was applied to
  `ExampleOrg_CM`. Preserve its audit table and indexes; do not drop or recreate
  them as part of the ownership change.
- Keep migrations `019` and `020` as historical deployment artifacts.
  `019` is not a supported deployment step.
- `database/021-observation-retention-permissions.sql` grants permissions to
  the former application-side principal. It is not the DBA job installation
  procedure and must not be applied for this design without separate DBA
  review.
- The rollback removed no observations, did not change SQL logins or grants,
  and did not alter database schema.

## Retention policy and delete allowlist

Use a fixed 30-day window based on `central_policy.Observations.ReceivedAtUtc`.
Capture one UTC cutoff at the start of each run
(`DATEADD(day, -30, SYSUTCDATETIME())`) and use that same cutoff for every
batch. An observation is eligible only if
its `ReceivedAtUtc` is strictly earlier than the cutoff and both protections
below pass:

1. Keep the newest observation for every endpoint. Use a deterministic
   tie-breaker such as `ReceivedAtUtc DESC, Id DESC`.
2. Keep every observation referenced by
   `central_policy.FirewallBaselines.SourceObservationId`, regardless of age.

The job may delete only these rows, in dependency order:

1. `central_policy.ObservationAttributes` for selected eligible observations;
2. `central_policy.ObservationResults` for those observations; and
3. the corresponding parent rows in `central_policy.Observations`.

Do not delete endpoints, firewall baselines, policies, policy attributes,
endpoint assignments, report schedule slots, remediation commands, remediation
audit events, dashboard access assignments or access audit events, or rows in
`central_policy.RetentionRuns`. Migration `022` and dashboard access
assignments with audit events were verified during the 2026-10-28 rollout;
the live DBA job's exclusions have not been independently checked. Do not
rely on cascading deletes. Never use `TRUNCATE` or configure recurring
`DBCC SHRINKFILE`.

## Job identity and fail-closed guards

- The job must assert `DB_NAME() = N'ExampleOrg_CM'` before reading candidates and
  again before every batch. Stop on any other database.
- Use a dedicated, reviewed SQL Agent execution identity with only the
  object-level permissions needed to select observations, child rows,
  baselines, and retention audit rows; delete only the three allowlisted
  observation tables; and write the run audit. Do not use `sysadmin`,
  `db_owner`, `db_datawriter`, or the retired application login as a shortcut.
- Before deleting, validate the expected tables and columns, the
  non-cascading foreign keys from results and attributes to observations, and
  the baseline-source foreign key and supporting indexes. Fail closed if the
  schema differs or a required object is missing.
- Prevent overlapping runs with a database-scoped application lock or an
  equivalent single-instance guard. Do not kill unrelated SQL sessions or
  switch the database to `SINGLE_USER`.

## Batching and transaction safety

- Start with no more than **10 observations per transaction**. An earlier
  batch-500 application purge contributed to a SQL incident; do not increase
  the initial batch without measured restored-copy results and DBA approval.
- Select and revalidate each batch's eligibility and protections in the same
  short transaction. Delete attributes, results, then observations, and
  commit that batch before selecting the next one.
- Use `SET XACT_ABORT ON` and explicit `TRY/CATCH` rollback handling. Keep
  transactions bounded; do not wrap the complete retention run in one large
  transaction.
- Set DBA-reviewed limits for batch count, total observations, elapsed time,
  command timeout, and log usage. If a limit is reached while eligible rows
  remain, mark the run failed, alert the DBA, and stop. Do not silently report
  success or automatically expand limits.

## Dry-run, backup, and restored-copy gate

Before any production deletion:

1. Have a DBA inspect the SQL Agent job in `msdb`: enabled/running state,
   complete T-SQL or stored procedure, database context, owner/proxy,
   schedule, retry behavior, output logging, and failure notifications.
   Keep it disabled until the remaining gates pass.
2. Take and verify a current full backup, then restore it to an isolated test
   database or instance. Test the exact reviewed job definition with an
   equivalent least-privilege execution context restricted to that copy; do
   not use a production credential or point a test job at production.
3. Run a dry-run that performs no observation deletes and reports the fixed
   UTC cutoff, eligible observation count, dependent result/attribute counts,
   protected latest-per-endpoint and baseline-source counts, date range, and
   any configured safety-limit comparison.
4. Apply the job to the restored copy in small committed batches. Compare
   before/after counts and prove that only eligible observation rows and
   their child rows changed. Confirm all latest observations, baseline sources,
   configuration, remediation history, and audit rows remain intact. Measure
   duration, blocking, transaction-log use, and remaining eligible rows.
5. Review the evidence and obtain separate approval before a supervised
   production run. Verify a fresh backup again immediately before that run.

Committed batches cannot be rolled back as one operation. The recovery plan
must use the verified backup; never promise that a failed later batch restores
earlier commits.

## Durable audit and alerting

Migration `020` defines `central_policy.RetentionRuns` with `Id`,
`StartedAtUtc`, `CompletedAtUtc`, `CutoffUtc`, `RetentionDays`, `BatchSize`,
`DeletedObservations`, `DeletedResults`, `DeletedAttributes`, `Status`, and
`ErrorMessage`. Verify that this exact table exists before relying on it; do
not have the recurring job create or alter schema.

- Persist a run record with its cutoff and limits, then record final counts,
  completion time, and `Running`, `Succeeded`, or `Failed` status.
- A failed batch must roll back its data changes and still leave a durable
  failure record written after rollback. Keep audit rows outside the purge
  allowlist.
- Preserve SQL Agent step output and enough job history for investigation.
  Notify the DBA operator on job failure, a safety-limit stop, audit-write
  failure, or an unexpected candidate count. Do not log credentials or
  connection strings.

## Recurrence and post-run verification

After the supervised production run is accepted, configure a genuine
**14-day** SQL Agent schedule. For example, use a weekly schedule with a
two-week recurrence on Sunday at 03:00 in the documented SQL Server time zone.
Verify the schedule's recurrence factor and next-run time; a weekly Sunday
schedule is not equivalent. Keep the job disabled until the DBA explicitly
enables it after approval.

After every run, verify the durable audit counts and status, that the database
remains `ONLINE`, `MULTI_USER`, and writable, that no unexpected blocking or
log-reuse condition remains, and that API readiness and endpoint ingestion
recover normally. Stop the job and investigate before retrying any failure.
Do not use database shrink as a routine response to space reclaimed by
deletion.
