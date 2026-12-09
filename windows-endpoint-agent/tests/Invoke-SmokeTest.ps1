[CmdletBinding()]
param(
    [string]$AgentPath = (Join-Path $PSScriptRoot '..\src\WindowsEndpointAgent.ps1')
)

$ErrorActionPreference = 'Stop'
$agent = $AgentPath
$files = @(
    (Join-Path $PSScriptRoot '..\README.md'),
    (Join-Path $PSScriptRoot '..\spec.md'),
    (Join-Path $PSScriptRoot '..\config\agent.example.json'),
    $agent
)
foreach ($file in $files) {
    if (-not (Test-Path -LiteralPath $file)) {
        throw "Required file missing: $file"
    }
}

$json = Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot '..\config\agent.example.json') | ConvertFrom-Json
foreach ($property in @(
        'AgentVersion',
        'CentralApiUrl',
        'ObservationPath',
        'ScheduleEndpointPath',
        'TokenPath',
        'SpoolPath',
        'LogPath')) {
    if ($null -eq $json.$property) {
        throw "Configuration property missing: $property"
    }

    if (-not (Select-String -Path $agent -Pattern "\`$script:AgentVersion = '0.1.20'" -Quiet)) {
        throw 'The agent version constant is missing or outdated.'
    }
}

if (-not (Select-String -Path $agent -Pattern 'FullyQualifiedDomainName' -Quiet)) {
    throw 'The observation contract does not include FullyQualifiedDomainName.'
}

foreach ($pattern in @(
        "'PendingReboot'",
        'Microsoft.Update.SystemInfo.RebootRequired',
        "Scope = 'WindowsUpdate'")) {
    if (-not (Select-String -Path $agent -Pattern $pattern -Quiet)) {
        throw "Agent is missing Windows Update reboot detection pattern: $pattern"
    }
}

foreach ($pattern in @(
        "'MachineUpTime'",
        'Win32_OperatingSystem',
        "MachineUpTime =",
        'Format-MachineUpTime',
        'godzin')) {
    if (-not (Select-String -Path $agent -Pattern $pattern -Quiet)) {
        throw "Agent is missing machine uptime pattern: $pattern"
    }
}

foreach ($pattern in @(
        'WindowsServices',
        'AttributePrefix',
        'ServiceName',
        "'WinLogBeat'",
        "'winlogbeat'",
        'Get-WindowsService',
        'return \$null',
        '\$null -ne \$result',
        'Get-ServiceStartupType',
        'Get-Service',
        'serviceStatus',
        'StartupType',
        'Automatic \(Delayed Start\)')) {
    if (-not (Select-String -Path $agent -Pattern $pattern -Quiet)) {
        throw "Agent is missing WinLogBeat service-status pattern: $pattern"
    }
}

$installer = Join-Path $PSScriptRoot '..\install\Install-WindowsEndpointAgent.ps1'
foreach ($pattern in @(
        'Get-NextReportStartTime',
        "'/ST'",
        "'/MO', '5'")) {
    if (-not (Select-String -Path $installer -Pattern $pattern -Quiet)) {
        throw "Installer is missing report scheduling pattern: $pattern"
    }
}

foreach ($pattern in @(
        'ReportScheduleSlotMilliseconds',
        'Get-ReportScheduleSlot',
        'Wait-ForReportScheduleSlot')) {
    if (-not (Select-String -Path $agent -Pattern $pattern -Quiet)) {
        throw "Agent is missing report scheduling pattern: $pattern"
    }
}

foreach ($pattern in @(
        'Invoke-RemediationCycle',
        'Invoke-RemediationCommand',
        'Send-RemediationResult',
        'expectedObservedValue',
        'baselineReference',
        'Only Status and StartupType service attributes are allowed',
        'Automatic \(Delayed Start\)',
        'Set-Service',
        'Start-Service',
        'Stop-Service',
        'configured Windows service allowlist')) {
    if (-not (Select-String -Path $agent -Pattern $pattern -Quiet)) {
        throw "Agent is missing approved remediation pattern: $pattern"
    }
}

if (Select-String -Path $installer -Pattern 'ReportScheduleOffsetMinutes' -Quiet) {
    throw 'Installer still contains the retired minute-offset scheduler.'
}

$tokens = $null
$parseErrors = $null
$ast = [System.Management.Automation.Language.Parser]::ParseFile(
    $agent, [ref]$tokens, [ref]$parseErrors)
