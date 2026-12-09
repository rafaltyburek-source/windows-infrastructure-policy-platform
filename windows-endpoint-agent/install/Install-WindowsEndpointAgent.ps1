[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidatePattern('^https://')]
    [string]$CentralApiUrl,
    [string]$InstallPath = 'C:\ProgramData\WindowsEndpointAgent',
    [string]$TaskName = 'Windows Endpoint Agent',
    [switch]$Force
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = [Security.Principal.WindowsPrincipal]::new($identity)
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Run this installer from an elevated PowerShell session.'
}

$sourceRoot = Split-Path -Parent $PSScriptRoot
$sourceScript = Join-Path $sourceRoot 'src\WindowsEndpointAgent.ps1'
$sourceConfig = Join-Path $sourceRoot 'config\agent.example.json'
$configPath = Join-Path $InstallPath 'agent.json'
$runtimeScript = Join-Path $InstallPath 'WindowsEndpointAgent.ps1'
$tokenPath = Join-Path $InstallPath 'token.bin'

function Get-NextReportStartTime {
    $now = Get-Date
    $cycleStart = $now.Date.AddHours($now.Hour).AddMinutes(
        [Math]::Floor($now.Minute / 5) * 5)
    $start = $cycleStart
    while ($start -le $now) {
        $start = $start.AddMinutes(5)
    }

    return $start
}

New-Item -ItemType Directory -Path $InstallPath -Force | Out-Null
New-Item -ItemType Directory -Path (Join-Path $InstallPath 'spool') -Force | Out-Null
New-Item -ItemType Directory -Path (Join-Path $InstallPath 'logs') -Force | Out-Null
Copy-Item -LiteralPath $sourceScript -Destination $runtimeScript -Force

$config = Get-Content -Raw -LiteralPath $sourceConfig | ConvertFrom-Json
$config.CentralApiUrl = $CentralApiUrl.TrimEnd('/')
$config.TokenPath = $tokenPath
$config.SpoolPath = Join-Path $InstallPath 'spool'
$config.LogPath = Join-Path $InstallPath 'logs\agent.log'
$config.ReportScheduleSlotMilliseconds = $null
$config.ReportScheduleWindowMilliseconds = 300000
$config | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $configPath -Encoding UTF8

$acl = Get-Acl -LiteralPath $InstallPath
$acl.SetAccessRuleProtection($true, $false)
$acl.Access | ForEach-Object { $acl.RemoveAccessRule($_) | Out-Null }
$acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new(
    'SYSTEM', 'FullControl', 'ContainerInherit,ObjectInherit', 'None', 'Allow'
))
$acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new(
    'Administrators', 'FullControl', 'ContainerInherit,ObjectInherit', 'None', 'Allow'
))
Set-Acl -LiteralPath $InstallPath -AclObject $acl

$escapedScript = $runtimeScript.Replace('"', '\"')
$action = "powershell.exe -NoProfile -ExecutionPolicy Bypass -File `"$escapedScript`" -ConfigPath `"$configPath`""
$startTime = (Get-NextReportStartTime).ToString('HH:mm')
$schtasksArgs = @(
    '/Create', '/TN', $TaskName, '/TR', $action,
    '/SC', 'MINUTE', '/MO', '5', '/ST', $startTime, '/RU', 'SYSTEM', '/F')
if (-not $Force) {
    $schtasksArgs = @(
        '/Create', '/TN', $TaskName, '/TR', $action,
        '/SC', 'MINUTE', '/MO', '5', '/ST', $startTime, '/RU', 'SYSTEM')
}
& schtasks.exe @schtasksArgs
if ($LASTEXITCODE -ne 0) {
    throw "Scheduled task creation failed with exit code $LASTEXITCODE."
}

Write-Output "Installed Windows Endpoint Agent in $InstallPath."
Write-Output "Report task anchor: next five-minute boundary at $startTime."
Write-Output "The central API will allocate and persist a unique millisecond report slot on the first run."
Write-Output "Provision the token with Set-WindowsEndpointAgentToken.ps1."
