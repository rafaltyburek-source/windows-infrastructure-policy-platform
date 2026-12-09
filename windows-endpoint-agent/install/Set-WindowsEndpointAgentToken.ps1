[CmdletBinding()]
param(
    [string]$InstallPath = 'C:\ProgramData\WindowsEndpointAgent'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$tokenPath = Join-Path $InstallPath 'token.bin'
if (-not (Test-Path -LiteralPath $InstallPath)) {
    throw "Agent installation directory not found: $InstallPath"
}

$secureToken = Read-Host 'Central API token' -AsSecureString
$bstr = [IntPtr]::Zero
$plainBytes = $null
try {
    $bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secureToken)
    $token = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr)
    $plainBytes = [Text.Encoding]::UTF8.GetBytes($token)
    Add-Type -AssemblyName System.Security
    $protected = [Security.Cryptography.ProtectedData]::Protect(
        $plainBytes,
        $null,
        [Security.Cryptography.DataProtectionScope]::LocalMachine
    )
    [Convert]::ToBase64String($protected) | Set-Content -LiteralPath $tokenPath -Encoding ASCII
    $acl = Get-Acl -LiteralPath $tokenPath
    $acl.SetAccessRuleProtection($true, $false)
    $acl.Access | ForEach-Object { $acl.RemoveAccessRule($_) | Out-Null }
    $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new('SYSTEM', 'Read', 'None', 'None', 'Allow'))
    $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new('Administrators', 'FullControl', 'None', 'None', 'Allow'))
    Set-Acl -LiteralPath $tokenPath -AclObject $acl
}
finally {
    if ($bstr -ne [IntPtr]::Zero) {
        [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr)
    }
    if ($plainBytes) {
        [Array]::Clear($plainBytes, 0, $plainBytes.Length)
    }
}

Write-Output "Protected API token written to $tokenPath."
