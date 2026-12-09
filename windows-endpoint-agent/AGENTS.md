# Windows Endpoint Agent

> **Template:** `guidelines-for-guidelines@v2.1.0`
> **Repository owner:** Project Maintainers
> **Sections:** —
> **Last updated by:** Copilot

## Purpose

This project contains the lightweight PowerShell agent deployed to Windows Server
VMs and physical servers. It reports configuration observations to a central
HTTPS API. The only supported remediation of monitored system state is the
separately approved, allowlisted Windows service workflow described below.

## Change safety

- Do not add credentials, tokens, private keys, or production hostnames to the repository.
- Remediation is permitted only through the approved, one-time Windows service
  workflow. Never add arbitrary command execution or broaden the service and
  attribute allowlists.
- Changes affecting the scheduled task, collected data, or API contract require review.
- Test deployment on one non-production machine before wider rollout.
- The installer overwrites runtime configuration and changes ACLs before
  creating the scheduled task. It is not a safe updater for an existing agent.

## Runtime

- Supported runtime: Windows PowerShell 5.1 or PowerShell 7.
- Entrypoint: `src/WindowsEndpointAgent.ps1`.
- Installer: `install/Install-WindowsEndpointAgent.ps1`.
- Token helper: `install/Set-WindowsEndpointAgentToken.ps1`.

## Repository map

| Path | Purpose |
|------|---------|
| `src/` | Agent runtime |
| `install/` | Installation and token provisioning |
| `config/` | Non-secret example configuration |
| `tests/` | Offline smoke tests |
| `docs/` | Architecture and operational documentation |

The [project history and handoff](../central-policy-api/docs/05-project-history-and-handoff.md)
is in the sibling API component and records the cross-component backlog.

## Validation

Run the offline smoke test from the agent directory with PowerShell 7:

```powershell
pwsh -NoProfile -File tests/Invoke-SmokeTest.ps1
```

For Windows PowerShell 5.1 on Windows:

```powershell
powershell.exe -NoProfile -File tests/Invoke-SmokeTest.ps1 -AgentPath .\src\WindowsEndpointAgent.ps1
```

Pass `-AgentPath` explicitly in Windows PowerShell 5.1; the test's default
parameter cannot resolve `$PSScriptRoot` in that runtime.
