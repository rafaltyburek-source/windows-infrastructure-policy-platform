# Windows Infrastructure Policy Platform

A portfolio project exploring centralized Windows endpoint observation, policy drift detection, and controlled remediation.

## Components

- [central-policy-api](central-policy-api/README.md) — ASP.NET Core API, SQL schema and migrations, operator dashboard, and technical documentation.
- [windows-endpoint-agent](windows-endpoint-agent/README.md) — PowerShell endpoint collector, installer, example configuration, and offline smoke tests.

The agent reports observations to the API. Policy evaluation is deterministic. Any supported remediation is explicit, allowlisted, and requires human approval. The advisory component provides bounded analysis and does not approve or execute changes.

## Getting started

See each component README for prerequisites, local configuration, and validation commands. Use an isolated test environment and synthetic endpoint data. Do not place real credentials, production hostnames, or live endpoint data in this repository.

## Data

Configuration and examples in this repository are intended for local development and demonstration. Replace all secrets through environment variables or a protected configuration store.
