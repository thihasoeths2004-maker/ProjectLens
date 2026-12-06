#requires -Version 5.1
#requires -RunAsAdministrator
# Read-only: report configuration metadata, migration IDs and SQL backup history.
$ErrorActionPreference = 'Stop'
Import-Module WebAdministration
$site = Get-Website -Name ProjectLens
if (!$site -or $site.ApplicationPool -ne 'ProjectLensPool') { throw 'Unexpected IIS site/pool.' }
$target = [IO.Path]::GetFullPath([Environment]::ExpandEnvironmentVariables($site.PhysicalPath)).TrimEnd('\')
if ($target -ne 'C:\inetpub\ProjectLens') { throw 'Unexpected IIS site directory.' }
$report = [ordered]@{ site = 'ProjectLens'; bindings = @(); loginChecks = @(); migrations = @(); sqlBackups = @(); limitations = @() }
$report.bindings = @(Get-WebBinding -Name ProjectLens | ForEach-Object {
    [ordered]@{ protocol = $_.protocol; address = $_.bindingInformation }
})
foreach ($binding in $report.bindings) {
    if ($binding.protocol -ne 'https') { continue }
    $parts = $binding.address.Split(':')
    $hostName = $parts[-1]
    $port = $parts[-2]
    if (!$hostName) { continue }
    $authority = $hostName
    if ($port -ne '443') { $authority += ':' + $port }
    $url = 'https://' + $authority + '/login'
    try {
        $response = Invoke-WebRequest -Uri $url -UseBasicParsing -MaximumRedirection 0 -TimeoutSec 15
        $report.loginChecks += [ordered]@{ url = $url; status = [int]$response.StatusCode; passwordField = [bool]($response.Content -match '(?i)type\s*=\s*["\x27]password["\x27]') }
    } catch { $report.loginChecks += [ordered]@{ url = $url; result = 'HTTP check unavailable'; errorType = $_.Exception.GetType().Name } }
}

# Read values in memory only. Never print settings or connection strings.
$connection = $null
try {
    $environmentValues = @{}
    $webConfig = [xml][IO.File]::ReadAllText((Join-Path $target 'web.config'))
    foreach ($variable in $webConfig.SelectNodes('//environmentVariable')) { $environmentValues[[string]$variable.name] = [string]$variable.value }
    $pool = Get-Item 'IIS:\AppPools\ProjectLensPool'
    foreach ($variable in $pool.environmentVariables.Collection) { $environmentValues[[string]$variable.name] = [string]$variable.value }
    $environmentName = 'Production'
    foreach ($name in @('ASPNETCORE_ENVIRONMENT', 'DOTNET_ENVIRONMENT')) {
        $machineValue = [Environment]::GetEnvironmentVariable($name, 'Machine')
        if ($machineValue) { $environmentName = $machineValue }
        if ($environmentValues.ContainsKey($name)) { $environmentName = $environmentValues[$name] }
    }
    if ($environmentName -notmatch '^[A-Za-z0-9_-]+$') { throw 'Unexpected environment name.' }
    foreach ($name in @('appsettings.json', ('appsettings.' + $environmentName + '.json'))) {
        $path = Join-Path $target $name
        if (Test-Path -LiteralPath $path) {
            $settings = Get-Content -LiteralPath $path -Raw | ConvertFrom-Json
            if ($settings.ConnectionStrings.DefaultConnection) { $connection = [string]$settings.ConnectionStrings.DefaultConnection }
        }
    }
    $machineConnection = [Environment]::GetEnvironmentVariable('ConnectionStrings__DefaultConnection', 'Machine')
    if ($machineConnection) { $connection = $machineConnection }
    if ($environmentValues.ContainsKey('ConnectionStrings__DefaultConnection')) { $connection = $environmentValues['ConnectionStrings__DefaultConnection'] }
    if (!$connection) { throw 'No connection found in known server configuration sources.' }
    Add-Type -AssemblyName System.Data
    $builder = New-Object System.Data.SqlClient.SqlConnectionStringBuilder
    $builder.ConnectionString = $connection
    $builder.ConnectTimeout = 8
    $database = New-Object System.Data.SqlClient.SqlConnection $builder.ConnectionString
    try {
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
} catch { $report.limitations += ('Server configuration/SQL metadata check unavailable: ' + $_.Exception.GetType().Name) }
$report.limitations += 'Backup history does not establish that a backup file still exists or can be restored.'
$report.limitations += 'Custom application configuration providers may override the sources inspected here.'
$report | ConvertTo-Json -Depth 6
