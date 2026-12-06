#requires -Version 5.1
# Shared server-only helpers. Never print configuration or connection strings.
function Get-ProjectLensSqlConnection {
    Import-Module WebAdministration
    Add-Type -AssemblyName System.Data
    $site = Get-Website -Name ProjectLens
    if (!$site -or $site.ApplicationPool -ne 'ProjectLensPool') { throw 'Unexpected IIS site/pool.' }
    $target = [IO.Path]::GetFullPath([Environment]::ExpandEnvironmentVariables($site.PhysicalPath)).TrimEnd('\')
    if ($target -ne 'C:\inetpub\ProjectLens') { throw 'Unexpected website directory.' }
    $values = @{}
    $config = [xml][IO.File]::ReadAllText((Join-Path $target 'web.config'))
    foreach ($variable in $config.SelectNodes('//environmentVariable')) { $values[[string]$variable.name] = [string]$variable.value }
    $pool = Get-Item 'IIS:\AppPools\ProjectLensPool'
    foreach ($variable in $pool.environmentVariables.Collection) { $values[[string]$variable.name] = [string]$variable.value }
    $environmentName = 'Production'
    foreach ($name in @('ASPNETCORE_ENVIRONMENT', 'DOTNET_ENVIRONMENT')) {
        $machine = [Environment]::GetEnvironmentVariable($name, 'Machine')
        if ($machine) { $environmentName = $machine }
        if ($values.ContainsKey($name)) { $environmentName = $values[$name] }
    }
    if ($environmentName -notmatch '^[A-Za-z0-9_-]+$') { throw 'Unexpected environment name.' }
    $connection = $null
    foreach ($name in @('appsettings.json', ('appsettings.' + $environmentName + '.json'))) {
        $path = Join-Path $target $name
        if (Test-Path -LiteralPath $path) {
            $settings = Get-Content -LiteralPath $path -Raw | ConvertFrom-Json
            if ($settings.ConnectionStrings.DefaultConnection) { $connection = [string]$settings.ConnectionStrings.DefaultConnection }
        }
    }
    $machine = [Environment]::GetEnvironmentVariable('ConnectionStrings__DefaultConnection', 'Machine')
    if ($machine) { $connection = $machine }
    if ($values.ContainsKey('ConnectionStrings__DefaultConnection')) { $connection = $values['ConnectionStrings__DefaultConnection'] }
    if (!$connection) { throw 'No server database connection configured.' }
    $connection = $connection -replace '(?i)(^|;)\s*Encrypt\s*=\s*Mandatory\s*(?=;|$)', '$1Encrypt=True'
    $connection = $connection -replace '(?i)(^|;)\s*Encrypt\s*=\s*Optional\s*(?=;|$)', '$1Encrypt=False'
    $builder = [System.Data.SqlClient.SqlConnectionStringBuilder]::new($connection)
    $builder['Connect Timeout'] = 8
    return [System.Data.SqlClient.SqlConnection]::new($builder.ConnectionString)
}

function Assert-ProjectLensMigrationsApplied {
    param([Parameter(Mandatory)][string[]]$MigrationIds)
    if (!$MigrationIds.Count) { throw 'Release contains no discoverable migration IDs.' }
    $database = Get-ProjectLensSqlConnection
    try {
        $database.Open()
        $command = $database.CreateCommand()
        $command.CommandTimeout = 15
        $command.CommandText = 'SELECT MigrationId FROM dbo.__EFMigrationsHistory;'
        $applied = @{}
        $reader = $command.ExecuteReader()
        try { while ($reader.Read()) { $applied[$reader.GetString(0)] = $true } } finally { $reader.Close() }
        $pending = @($MigrationIds | Where-Object { !$applied.ContainsKey($_) })
        if ($pending.Count) { throw ('Database migration review required before deployment: ' + ($pending -join ', ')) }
    } finally { $database.Dispose() }
}

function New-ProjectLensDatabaseBackup {
    $database = Get-ProjectLensSqlConnection
    try {
        $database.Open()
        $command = $database.CreateCommand()
        $command.CommandTimeout = 300
        $command.CommandText = "SELECT CONVERT(nvarchar(4000), SERVERPROPERTY('InstanceDefaultBackupPath'));"
        $directory = [string]$command.ExecuteScalar()
        if (!$directory -or ![IO.Path]::IsPathRooted($directory)) { throw 'SQL Server default backup directory is unavailable.' }
        $command.CommandText = "SELECT CONVERT(nvarchar(128), SERVERPROPERTY('MachineName'));"
        if ([string]$command.ExecuteScalar() -ne $env:COMPUTERNAME) { throw 'This backup helper expects SQL Server on the EC2 machine.' }
        $path = Join-Path $directory ('ProjectLens-cd-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [Guid]::NewGuid().ToString('N') + '.bak')
        $quotedDatabase = '[' + $database.Database.Replace(']', ']]') + ']'
        $command.CommandText = 'BACKUP DATABASE ' + $quotedDatabase + ' TO DISK = @backupPath WITH COPY_ONLY, CHECKSUM;'
        $null = $command.Parameters.Add('@backupPath', [System.Data.SqlDbType]::NVarChar, 4000)
        $command.Parameters['@backupPath'].Value = $path
        $null = $command.ExecuteNonQuery()
        $command.CommandText = @'
SELECT TOP (1) bs.backup_finish_date
FROM msdb.dbo.backupset AS bs
JOIN msdb.dbo.backupmediafamily AS bmf ON bs.media_set_id = bmf.media_set_id
WHERE bs.database_name = DB_NAME() AND bs.type = 'D' AND bs.is_copy_only = 1
AND bs.has_backup_checksums = 1 AND bmf.physical_device_name = @backupPath
AND bs.backup_finish_date >= DATEADD(minute, -5, GETDATE())
ORDER BY bs.backup_finish_date DESC;
'@
        $finished = $command.ExecuteScalar()
        if (!$finished -or $finished -is [DBNull]) { throw 'SQL backup completion/checksum metadata not found.' }
        $file = Get-Item -LiteralPath $path
        if ($file.Length -le 0) { throw 'SQL backup file is empty.' }
        return [pscustomobject]@{ path = $path; finishedAtServerTime = ([datetime]$finished).ToString('s'); bytes = $file.Length }
    } finally { $database.Dispose() }
}
