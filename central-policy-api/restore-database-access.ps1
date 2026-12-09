[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$Username,
    [Parameter(Mandatory)]
    [string]$Password
)

$ErrorActionPreference = 'Stop'
$credential = [pscredential]::new(
    $Username,
    (ConvertTo-SecureString $Password -AsPlainText -Force))
$jumpSession = New-PSSession `
    -ComputerName 'demo-endpoint-02.example.invalid' `
    -Authentication Negotiate `
    -Credential $credential

try {
    Invoke-Command -Session $jumpSession -ScriptBlock {
        param($TargetCredential)
        $targetSession = New-PSSession `
            -ComputerName 'demo-endpoint-07.example.invalid' `
            -Authentication Negotiate `
            -Credential $TargetCredential
        try {
            Invoke-Command -Session $targetSession -ScriptBlock {
                $connectionPath =
                    'C:\ProgramData\CentralPolicy\secrets\ConnectionStrings__PolicyDatabase'
                $builder = [System.Data.SqlClient.SqlConnectionStringBuilder]::new(
                    (Get-Content -Raw -LiteralPath $connectionPath).Trim())
                $databaseName = [string]$builder['Initial Catalog']
                $builder['Initial Catalog'] = 'master'
                $connection = [System.Data.SqlClient.SqlConnection]::new(
                    $builder.ConnectionString)
                try {
                    $connection.Open()
                    $command = $connection.CreateCommand()
                    $command.CommandTimeout = 30
                    $command.CommandText =
                        "ALTER DATABASE [$($databaseName.Replace(']', ']]'))] SET MULTI_USER;"
                    [void]$command.ExecuteNonQuery()

                    $verify = $connection.CreateCommand()
                    $verify.CommandText = @'
SELECT state_desc, user_access_desc
FROM sys.databases
WHERE name = @DatabaseName;
'@
                    [void]$verify.Parameters.Add(
                        '@DatabaseName',
                        [System.Data.SqlDbType]::NVarChar,
                        128)
                    $verify.Parameters['@DatabaseName'].Value = $databaseName
                    $reader = $verify.ExecuteReader()
                    try {
                        [void]$reader.Read()
                        [pscustomobject]@{
                            DatabaseName = $databaseName
                            State = [string]$reader['state_desc']
                            UserAccess = [string]$reader['user_access_desc']
                        }
                    }
                    finally {
                        $reader.Dispose()
                    }
                }
                finally {
                    $connection.Dispose()
                }
            }
        }
        finally {
            Remove-PSSession -Session $targetSession
        }
    } -ArgumentList $credential
}
finally {
    Remove-PSSession -Session $jumpSession
}
