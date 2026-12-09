[CmdletBinding()]
param(
    [string]$ConfigPath = (Join-Path $PSScriptRoot '..\config\agent.json'),
    [switch]$Once
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$script:AgentVersion = '0.1.20'

function Write-AgentLog {
    param([string]$Message, [ValidateSet('INFO', 'WARN', 'ERROR')][string]$Level = 'INFO')

    $line = '{0} [{1}] {2}' -f ([DateTime]::UtcNow.ToString('o')), $Level, $Message
    $logDirectory = Split-Path -Parent $script:Config.LogPath
    New-Item -ItemType Directory -Path $logDirectory -Force | Out-Null
    Add-Content -LiteralPath $script:Config.LogPath -Value $line -Encoding UTF8
}

function Get-ProtectedToken {
    if (-not (Test-Path -LiteralPath $script:Config.TokenPath)) {
        return $null
    }

    Add-Type -AssemblyName System.Security
    $protected = [Convert]::FromBase64String((Get-Content -Raw -LiteralPath $script:Config.TokenPath))
    $plainBytes = [Security.Cryptography.ProtectedData]::Unprotect(
        $protected,
        $null,
        [Security.Cryptography.DataProtectionScope]::LocalMachine
    )
    try {
        return [Text.Encoding]::UTF8.GetString($plainBytes).Trim()
    }
    finally {
        [Array]::Clear($plainBytes, 0, $plainBytes.Length)
    }
}

function New-CheckResult {
    param(
        [string]$Name,
        [ValidateSet('Pass', 'Fail', 'Error')][string]$Status,
        [object]$Details
    )

    [pscustomobject]@{
        Name = $Name
        Status = $Status
        CheckedAtUtc = [DateTime]::UtcNow.ToString('o')
        Details = $Details
    }
}

function Invoke-Check {
    param([string]$Name, [scriptblock]$Check)

    try {
        & $Check
    }
    catch {
        Write-AgentLog -Level ERROR -Message "$Name failed: $($_.Exception.Message)"
        New-CheckResult -Name $Name -Status Error -Details @{ Message = $_.Exception.Message }
    }
}

function Get-FirewallRules {
    $profiles = @(
        Get-NetFirewallProfile | ForEach-Object {
            [pscustomobject]@{
                Name = $_.Name
                Enabled = [bool]$_.Enabled
                DefaultInboundAction = $_.DefaultInboundAction.ToString()
                DefaultOutboundAction = $_.DefaultOutboundAction.ToString()
            }
        }
    )
    $required = @($script:Config.RequiredFirewallRules)
    $missing = @()

    foreach ($rule in $required) {
        $found = Get-NetFirewallRule -Name $rule.Name -ErrorAction SilentlyContinue |
            Where-Object {
                $_.Enabled -eq [bool]$rule.Enabled -and
                $_.Direction.ToString() -eq [string]$rule.Direction -and
                $_.Action.ToString() -eq [string]$rule.Action
            }
        if (-not $found) {
            $missing += $rule.Name
        }
    }

    $enabledInboundRules = @(
        foreach ($rule in @(Get-NetFirewallRule -Direction Inbound -Enabled True -ErrorAction Stop)) {
            $ports = @(Get-NetFirewallPortFilter -AssociatedNetFirewallRule $rule -ErrorAction SilentlyContinue)
            $addresses = @(Get-NetFirewallAddressFilter -AssociatedNetFirewallRule $rule -ErrorAction SilentlyContinue)
            $applications = @(Get-NetFirewallApplicationFilter -AssociatedNetFirewallRule $rule -ErrorAction SilentlyContinue)
            $services = @(Get-NetFirewallServiceFilter -AssociatedNetFirewallRule $rule -ErrorAction SilentlyContinue)
            $protocols = @($ports | ForEach-Object { [string]$_.Protocol } | Sort-Object -Unique)
            $localPorts = @($ports | ForEach-Object { [string]$_.LocalPort } | Sort-Object -Unique)
            $remotePorts = @($ports | ForEach-Object { [string]$_.RemotePort } | Sort-Object -Unique)
            $localAddresses = @($addresses | ForEach-Object { [string]$_.LocalAddress } | Sort-Object -Unique)
            $remoteAddresses = @($addresses | ForEach-Object { [string]$_.RemoteAddress } | Sort-Object -Unique)
            $programs = @($applications | ForEach-Object { [string]$_.Program } | Sort-Object -Unique)
            $serviceNames = @($services | ForEach-Object { [string]$_.Service } | Sort-Object -Unique)
            $policyStoreSource = if ($rule.PSObject.Properties.Name -contains 'PolicyStoreSource') {
                [string]$rule.PolicyStoreSource
            } else {
                ''
            }
            $identity = @(
                [string]$rule.Name
                [string]$rule.Direction
                [string]$policyStoreSource
            ) -join '|'
            $hash = [Security.Cryptography.SHA256]::Create()
            try {
                $hashBytes = $hash.ComputeHash([Text.Encoding]::UTF8.GetBytes($identity))
                $ruleKey = ([BitConverter]::ToString($hashBytes) -replace '-', '').ToLowerInvariant()
            }
            finally {
                $hash.Dispose()
            }

            [pscustomobject]@{
                RuleKey = $ruleKey
                Name = [string]$rule.Name
                DisplayName = [string]$rule.DisplayName
                Group = [string]$rule.Group
                Direction = [string]$rule.Direction
                Action = [string]$rule.Action
                Profile = [string]$rule.Profile
                PolicyStoreSource = $policyStoreSource
                Protocol = $protocols
                LocalPort = $localPorts
                RemotePort = $remotePorts
                LocalAddress = $localAddresses
                RemoteAddress = $remoteAddresses
                Program = $programs
                Service = $serviceNames
            }
        }
    )
    $pass = (@($profiles | Where-Object { -not $_.Enabled }).Count -eq 0) -and $missing.Count -eq 0
    New-CheckResult -Name 'FirewallRules' -Status $(if ($pass) { 'Pass' } else { 'Fail' }) -Details @{
        Profiles = $profiles
        MissingRequiredRules = $missing
        EnabledInboundRules = $enabledInboundRules
        EnabledInboundRuleCount = $enabledInboundRules.Count
    }
}

function Get-InstalledSoftware {
    param([Parameter(Mandatory)][string]$DisplayNamePattern)

    $views = @([Microsoft.Win32.RegistryView]::Registry32)
    if ([Environment]::Is64BitOperatingSystem) {
        $views = @([Microsoft.Win32.RegistryView]::Registry64) + $views
    }
    $uninstallPath = 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall'
    foreach ($view in $views) {
        $baseKey = [Microsoft.Win32.RegistryKey]::OpenBaseKey(
            [Microsoft.Win32.RegistryHive]::LocalMachine, $view)
        try {
            $uninstallKey = $baseKey.OpenSubKey($uninstallPath)
            if ($null -eq $uninstallKey) {
                continue
            }
            try {
                foreach ($keyName in $uninstallKey.GetSubKeyNames()) {
                    $productKey = $uninstallKey.OpenSubKey($keyName)
                    if ($null -eq $productKey) {
                        continue
                    }
                    try {
                        $displayName = [string]$productKey.GetValue('DisplayName')
                        if ($displayName -notmatch $DisplayNamePattern) {
                            continue
                        }
                        $reportedPath = $uninstallPath
                        if ([Environment]::Is64BitOperatingSystem -and
                            $view -eq [Microsoft.Win32.RegistryView]::Registry32) {
                            $reportedPath = 'SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall'
                        }
                        [pscustomobject]@{
                            DisplayName = $displayName
                            DisplayVersion = $productKey.GetValue('DisplayVersion')
                            PSPath = 'Registry::HKEY_LOCAL_MACHINE\{0}\{1}' -f $reportedPath, $keyName
                            RegistryView = [string]$view
                        }
                    }
                    finally {
                        $productKey.Dispose()
                    }
                }
            }
            finally {
                $uninstallKey.Dispose()
            }
        }
        finally {
            $baseKey.Dispose()
        }
    }
}

function Get-ProductVersion {
    param(
        [string]$Name,
        [array]$RegistryPaths,
        [string]$UninstallDisplayNamePattern
    )

    foreach ($path in $RegistryPaths) {
        $item = Get-ItemProperty -LiteralPath $path -ErrorAction SilentlyContinue
        if ($null -ne $item) {
            $version = @('Version', 'AgentVersion', 'ProductVersion') |
                Where-Object { $item.PSObject.Properties.Name -contains $_ } |
                ForEach-Object { $item.$_ } |
                Where-Object { -not [string]::IsNullOrWhiteSpace([string]$_) } |
                Select-Object -First 1
            if ($version) {
                return New-CheckResult -Name $Name -Status Pass -Details @{
                    Version = [string]$version
                    RegistryPath = $path
                }
            }
        }
    }

    if (-not [string]::IsNullOrWhiteSpace($UninstallDisplayNamePattern)) {
        $installedProduct = Get-InstalledSoftware -DisplayNamePattern $UninstallDisplayNamePattern |
            Where-Object { $_.DisplayVersion } |
            Select-Object -First 1
        if ($installedProduct) {
            return New-CheckResult -Name $Name -Status Pass -Details @{
                Version = [string]$installedProduct.DisplayVersion
                DisplayName = [string]$installedProduct.DisplayName
                RegistryPath = [string]$installedProduct.PSPath
            }
        }
    }

    New-CheckResult -Name $Name -Status Fail -Details @{ Message = 'Product registry key or version was not found.' }
}

function Get-ZabbixVersion {
    $path = [string]$script:Config.ZabbixAgentExecutablePath
    if ([string]::IsNullOrWhiteSpace($path) -or -not (Test-Path -LiteralPath $path -PathType Leaf)) {
        return New-CheckResult -Name 'ZabbixVersion' -Status Fail -Details @{
            Message = 'Zabbix agent executable was not found.'
            Path = $path
        }
    }

    $fileVersion = (Get-Item -LiteralPath $path).VersionInfo
    $version = $fileVersion.ProductVersion
    if ([string]::IsNullOrWhiteSpace($version)) {
        $version = $fileVersion.FileVersion
    }
    if ([string]::IsNullOrWhiteSpace($version)) {
        return New-CheckResult -Name 'ZabbixVersion' -Status Fail -Details @{
            Message = 'Zabbix agent executable does not contain a file version.'
            Path = $path
        }
    }

    New-CheckResult -Name 'ZabbixVersion' -Status Pass -Details @{
        Version = [string]$version
        Path = $path
    }
}

function Get-QualysVersion {
    Get-ProductVersion `
        -Name 'QualysVersion' `
        -RegistryPaths @($script:Config.QualysRegistryPaths) `
        -UninstallDisplayNamePattern $script:Config.QualysDisplayNamePattern
}

function Get-InstalledApplicationChecks {
    $definitions = @(
        @{ Name = 'ChromeVersion'; Pattern = '^Google Chrome$' },
        @{ Name = 'NotepadPlusPlusVersion'; Pattern = '^Notepad\+\+(?: \([^)]+\))?$' }
    )
    $pattern = ($definitions | ForEach-Object { '(?:{0})' -f $_.Pattern }) -join '|'
    $products = @(Get-InstalledSoftware -DisplayNamePattern $pattern)
    foreach ($definition in $definitions) {
        $installed = @($products | Where-Object { $_.DisplayName -match $definition.Pattern })
        if ($installed.Count -eq 0) {
            continue
        }

        Invoke-Check -Name $definition.Name -Check {
            $versions = @(
                foreach ($product in $installed) {
                    if ($product.DisplayVersion -isnot [string] -or
                        [string]::IsNullOrWhiteSpace($product.DisplayVersion)) {
                        throw "Installed product '$($product.DisplayName)' has no readable DisplayVersion."
                    }
                    $product.DisplayVersion.Trim()
                }
            ) | Sort-Object -Unique
            $versions = @($versions)
            New-CheckResult -Name $definition.Name -Status Pass -Details @{
                Installed = $true
                Version = $versions -join ', '
                Versions = $versions
                Scope = 'Machine'
                Products = @($installed | Select-Object DisplayName, PSPath, RegistryView)
            }
        }
    }
}

function Get-IPConfiguration {
    $configs = @(Get-NetIPConfiguration | Where-Object { $_.NetAdapter.Status -eq 'Up' })
    $interfaces = @(
        foreach ($config in $configs) {
            $gateways = @(
                foreach ($gateway in @($config.IPv4DefaultGateway)) {
                    if ($null -ne $gateway -and
                        $null -ne $gateway.PSObject.Properties['NextHop'] -and
                        -not [string]::IsNullOrWhiteSpace([string]$gateway.NextHop)) {
                        [string]$gateway.NextHop
                    }
                }
            )
            [pscustomobject]@{
                InterfaceAlias = $config.InterfaceAlias
                IPv4Addresses = @($config.IPv4Address.IPAddress)
                IPv4DefaultGateway = $gateways
                DnsServers = @($config.DnsServer.ServerAddresses)
            }
        }
    )
    $hasGateway = @($interfaces | Where-Object { $_.IPv4DefaultGateway.Count -gt 0 }).Count -gt 0
    $dnsAllowed = @($script:Config.AllowedDnsServers)
    $unexpectedDns = @()
    if ($dnsAllowed.Count -gt 0) {
        $unexpectedDns = @($interfaces.DnsServers | Where-Object { $_ -and $_ -notin $dnsAllowed } | Select-Object -Unique)
    }
    $pass = $interfaces.Count -gt 0 -and
        (-not [bool]$script:Config.RequireDefaultGateway -or $hasGateway) -and
        $unexpectedDns.Count -eq 0

    New-CheckResult -Name 'IPConfiguration' -Status $(if ($pass) { 'Pass' } else { 'Fail' }) -Details @{
        Interfaces = $interfaces
        HasDefaultGateway = $hasGateway
        UnexpectedDnsServers = $unexpectedDns
    }
}

function Get-PendingReboot {
    $source = 'Microsoft.Update.SystemInfo.RebootRequired'
    $updateSystemInfo = New-Object -ComObject Microsoft.Update.SystemInfo
    $pendingReboot = [bool]$updateSystemInfo.RebootRequired

    New-CheckResult -Name 'PendingReboot' -Status Pass -Details @{
        PendingReboot = $pendingReboot
        Source = $source
        Scope = 'WindowsUpdate'
    }
}

function Get-ConfiguredWindowsServices {
    if ($script:Config.PSObject.Properties.Name -contains 'WindowsServices') {
        foreach ($definition in @($script:Config.WindowsServices)) {
            $attributePrefix = [string]$definition.AttributePrefix
            $serviceName = [string]$definition.ServiceName
            if ([string]::IsNullOrWhiteSpace($attributePrefix) -or
                [string]::IsNullOrWhiteSpace($serviceName)) {
                throw 'WindowsServices entries require non-empty AttributePrefix and ServiceName.'
            }

            [pscustomobject]@{
                AttributePrefix = $attributePrefix
                ServiceName = $serviceName
            }
        }
        return
    }

    # Keep existing installations functional until their configuration is updated.
    [pscustomobject]@{
        AttributePrefix = 'WinLogBeat'
        ServiceName = 'winlogbeat'
    }
}

function Get-WindowsService {
    param([Parameter(Mandatory)][object]$Definition)

    $attributePrefix = [string]$Definition.AttributePrefix
    $expectedServiceName = [string]$Definition.ServiceName
    $service = Get-Service |
        Where-Object { $_.Name -ieq $expectedServiceName } |
        Select-Object -First 1

    if ($null -eq $service) {
        return $null
    }

    $serviceStatus = [string]$service.Status
    $startup = Get-ServiceStartupType -Service $service
    New-CheckResult -Name $attributePrefix -Status $(if ($serviceStatus -eq 'Running') { 'Pass' } else { 'Fail' }) -Details @{
        ServiceName = [string]$service.Name
        DisplayName = [string]$service.DisplayName
        Status = $serviceStatus
        StartupType = $startup.StartupType
    }
}

function Get-WinLogBeat {
    Get-WindowsService -Definition ([pscustomobject]@{
        AttributePrefix = 'WinLogBeat'
        ServiceName = 'winlogbeat'
    })
}

function Get-WindowsServiceChecks {
    foreach ($definition in @(Get-ConfiguredWindowsServices)) {
        $currentDefinition = $definition
        $result = Invoke-Check -Name $currentDefinition.AttributePrefix -Check {
            Get-WindowsService -Definition $currentDefinition
        }
        if ($null -ne $result) {
            $result
        }
    }
}

function Get-ServiceStartupType {
    param([Parameter(Mandatory)][object]$Service)

    $serviceName = [string]$Service.Name
    $escapedServiceName = $serviceName.Replace("'", "''")
    $cimService = Get-CimInstance -ClassName Win32_Service `
        -Filter "Name='$escapedServiceName'" -ErrorAction SilentlyContinue
    $startMode = if ($null -ne $cimService) {
        [string]$cimService.StartMode
    }
    elseif ($Service.PSObject.Properties.Name -contains 'StartType') {
        [string]$Service.StartType
    }
    else {
        ''
    }

    $delayedAutoStart = $false
    $registryPath = "HKLM:\SYSTEM\CurrentControlSet\Services\$serviceName"
    $registryValue = Get-ItemProperty -LiteralPath $registryPath `
        -Name DelayedAutoStart -ErrorAction SilentlyContinue
    if ($null -ne $registryValue -and [int]$registryValue.DelayedAutoStart -eq 1) {
        $delayedAutoStart = $true
    }

    switch -Regex ($startMode) {
        '^(Auto|Automatic)$' {
            if ($delayedAutoStart) {
                return [pscustomobject]@{
                    StartType = 'AutomaticDelayedStart'
                    StartupType = 'Automatic (Delayed Start)'
                }
            }
            return [pscustomobject]@{
                StartType = 'Automatic'
                StartupType = 'Automatic'
            }
        }
        '^Manual$' {
            return [pscustomobject]@{
                StartType = 'Manual'
                StartupType = 'Manual'
            }
        }
        '^Disabled$' {
            return [pscustomobject]@{
                StartType = 'Disabled'
                StartupType = 'Disabled'
            }
        }
        default {
            return [pscustomobject]@{
                StartType = $startMode
                StartupType = $startMode
            }
        }
    }
}

function Get-ConfigString {
    param(
        [Parameter(Mandatory)][string]$Name,
        [Parameter(Mandatory)][string]$Default
    )

    $property = $script:Config.PSObject.Properties[$Name]
    if ($null -eq $property -or [string]::IsNullOrWhiteSpace([string]$property.Value)) {
        return $Default
    }

    return [string]$property.Value
}

function Get-LocalWindowsServiceState {
    param([Parameter(Mandatory)][object]$Definition)

    $service = Get-Service |
        Where-Object { $_.Name -ieq [string]$Definition.ServiceName } |
        Select-Object -First 1
    if ($null -eq $service) {
        throw "Configured service '$($Definition.ServiceName)' is not installed."
    }

    $startup = Get-ServiceStartupType -Service $service
    [pscustomobject]@{
        Service = $service
        ServiceName = [string]$service.Name
        Status = [string]$service.Status
        StartupType = [string]$startup.StartupType
    }
}

function Send-RemediationResult {
    param(
        [Parameter(Mandatory)][Guid]$CommandId,
        [Parameter(Mandatory)][string]$ComputerName,
        [Parameter(Mandatory)][string]$FullyQualifiedDomainName,
        [Parameter(Mandatory)][bool]$Success,
        [Parameter(Mandatory)][string]$Message,
        [string]$ObservedStatus,
        [string]$ObservedStartupType
    )

    $token = Get-ProtectedToken
    if ([string]::IsNullOrWhiteSpace($token)) {
        throw 'A protected API token is required to report remediation results.'
    }

    $headers = @{ Authorization = ('Bearer {0}' -f $token.Trim()) }
    $path = Get-ConfigString -Name 'RemediationResultPath' `
        -Default '/api/v1/endpoint-remediation/{commandId}/result'
    $path = $path.Replace('{commandId}', $CommandId.ToString())
    $uri = '{0}{1}' -f $script:Config.CentralApiUrl.TrimEnd('/'), $path
    $body = @{
        ComputerName = $ComputerName
        FullyQualifiedDomainName = $FullyQualifiedDomainName
        Success = $Success
        Message = $Message
        ObservedStatus = $ObservedStatus
        ObservedStartupType = $ObservedStartupType
    } | ConvertTo-Json
    Invoke-RestMethod -Method Post -Uri $uri -Headers $headers `
        -ContentType 'application/json' -Body $body -TimeoutSec 30 | Out-Null
}

function Invoke-RemediationCommand {
    param(
        [Parameter(Mandatory)][object]$Command,
        [Parameter(Mandatory)][string]$ComputerName,
        [Parameter(Mandatory)][string]$FullyQualifiedDomainName
    )

    $commandId = [Guid]::Parse([string]$Command.commandId)
    $success = $false
    $message = ''
    $observedStatus = $null
    $observedStartupType = $null
    try {
        if (-not [string]::Equals(
                [string]$Command.computerName,
                $ComputerName,
                [StringComparison]::OrdinalIgnoreCase) -or
            -not [string]::Equals(
                ([string]$Command.fullyQualifiedDomainName).TrimEnd('.'),
                $FullyQualifiedDomainName.TrimEnd('.'),
                [StringComparison]::OrdinalIgnoreCase)) {
            throw 'The remediation command endpoint identity does not match this agent.'
        }

        if ([string]::IsNullOrWhiteSpace([string]$Command.baselineReference)) {
            throw 'The remediation command does not contain a baseline reference.'
        }

        $attributeName = [string]$Command.attributeName
        $separator = $attributeName.LastIndexOf('.')
        if ($separator -le 0) {
            throw 'The remediation command attribute is invalid.'
        }
        $attributePrefix = $attributeName.Substring(0, $separator)
        $attribute = $attributeName.Substring($separator + 1)
        if ($attribute -notin @('Status', 'StartupType')) {
            throw 'Only Status and StartupType service attributes are allowed.'
        }

        $definition = @(Get-ConfiguredWindowsServices) |
            Where-Object {
                $_.AttributePrefix -ieq $attributePrefix -and
                $_.ServiceName -ieq [string]$Command.serviceName
            } |
            Select-Object -First 1
        if ($null -eq $definition) {
            throw 'The remediation service is not in the configured Windows service allowlist.'
        }

        $desiredValue = [string]$Command.desiredValue
        $allowedValues = if ($attribute -eq 'Status') {
            @('Running', 'Stopped')
        }
        else {
            @('Automatic', 'Automatic (Delayed Start)', 'Manual', 'Disabled')
        }
        if ($desiredValue -notin $allowedValues) {
            throw 'The remediation value is not in the Windows service allowlist.'
        }

        $state = Get-LocalWindowsServiceState -Definition $definition
        $expectedObservedValue = [string]$Command.expectedObservedValue
        if ($attribute -eq 'Status') {
            if (-not [string]::Equals(
                    $state.Status,
                    $expectedObservedValue,
                    [StringComparison]::OrdinalIgnoreCase)) {
                throw 'The local service status no longer matches the approved baseline evaluation.'
            }
            if ($desiredValue -eq 'Running') {
                Start-Service -Name $state.ServiceName -ErrorAction Stop
            }
            else {
                Stop-Service -Name $state.ServiceName -Force -ErrorAction Stop
            }
        }
        else {
            if (-not [string]::Equals(
                    $state.StartupType,
                    $expectedObservedValue,
                    [StringComparison]::OrdinalIgnoreCase)) {
                throw 'The local service startup type no longer matches the approved baseline evaluation.'
            }

            switch ($desiredValue) {
                'Automatic (Delayed Start)' {
                    Set-Service -Name $state.ServiceName -StartupType Automatic -ErrorAction Stop
                    Set-ItemProperty -LiteralPath "HKLM:\SYSTEM\CurrentControlSet\Services\$($state.ServiceName)" `
                        -Name DelayedAutoStart -Type DWord -Value 1 -ErrorAction Stop
                }
                'Automatic' {
                    Set-Service -Name $state.ServiceName -StartupType Automatic -ErrorAction Stop
                    Set-ItemProperty -LiteralPath "HKLM:\SYSTEM\CurrentControlSet\Services\$($state.ServiceName)" `
                        -Name DelayedAutoStart -Type DWord -Value 0 -ErrorAction Stop
                }
                'Manual' {
                    Set-Service -Name $state.ServiceName -StartupType Manual -ErrorAction Stop
                    Set-ItemProperty -LiteralPath "HKLM:\SYSTEM\CurrentControlSet\Services\$($state.ServiceName)" `
                        -Name DelayedAutoStart -Type DWord -Value 0 -ErrorAction Stop
                }
                'Disabled' {
                    Set-Service -Name $state.ServiceName -StartupType Disabled -ErrorAction Stop
                    Set-ItemProperty -LiteralPath "HKLM:\SYSTEM\CurrentControlSet\Services\$($state.ServiceName)" `
                        -Name DelayedAutoStart -Type DWord -Value 0 -ErrorAction Stop
                }
            }
        }

        $verified = Get-LocalWindowsServiceState -Definition $definition
        $observedStatus = $verified.Status
        $observedStartupType = $verified.StartupType
        $verifiedValue = if ($attribute -eq 'Status') {
            $verified.Status
        }
        else {
            $verified.StartupType
        }
        if (-not [string]::Equals(
                $verifiedValue,
                $desiredValue,
                [StringComparison]::OrdinalIgnoreCase)) {
            throw "Verification failed; observed '$verifiedValue' instead of '$desiredValue'."
        }

        $success = $true
        $message = "Verified $attributeName=$verifiedValue."
    }
    catch {
        $message = $_.Exception.Message
        Write-AgentLog -Level WARN -Message "Remediation $commandId failed: $message"
    }

    Send-RemediationResult `
        -CommandId $commandId `
        -ComputerName $ComputerName `
        -FullyQualifiedDomainName $FullyQualifiedDomainName `
        -Success $success `
        -Message $message `
        -ObservedStatus $observedStatus `
        -ObservedStartupType $observedStartupType
}

function Invoke-RemediationCycle {
    param(
        [Parameter(Mandatory)][string]$ComputerName,
        [Parameter(Mandatory)][string]$FullyQualifiedDomainName
    )

    $token = Get-ProtectedToken
    if ([string]::IsNullOrWhiteSpace($token)) {
        throw 'A protected API token is required to pull remediation commands.'
    }

    $headers = @{ Authorization = ('Bearer {0}' -f $token.Trim()) }
    $path = Get-ConfigString -Name 'RemediationPullPath' `
        -Default '/api/v1/endpoint-remediation/pull'
    $uri = '{0}{1}' -f $script:Config.CentralApiUrl.TrimEnd('/'), $path
    $body = @{
        ComputerName = $ComputerName
        FullyQualifiedDomainName = $FullyQualifiedDomainName
    } | ConvertTo-Json
    $response = Invoke-RestMethod -Method Post -Uri $uri -Headers $headers `
        -ContentType 'application/json' -Body $body -TimeoutSec 30
    if ($null -eq $response.command) {
        return
    }

    Invoke-RemediationCommand `
        -Command $response.command `
        -ComputerName $ComputerName `
        -FullyQualifiedDomainName $FullyQualifiedDomainName
}

function Get-PolishUnit {
    param(
        [int]$Value,
        [string]$Singular,
        [string]$Few,
        [string]$Many
    )

    $absoluteValue = [math]::Abs($Value)
    if ($absoluteValue -eq 1) {
        return $Singular
    }
    if ($absoluteValue % 10 -in 2..4 -and $absoluteValue % 100 -notin 12..14) {
        return $Few
    }
    return $Many
}

function Format-MachineUpTime {
    param([TimeSpan]$Elapsed)

    $days = [int][math]::Floor($Elapsed.TotalDays)
    return '{0} {1} {2} {3} {4} {5}' -f `
        $days,
        (Get-PolishUnit -Value $days -Singular 'dzień' -Few 'dni' -Many 'dni'),
        $Elapsed.Hours,
        (Get-PolishUnit -Value $Elapsed.Hours -Singular 'godzina' -Few 'godziny' -Many 'godzin'),
        $Elapsed.Minutes,
        (Get-PolishUnit -Value $Elapsed.Minutes -Singular 'minuta' -Few 'minuty' -Many 'minut')
}

function Get-MachineUpTime {
    $operatingSystem = Get-CimInstance -ClassName Win32_OperatingSystem
    $lastBootUpTime = [DateTime]$operatingSystem.LastBootUpTime
    $elapsed = (Get-Date) - $lastBootUpTime
    if ($elapsed.TotalSeconds -lt 0) {
        throw "Last boot time is in the future: $lastBootUpTime"
    }

    $formatted = Format-MachineUpTime -Elapsed $elapsed
    New-CheckResult -Name 'MachineUpTime' -Status Pass -Details @{
        MachineUpTime = $formatted
        LastBootUpTime = $lastBootUpTime.ToString('o')
    }
}

function Send-Observation {
    param([object]$Observation)

    $token = Get-ProtectedToken
    $headers = @{}
    if ($token) {
        $headers.Authorization = "Bearer $token"
    }
    $uri = '{0}{1}' -f $script:Config.CentralApiUrl.TrimEnd('/'), $script:Config.ObservationPath
    Invoke-RestMethod -Method Post -Uri $uri -Headers $headers -ContentType 'application/json' `
        -Body ($Observation | ConvertTo-Json -Depth 8) -TimeoutSec 30 | Out-Null
}

function Send-Spool {
    if (-not (Test-Path -LiteralPath $script:Config.SpoolPath)) {
        return
    }
    foreach ($file in @(Get-ChildItem -LiteralPath $script:Config.SpoolPath -Filter '*.json' | Sort-Object Name)) {
        try {
            $observation = Get-Content -Raw -LiteralPath $file.FullName | ConvertFrom-Json
            Send-Observation -Observation $observation
            Remove-Item -LiteralPath $file.FullName -Force
        }
        catch {
            Write-AgentLog -Level WARN -Message "Spool delivery failed for $($file.Name): $($_.Exception.Message)"
            break
        }
    }
}

function Save-ToSpool {
    param([object]$Observation)

    New-Item -ItemType Directory -Path $script:Config.SpoolPath -Force | Out-Null
    $fileName = '{0}-{1}.json' -f ([DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')), ([Guid]::NewGuid().ToString('N'))
    $Observation | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $script:Config.SpoolPath $fileName) -Encoding UTF8
}

function Save-AgentConfiguration {
    $temporaryPath = '{0}.{1}.tmp' -f $ConfigPath, ([Guid]::NewGuid().ToString('N'))
    try {
        $script:Config | ConvertTo-Json -Depth 8 |
            Set-Content -LiteralPath $temporaryPath -Encoding UTF8
        Move-Item -LiteralPath $temporaryPath -Destination $ConfigPath -Force
    }
    finally {
        if (Test-Path -LiteralPath $temporaryPath) {
            Remove-Item -LiteralPath $temporaryPath -Force
        }
    }
}

function Get-ReportScheduleSlot {
    param([Parameter(Mandatory)][string]$FullyQualifiedDomainName)

    $windowMilliseconds = 300000
    $property = $script:Config.PSObject.Properties['ReportScheduleSlotMilliseconds']
    $windowProperty = $script:Config.PSObject.Properties['ReportScheduleWindowMilliseconds']
    if ($null -ne $property -and $null -ne $property.Value) {
        $configuredSlot = 0
        if ([int]::TryParse([string]$property.Value, [ref]$configuredSlot) -and
            $configuredSlot -ge 0 -and $configuredSlot -lt $windowMilliseconds -and
            $null -ne $windowProperty -and
            [int]$windowProperty.Value -eq $windowMilliseconds) {
            return $configuredSlot
        }

        Write-AgentLog -Level WARN -Message 'Configured report schedule slot/window is invalid or stale; requesting a new assignment.'
    }

    $token = Get-ProtectedToken
    if ([string]::IsNullOrWhiteSpace($token)) {
        throw 'A protected API token is required to allocate the report schedule slot.'
    }

    $schedulePath = [string]$script:Config.ScheduleEndpointPath
    if ([string]::IsNullOrWhiteSpace($schedulePath)) {
        throw 'ScheduleEndpointPath is missing from the agent configuration.'
    }

    $headers = @{ Authorization = "Bearer $token" }
    $uri = '{0}{1}' -f $script:Config.CentralApiUrl.TrimEnd('/'), $schedulePath
    $response = Invoke-RestMethod -Method Post -Uri $uri -Headers $headers `
        -ContentType 'application/json' `
        -Body (@{ FullyQualifiedDomainName = $FullyQualifiedDomainName } | ConvertTo-Json) `
        -TimeoutSec 30

    $slot = 0
    if (-not [int]::TryParse([string]$response.SlotMilliseconds, [ref]$slot) -or
        $slot -lt 0 -or $slot -ge $windowMilliseconds) {
        throw 'The central API returned an invalid report schedule slot.'
    }

    if ($null -eq $property) {
        $script:Config | Add-Member -MemberType NoteProperty `
            -Name ReportScheduleSlotMilliseconds -Value $slot
    }
    else {
        $property.Value = $slot
    }
    if ($null -eq $windowProperty) {
        $script:Config | Add-Member -MemberType NoteProperty `
            -Name ReportScheduleWindowMilliseconds -Value $windowMilliseconds
    }
    else {
        $windowProperty.Value = $windowMilliseconds
    }
    Save-AgentConfiguration
    Write-AgentLog -Message "Report schedule slot allocated: $slot milliseconds."
    return $slot
}

function Wait-ForReportScheduleSlot {
    param([Parameter(Mandatory)][int]$SlotMilliseconds)

    $windowMilliseconds = 300000
    $nowMilliseconds = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
    $elapsedMilliseconds = [int]($nowMilliseconds % $windowMilliseconds)
    $waitMilliseconds = $SlotMilliseconds - $elapsedMilliseconds
    if ($waitMilliseconds -le 0) {
        $waitMilliseconds += $windowMilliseconds
    }

    Write-AgentLog -Message "Waiting $waitMilliseconds milliseconds for the report schedule slot."
    Start-Sleep -Milliseconds $waitMilliseconds
}

if (-not (Test-Path -LiteralPath $ConfigPath)) {
    throw "Configuration file not found: $ConfigPath"
}

$script:Config = Get-Content -Raw -LiteralPath $ConfigPath | ConvertFrom-Json
New-Item -ItemType Directory -Path (Split-Path -Parent $script:Config.LogPath) -Force | Out-Null
New-Item -ItemType Directory -Path $script:Config.SpoolPath -Force | Out-Null
$computerSystem = Get-CimInstance Win32_ComputerSystem
$fullyQualifiedDomainName = $null
if (-not [string]::IsNullOrWhiteSpace($computerSystem.DNSHostName) -and
    -not [string]::IsNullOrWhiteSpace($computerSystem.Domain) -and
    $computerSystem.Domain -ne 'WORKGROUP')
{
    $fullyQualifiedDomainName = '{0}.{1}' -f $computerSystem.DNSHostName, $computerSystem.Domain
}
if ([string]::IsNullOrWhiteSpace($fullyQualifiedDomainName))
{
    try
    {
        $fullyQualifiedDomainName = [System.Net.Dns]::GetHostEntry($env:COMPUTERNAME).HostName
    }
    catch [System.Net.Sockets.SocketException]
    {
        Write-AgentLog -Level WARN -Message 'FQDN lookup failed; using the short computer name.'
        $fullyQualifiedDomainName = $env:COMPUTERNAME
    }
}

$observation = [pscustomobject]@{
    SchemaVersion = '1.0'
    AgentVersion = $script:AgentVersion
    CollectedAtUtc = [DateTime]::UtcNow.ToString('o')
    ComputerName = $env:COMPUTERNAME
    FullyQualifiedDomainName = $fullyQualifiedDomainName
    OperatingSystem = (Get-CimInstance Win32_OperatingSystem).Caption
    Results = @(
        Invoke-Check -Name 'FirewallRules' -Check ${function:Get-FirewallRules}
        Invoke-Check -Name 'ZabbixVersion' -Check ${function:Get-ZabbixVersion}
        Invoke-Check -Name 'QualysVersion' -Check ${function:Get-QualysVersion}
        Invoke-Check -Name 'InstalledApplications' -Check ${function:Get-InstalledApplicationChecks}
        Invoke-Check -Name 'IPConfiguration' -Check ${function:Get-IPConfiguration}
        Invoke-Check -Name 'PendingReboot' -Check ${function:Get-PendingReboot}
        Invoke-Check -Name 'MachineUpTime' -Check ${function:Get-MachineUpTime}
        Get-WindowsServiceChecks
    )
}

$script:ReportMutex = [Threading.Mutex]::new($false, 'Global\WindowsEndpointAgentReport')
if (-not $script:ReportMutex.WaitOne(0)) {
    Write-AgentLog -Level WARN -Message 'Another agent instance is already running; skipping this invocation.'
    exit 0
}

$exitCode = 0
try {
    try {
        $reportScheduleSlot = Get-ReportScheduleSlot `
            -FullyQualifiedDomainName $fullyQualifiedDomainName
        Wait-ForReportScheduleSlot -SlotMilliseconds $reportScheduleSlot
        try {
            Invoke-RemediationCycle `
                -ComputerName $env:COMPUTERNAME `
                -FullyQualifiedDomainName $fullyQualifiedDomainName
        }
        catch {
            Write-AgentLog -Level WARN -Message "Remediation cycle failed: $($_.Exception.Message)"
        }
        Send-Spool
        Send-Observation -Observation $observation
        Write-AgentLog -Message 'Observation delivered successfully.'
    }
    catch {
        Write-AgentLog -Level WARN -Message "Observation delivery failed: $($_.Exception.Message)"
        Save-ToSpool -Observation $observation
        $exitCode = 1
    }
}
finally {
    $script:ReportMutex.ReleaseMutex()
    $script:ReportMutex.Dispose()
}

if ($exitCode -ne 0) {
    exit $exitCode
}
