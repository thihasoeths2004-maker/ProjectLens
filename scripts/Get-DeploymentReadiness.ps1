#requires -Version 5.1
#requires -RunAsAdministrator
# Read-only: report configuration metadata, migration IDs and SQL backup history.
$ErrorActionPreference = 'Stop'
Import-Module WebAdministration
$site = Get-Website -Name ProjectLens
if (!$site -or $site.ApplicationPool -ne 'ProjectLensPool') { throw 'Unexpected IIS site/pool.' }
$target = [IO.Path]::GetFullPath([Environment]::ExpandEnvironmentVariables($site.PhysicalPath)).TrimEnd('\')
if ($target -ne 'C:\inetpub\ProjectLens') { throw 'Unexpected IIS site directory.' }
$report = [ordered]@{ site = 'ProjectLens'; bindings = @(); certificateDnsNames = @(); loginChecks = @(); sqlConnection = $null; migrations = @(); sqlBackups = @(); limitations = @() }
$report.bindings = @(Get-WebBinding -Name ProjectLens | ForEach-Object {
    [ordered]@{ protocol = $_.protocol; address = $_.bindingInformation }
})
$loginUrls = @()
foreach ($store in @('Cert:\LocalMachine\My', 'Cert:\LocalMachine\WebHosting')) {
    if (!(Test-Path -LiteralPath $store)) { continue }
    foreach ($certificate in Get-ChildItem -LiteralPath $store) {
        foreach ($dnsName in $certificate.DnsNameList) {
            if ($dnsName.Unicode -and $dnsName.Unicode -notmatch '\*') { $report.certificateDnsNames += [string]$dnsName.Unicode }
        }
    }
}
foreach ($dnsName in @($report.certificateDnsNames | Select-Object -Unique)) { $loginUrls += 'https://' + $dnsName + '/login' }
foreach ($binding in $report.bindings) {
    if ($binding.protocol -ne 'https') { continue }
    $parts = $binding.address.Split(':')
    $hostName = $parts[-1]
    $port = $parts[-2]
    if (!$hostName) { continue }
    $authority = $hostName
    if ($port -ne '443') { $authority += ':' + $port }
    $loginUrls += 'https://' + $authority + '/login'
}
foreach ($url in @($loginUrls | Select-Object -Unique)) {
    try {
        $response = Invoke-WebRequest -Uri $url -UseBasicParsing -MaximumRedirection 0 -TimeoutSec 15
        $report.loginChecks += [ordered]@{ url = $url; status = [int]$response.StatusCode; passwordField = [bool]($response.Content -match '(?i)type\s*=\s*["\x27]password["\x27]') }
    } catch { $report.loginChecks += [ordered]@{ url = $url; result = 'HTTP check unavailable'; errorType = $_.Exception.GetType().Name } }
}

# Server configuration is shared with the deployment/backup helpers.
$stage = 'server SQL configuration'
try {
    . (Join-Path $PSScriptRoot 'ProjectLens-Database.ps1')
    $database = Get-ProjectLensSqlConnection
    $builder = [System.Data.SqlClient.SqlConnectionStringBuilder]::new($database.ConnectionString)
    $report.sqlConnection = [ordered]@{ authentication = $(if ($builder.IntegratedSecurity) { 'Windows integrated' } else { 'SQL login' }); errorNumbers = @() }
    try {
        $stage = 'opening read-only metadata connection'
        $database.Open()
        $command = $database.CreateCommand()
        $command.CommandTimeout = 10
        $command.CommandText = 'SELECT MigrationId FROM dbo.__EFMigrationsHistory ORDER BY MigrationId;'
        try {
            $reader = $command.ExecuteReader()
            try { while ($reader.Read()) { $report.migrations += $reader.GetString(0) } } finally { $reader.Close() }
        } catch { $report.limitations += 'Applied migration IDs could not be read.' }
        $command.CommandText = @'
SELECT TOP (5) bs.backup_finish_date, bs.type, bs.is_copy_only, bmf.physical_device_name
FROM msdb.dbo.backupset AS bs
JOIN msdb.dbo.backupmediafamily AS bmf ON bs.media_set_id = bmf.media_set_id
WHERE bs.database_name = DB_NAME() AND bs.type = 'D'
ORDER BY bs.backup_finish_date DESC;
'@
        try {
            $reader = $command.ExecuteReader()
            try {
                while ($reader.Read()) {
                    $report.sqlBackups += [ordered]@{ finishedAtServerTime = $reader.GetDateTime(0).ToString('s'); type = $reader.GetString(1); copyOnly = $reader.GetBoolean(2); location = [string]$reader.GetValue(3) }
                }
            } finally { $reader.Close() }
        } catch { $report.limitations += 'SQL backup history unavailable; permissions or backup location must be checked manually.' }
    } finally { $database.Dispose() }
} catch {
    $report.limitations += ($stage + ' unavailable: ' + $_.Exception.GetType().Name)
    $baseError = $_.Exception.GetBaseException()
    if ($report.sqlConnection -and $baseError -is [System.Data.SqlClient.SqlException]) {
        $report.sqlConnection.errorNumbers = @($baseError.Errors | ForEach-Object { [ordered]@{ number = $_.Number; state = $_.State } })
    }
}
$report.limitations += 'Backup history does not establish that a backup file still exists or can be restored.'
$report.limitations += 'Custom application configuration providers may override the sources inspected here.'
$report | ConvertTo-Json -Depth 6
