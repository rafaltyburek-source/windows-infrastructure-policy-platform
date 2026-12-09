# Windows Endpoint Agent Specification

## Goal

Provide a small endpoint-side collector for approximately 500 Windows
machines. SQL Server persistence and the guarded Semantic Kernel/vLLM/Qwen
advisory pilot belong to the separate central service, not the endpoint
agent; current model readiness is unverified.

## Execution model

1. Windows Task Scheduler starts the agent as `SYSTEM`.
2. The task repeats every 5 minutes from a common five-minute boundary.
3. On first run, the agent obtains a stable `ReportScheduleSlotMilliseconds`
   assignment in the `0..299999` millisecond range from the central API and
   persists it in `agent.json`. A stale or invalid slot/window is requested
   again.
4. The agent waits for that slot in the aligned 5-minute UTC window.
5. The agent executes the configured local checks and creates one versioned JSON
   envelope.
6. It retries queued observations before sending the current observation.
7. Failed observation deliveries remain in the spool directory.
8. During the same normal cycle, the agent pulls at most one approved
   one-time Windows service remediation command, validates it against endpoint
   identity and local configuration, applies the allowlisted change, verifies
   the result, and reports completion.

## Data contract

Each result has:

- `Name`
- `Status`: `Pass`, `Fail`, or `Error`
- `CheckedAtUtc`
- `Details`

The envelope includes the computer name, fully qualified domain name, OS
caption, agent version, and result list. The FQDN identifies the central
baseline file for the endpoint. The API may provide only an approved,
one-time service command. It contains a configured service name, service
attribute, baseline reference, expected current value, and desired value; it
never contains PowerShell or executable code.

`AgentVersion` is a canonical runtime value defined in the agent script. The
current generation is `0.1.20`; it is versioned for every functional change.
A normal report from one PoC host was verified on 2026-10-30. The other six
pilot endpoints were not upgraded or rechecked in that release. Preserved
configuration metadata does not override the runtime/report version.

### Optional installed applications

`ChromeVersion` and `NotepadPlusPlusVersion` are optional results. Discovery
reads the explicit HKLM `Registry64` and `Registry32` uninstall views and
matches Google Chrome or Notepad++ product names; Chrome Beta/Dev/Canary,
per-user installations, and portable applications are outside scope.
`Win32_Product` is not used.

For an installed application, a `Pass` result contains `Installed=true`,
`Scope="Machine"`, a nonblank `Version`, the distinct sorted `Versions` array,
and `Products` entries with `DisplayName`, `PSPath`, and `RegistryView`.
`Version` joins multiple versions with `, `. An absent application emits no
result. An unreadable installed version emits a named `Error`; a registry-read
failure emits `InstalledApplications` `Error`. Errors are logged, not replaced
with an invented version.

The central extractor accepts only passing, installed, nonblank-version
results as `software.google.chrome.version` and
`software.notepadplusplus.version`. These latest-report facts are visible
without a baseline; omission in a newer report removes the previous fact.
This addition requires the matching API but no schema migration, automatic
policy creation, application update, or new remediation capability.

## Technical decisions

| Decision | Rationale |
|----------|-----------|
| PowerShell only | Available on Windows Server without a new runtime |
| Scheduled Task | No resident process or service is required |
| JSON over HTTPS | Simple central API integration and easy versioning |
| DPAPI machine scope | Allows `SYSTEM` to read the token without plain text |
| Local spool | Prevents transient central outages from losing observations |
| Central schedule allocator | Assigns unique millisecond slots without endpoint-side collision decisions |
| Standard Zabbix executable path | Reads the version from the fixed agent executable; Qualys installation paths vary |
| Configured Windows service status | Reads each configured service name case-insensitively and reports observed `Status` and Windows display `StartupType`; absent services are omitted |
| Approved service remediation | Validates and applies only `Status` or `StartupType` changes for a configured service, then verifies and reports the result |
| Observation-only operational facts | `PendingReboot` and `MachineUpTime` are reported for visibility and never enforced by a baseline |
| Optional application versions | Explicit machine-wide uninstall registry views; absent applications are omitted and no MSI inventory query or per-user scan is required |
| Firewall inventory | Reads all enabled inbound Windows Firewall rules, including `Allow` and `Block`, and reports normalized filters with a stable SHA-256 `RuleKey` |

Windows service definitions are configured in `agent.json` under
`WindowsServices`. Each entry contains an `AttributePrefix` and the Windows
`ServiceName`. The agent emits `<AttributePrefix>.Status` and
`<AttributePrefix>.StartupType`; the baseline supplies the desired values.
If a configured service is not installed, the agent emits no check result for
that service, so it is not shown as a failed observation or evaluated as an
observed attribute.
The canonical delayed-start representation is the human Windows display text
`Automatic (Delayed Start)`.

`IPConfiguration` must tolerate Windows `Get-NetIPConfiguration` results where
an IPv4 gateway object is absent or does not expose `NextHop`. Such an
interface reports an empty gateway list instead of failing the entire check.

`FirewallRules` continues to evaluate firewall profiles and configured required
rules. It additionally reports `EnabledInboundRules` and
`EnabledInboundRuleCount`. The inventory is read-only; the central API stores a
reviewable baseline snapshot and never changes firewall state.

## Not in this milestone

- DSC enforcement
- Arbitrary remote command or script execution
- SQL Server client code on endpoints
- AI calls from endpoints
- Certificate enrollment and mutual TLS