if ($parseErrors.Count -gt 0) {
    throw "Agent parse failed: $($parseErrors -join '; ')"
}
foreach ($functionName in @(
        'New-CheckResult', 'Invoke-Check', 'Get-ProductVersion', 'Get-InstalledApplicationChecks')) {
    $definition = $ast.Find({
        param($node)
        $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
        $node.Name -eq $functionName
    }, $false)
    if ($null -eq $definition) {
        throw "Agent function missing: $functionName"
    }
    Set-Item -Path "Function:\$functionName" -Value $definition.Body.GetScriptBlock()
}

$script:SoftwareFixture = @()
$script:SoftwareReadFailure = $false
$script:CheckErrors = [Collections.Generic.List[string]]::new()
function Get-InstalledSoftware {
    param([string]$DisplayNamePattern)
    if ($script:SoftwareReadFailure) {
        throw 'Registry enumeration denied in offline fixture.'
    }
    $script:SoftwareFixture | Where-Object { $_.DisplayName -match $DisplayNamePattern }
}
function Write-AgentLog {
    param([string]$Message, [string]$Level)
    if ($Level -eq 'ERROR') {
        $script:CheckErrors.Add($Message)
    }
}

if (@(Get-InstalledApplicationChecks).Count -ne 0) {
    throw 'Absent applications must not produce checks or failed/missing version attributes.'
}
$script:SoftwareFixture = @(
    [pscustomobject]@{ DisplayName = 'Google Chrome'; DisplayVersion = '131.0.1.2'; PSPath = 'fixture64'; RegistryView = 'Registry64' },
    [pscustomobject]@{ DisplayName = 'Google Chrome'; DisplayVersion = '131.0.1.2'; PSPath = 'fixture32'; RegistryView = 'Registry32' },
    [pscustomobject]@{ DisplayName = 'Google Chrome Beta'; DisplayVersion = '999.0.0.0'; PSPath = 'fixture-beta'; RegistryView = 'Registry64' },
    [pscustomobject]@{ DisplayName = 'Notepad++ (64-bit x64)'; DisplayVersion = '8.8.8'; PSPath = 'fixture-npp64'; RegistryView = 'Registry64' },
    [pscustomobject]@{ DisplayName = 'Notepad++'; DisplayVersion = '8.7.9'; PSPath = 'fixture-npp32'; RegistryView = 'Registry32' },
    [pscustomobject]@{ DisplayName = 'Qualys Cloud Agent'; DisplayVersion = '6.4.1.22'; PSPath = 'fixture-qualys'; RegistryView = 'Registry64' }
)
$checks = @(Get-InstalledApplicationChecks)
if ($checks.Count -ne 2) {
    throw 'Expected only the installed Chrome and Notepad++ checks.'
}
$chrome = $checks | Where-Object { $_.Name -eq 'ChromeVersion' }
$notepad = $checks | Where-Object { $_.Name -eq 'NotepadPlusPlusVersion' }
if ($chrome.Status -ne 'Pass' -or -not $chrome.Details.Installed -or
    $chrome.Details.Scope -ne 'Machine' -or
    $chrome.Details.Version -ne '131.0.1.2' -or @($chrome.Details.Versions).Count -ne 1) {
    throw 'Chrome detection must ignore Beta and deduplicate matching versions from both registry views.'
}
if ($notepad.Details.Version -ne '8.7.9, 8.8.8' -or
    @($notepad.Details.Versions).Count -ne 2) {
    throw 'All distinct installed Notepad++ versions must be retained deterministically.'
}
$qualys = Get-ProductVersion -Name 'QualysVersion' -RegistryPaths @() -UninstallDisplayNamePattern 'Qualys'
if ($qualys.Status -ne 'Pass' -or $qualys.Details.Version -ne '6.4.1.22') {
    throw 'Shared uninstall detection must preserve the Qualys fallback.'
}

$script:SoftwareFixture = @($script:SoftwareFixture | Where-Object { $_.DisplayName -eq 'Google Chrome' })
$script:SoftwareFixture[0].DisplayVersion = ''
$checks = @(Get-InstalledApplicationChecks)
if ($checks.Count -ne 1 -or $checks[0].Status -ne 'Error' -or
    $checks[0].Name -ne 'ChromeVersion' -or $script:CheckErrors.Count -ne 1) {
    throw 'Installed products with unreadable versions must report and log an explicit check error.'
}
$script:SoftwareReadFailure = $true
$checks = @(Invoke-Check -Name 'InstalledApplications' -Check ${function:Get-InstalledApplicationChecks})
if ($checks.Count -ne 1 -or $checks[0].Status -ne 'Error' -or
    $checks[0].Name -ne 'InstalledApplications' -or $script:CheckErrors.Count -ne 2) {
    throw 'Registry access failures must be errors, not an apparently empty application inventory.'
}

Write-Output 'Windows Endpoint Agent smoke test passed (including optional installed application versions).'
