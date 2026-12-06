#requires -Version 5.1
#requires -RunAsAdministrator
[CmdletBinding()]
param([Parameter(Mandatory)][switch]$ConfigureRunner)
$ErrorActionPreference = 'Stop'
if (!$ConfigureRunner) { throw 'Use -ConfigureRunner to explicitly request runner SQL access and a fresh backup.' }
. (Join-Path $PSScriptRoot 'ProjectLens-Database.ps1')
$database = Get-ProjectLensSqlConnection
try {
    $database.Open()
    $command = $database.CreateCommand()
    $command.CommandTimeout = 30
    $command.CommandText = "SELECT CONVERT(nvarchar(128), SERVERPROPERTY('MachineName'));"
    if ([string]$command.ExecuteScalar() -ne $env:COMPUTERNAME) { throw 'Expected SQL Server on this EC2 server.' }
    $command.CommandText = "SELECT IS_SRVROLEMEMBER('sysadmin');"
    if ([int]$command.ExecuteScalar() -ne 1) { throw 'Run this once using the SQL administrator Windows account. No permissions changed.' }
    # Grant only backup and metadata access. The runner does not receive SQL sysadmin,
    # schema-change permissions or general application-table read access.
    $command.CommandText = @'
IF SUSER_ID(N'NT AUTHORITY\SYSTEM') IS NULL
    CREATE LOGIN [NT AUTHORITY\SYSTEM] FROM WINDOWS;
IF DATABASE_PRINCIPAL_ID(N'NT AUTHORITY\SYSTEM') IS NULL
    CREATE USER [NT AUTHORITY\SYSTEM] FOR LOGIN [NT AUTHORITY\SYSTEM];
GRANT CONNECT TO [NT AUTHORITY\SYSTEM];
GRANT SELECT ON OBJECT::dbo.__EFMigrationsHistory TO [NT AUTHORITY\SYSTEM];
IF IS_ROLEMEMBER(N'db_backupoperator', N'NT AUTHORITY\SYSTEM') <> 1
    ALTER ROLE db_backupoperator ADD MEMBER [NT AUTHORITY\SYSTEM];
USE msdb;
IF DATABASE_PRINCIPAL_ID(N'NT AUTHORITY\SYSTEM') IS NULL
    CREATE USER [NT AUTHORITY\SYSTEM] FOR LOGIN [NT AUTHORITY\SYSTEM];
GRANT CONNECT TO [NT AUTHORITY\SYSTEM];
GRANT SELECT ON OBJECT::dbo.backupset TO [NT AUTHORITY\SYSTEM];
GRANT SELECT ON OBJECT::dbo.backupmediafamily TO [NT AUTHORITY\SYSTEM];
'@
    $null = $command.ExecuteNonQuery()
    Write-Host 'Runner SQL permissions configured: migration/backup metadata and database backups.'
} finally { $database.Dispose() }
$backup = New-ProjectLensDatabaseBackup
$database = Get-ProjectLensSqlConnection
try {
    $database.Open()
    $command = $database.CreateCommand()
    $command.CommandTimeout = 300
    $command.CommandText = 'RESTORE VERIFYONLY FROM DISK = @backupPath WITH CHECKSUM;'
    $null = $command.Parameters.Add('@backupPath', [System.Data.SqlDbType]::NVarChar, 4000)
    $command.Parameters['@backupPath'].Value = $backup.path
    $null = $command.ExecuteNonQuery()
} finally { $database.Dispose() }
Write-Host 'Fresh COPY_ONLY SQL backup created and RESTORE VERIFYONLY passed. No database restore or website deployment was performed.'
$backup | ConvertTo-Json
