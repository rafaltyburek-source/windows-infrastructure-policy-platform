# Architecture — Windows Endpoint Agent

**Status:** 🟡 In progress<br>
**Owner:** Infrastructure / Windows Platform team<br>
**Environment:** Windows Server endpoints<br>
**Management:** PowerShell scripts<br>
**Last updated:** 2026-10-30

## Purpose

The endpoint agent collects a small, defined set of configuration observations
from Windows Server VMs and physical servers and sends them to a central
service. It is designed for approximately 500 endpoints and applies only the
approved, allowlisted Windows service remediation workflow.

## Components and flow

```text
Windows Task Scheduler
        |
        v
WindowsEndpointAgent.ps1 --> HTTPS central API --> SQL Server / AI platform
        |
        +--> local spool when the API is unavailable
        |
        +--> one approved service command per cycle --> local verification --> API result
```

| Component | Role | Location |
|-----------|------|----------|
| Scheduled Task | Starts the collector every 5 minutes as `SYSTEM`, anchored to a common five-minute boundary | Endpoint |
| PowerShell agent | Runs the configured read-only checks, including operational facts and Windows service definitions | `src/WindowsEndpointAgent.ps1` |
| Agent release | Canonical runtime version included in every observation | `0.1.20`; verified on the PoC application host only |
| Schedule allocator | Assigns and persists one unique millisecond slot per endpoint FQDN | Central API + SQL Server |
| Local spool | Buffers observations during outages | `C:\ProgramData\WindowsEndpointAgent\spool` |
| Central API | Accepts versioned JSON observations | `<CENTRAL-HOST>` |
| AI and SQL platform | SQL observation persistence and a guarded advisory pilot; current model readiness unverified | Central server |

## Execution flow

1. The task starts under `SYSTEM` and repeats every 5 minutes.
2. The agent loads non-secret configuration and the DPAPI-protected token.
3. If no valid slot is present, it requests one from the central API and writes
   the returned value to `agent.json`.
4. It waits until the assigned slot in the aligned 5-minute UTC window.
5. Queued observations are sent first, in filename order.
6. Firewall, Zabbix, Qualys, optional machine-wide Chrome/Notepad++ versions,
   IP configuration, Windows Update reboot, machine uptime, and each configured
   Windows service status/startup check run. Absent applications are omitted.
7. The current observation is posted over HTTPS.
8. One approved remediation command is pulled during the normal cycle. The
   agent validates endpoint identity, service configuration, attribute, allowed
   value, baseline reference, and current observed value.
9. The agent applies only the requested status or startup type, verifies it
   locally, and reports the result.
10. If delivery fails, the current observation is written to the local spool.

During the pilot rollout, endpoint tokens were synchronized with the API and
the remediation pull request was hardened to trim the protected token and
construct the `Bearer` authorization header explicitly. This resolved the
observed pilot `401 Unauthorized` pull failures.

The allocator stores `FullyQualifiedDomainName` as the stable identity and
enforces uniqueness for both the endpoint and its slot. The available slot
range is `0..299999` milliseconds, which is sufficient for the planned fleet
and avoids the collision probability of a 30-slot minute hash. A retry or
agent restart reuses the existing assignment.

The `0.1.19` pilot release was synchronized across all seven pilot endpoints
on 2026-08-21. The `0.1.20` update and its normal application-version report
were verified on the PoC application host on 2026-10-30 at 22:40 CET (UTC+1),
with configuration and task definition preserved. Other pilot endpoints were
not upgraded or rechecked; this is not fleet-wide synchronization.
The firewall check includes every enabled inbound rule, for both `Allow` and
`Block`, with normalized filters and a stable SHA-256 `RuleKey` for future
drift comparison. Collection is read-only and does not change local firewall
state.
The `IPConfiguration` check handles interfaces whose gateway object is absent
or does not expose `NextHop`; those interfaces report no gateway instead of
failing the complete check. Rollouts preserve endpoint-specific configuration,
verify the script SHA-256 and runtime/report version. Preserved configuration
version metadata is not authoritative.

## Security

- The central URL must use HTTPS.
- The API token is encrypted with Windows DPAPI using machine scope.
- The token file is readable by `SYSTEM` and local Administrators only.
- The agent does not execute scripts or arbitrary commands received from the
  central service.
- The agent does not modify firewall, network, Zabbix, Qualys, or Windows
  service configuration except for a validated, approved service status or
  startup type command.

## Central integration and remaining work

The central API persists observations in SQL Server and provides deterministic
drift evaluation and a guarded Semantic Kernel/vLLM/Qwen advisory pilot.
On 2026-10-26 the vLLM listener was unavailable; current model readiness was
not rechecked during the 2026-10-28 dashboard rollout. Broader exception
analysis, policy proposals, and pre-deployment impact assessment remain
future work. AI output must remain outside the endpoint trust boundary and
cannot execute arbitrary commands.
