# Runbook — configure trusted TLS for SQL Server

> **Status:** 🟢
> **Owner:** Database / Windows Platform team
> **Applies to:** `<SQL_SERVER>`
> **Last verification:** 2026-08-18 10:03 CEST (UTC+2)

## Purpose

Assign the existing organization-issued certificate to SQL Server so clients
can use:

```text
Encrypt=True;TrustServerCertificate=False
```

The SQL Server service restart disconnects active sessions. Perform the change
in an approved maintenance window.

## Historical verification — 2026-08-18

A read-only inspection through the approved bastion confirmed the following
before the certificate assignment:

- an organization-issued certificate for the SQL Server FQDN is already
  installed in `Local Computer\Personal`;
- the certificate has a private key, RSA 4096-bit public key, SHA-512
  signature, and `Server Authentication` EKU;
- Subject and SAN match the SQL Server FQDN;
- the certificate chain validates successfully;
- the certificate is valid until 2027-12-11;
- SQL Server did not have a configured certificate thumbprint;
- `Force Encryption` was disabled;
- the SQL Server service account did not have explicit read access to the
  certificate private key.

The certificate was subsequently assigned by the DBA administrator. A client
on the API host connected successfully with `Encrypt=True` and
`TrustServerCertificate=False`. The certificate assignment, private-key
access, and effective encryption setting were not rechecked during the later
dashboard rollout.

## Certificate requirements

The selected certificate must have:

- RSA private key, at least 2048 bits, and SHA-256 or stronger signature;
- `Server Authentication` EKU (`1.3.6.1.5.5.7.3.1`);
- the SQL Server FQDN in Subject Alternative Name;
- a Subject CN matching the SQL Server FQDN;
- a private key installed on the SQL Server;
- a chain trusted by `demo-endpoint-08.example.invalid` and other intended SQL clients.

The verified existing certificate meets these requirements. Do not replace it
or request another certificate unless the DBA administrator requires a
different certificate lifecycle.

## Pre-change checks

1. Confirm the SQL Server instance and its Windows service account.
2. Record the current `Force Encryption` setting; do not change it as part of
   this procedure.
3. Confirm that the organization root and intermediate CAs are trusted in the
   Local Computer certificate store on `demo-endpoint-08.example.invalid`.
4. Confirm the maintenance window and notify users that SQL connections will
   be interrupted.
5. Record the currently selected certificate, if any.
6. Identify clients that connect using an IP address, short hostname, or SQL
   alias. Certificate hostname validation may fail unless the connection uses
   the FQDN present in the certificate SAN.

## Validate the installed certificate

The existing certificate is installed with its private key in:

```text
Certificates (Local Computer)\Personal\Certificates
```

In an elevated PowerShell session on the SQL Server, inspect eligible
certificates without exporting private-key material:

```powershell
Get-ChildItem Cert:\LocalMachine\My |
    Where-Object {
        $_.HasPrivateKey -and
        $_.EnhancedKeyUsageList.ObjectId -contains '1.3.6.1.5.5.7.3.1'
    } |
    Select-Object Subject, DnsNameList, Thumbprint, NotBefore, NotAfter
```

Verify that the FQDN appears in `DnsNameList`, the certificate is within its
validity period, and the full chain validates:

```powershell
$certificate = Get-Item 'Cert:\LocalMachine\My\<THUMBPRINT>'
$chain = [System.Security.Cryptography.X509Certificates.X509Chain]::new()
$chain.Build($certificate)
$chain.ChainStatus
```

`Build()` must return `True`, and `ChainStatus` must not report trust or
revocation errors.

## Grant private-key access after approval

Grant read access to the exact SQL Server service identity using the
certificate management UI:

1. Open `certlm.msc`.
2. Go to **Personal → Certificates**.
3. Right-click the certificate.
4. Select **All Tasks → Manage Private Keys**.
5. Add the SQL Server service account and grant **Read** only.

Do not grant access to broad groups such as `Users` or `Everyone`.

## Select the certificate after approval

1. Open **SQL Server Configuration Manager**.
2. Go to **SQL Server Network Configuration → Protocols for
   `<INSTANCE>`**.
3. Open **Properties → Certificate**.
4. Select the organization-issued certificate.
5. On **Flags**, preserve the existing `Force Encryption` value.
6. Apply the change.

If the certificate is not listed, recheck its store location, private key,
Server Authentication EKU, validity, DNS name, and private-key permissions.

## Restart and verify

Restart only the affected SQL Server service during the maintenance window.
Verify in the SQL Server error log that the certificate was loaded and that
the instance is listening on the expected TCP port.

From `demo-endpoint-08.example.invalid`, connect with certificate validation enabled:

```text
Server=<SQL_SERVER>;Database=<DATABASE>;User ID=<LOGIN>;
Password=<SECRET>;Encrypt=True;TrustServerCertificate=False;
```

Keep the password in the approved secret store. Do not place it in command
history, console output, source control, or documentation.

The verification succeeds only when the connection opens without
`TrustServerCertificate=True`.

## Rollback

If SQL Server does not start or trusted clients cannot connect:

1. Reopen SQL Server Configuration Manager.
2. Restore the previously selected certificate, or clear the selection if no
   certificate was configured before the change.
3. Preserve the original `Force Encryption` value.
4. Restart the affected SQL Server service.
5. Confirm that the instance is listening and existing applications can
   reconnect.
6. Keep the failed certificate installed for investigation unless security
   policy requires its removal.

Do not work around a failed rollout by deploying
`TrustServerCertificate=True` to the API without an explicit, time-limited
exception.
