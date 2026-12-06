#requires -Version 5.1
#requires -RunAsAdministrator
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^[a-fA-F0-9]{40}$')][string]$ExpectedCommit,
    [switch]$Deploy,
    [string]$SmokeTestUrl
)
$ErrorActionPreference = 'Stop'
Import-Module WebAdministration
$site = Get-Website -Name 'ProjectLens'
if (!$site -or $site.ApplicationPool -ne 'ProjectLensPool') { throw 'Expected ProjectLens IIS site using ProjectLensPool.' }
$target = [IO.Path]::GetFullPath([Environment]::ExpandEnvironmentVariables($site.PhysicalPath)).TrimEnd('\')
if ($target -ne 'C:\inetpub\ProjectLens') { throw 'Unexpected IIS target. No files changed.' }
foreach ($name in @('web.config', 'appsettings.json')) {
    if (!(Test-Path -LiteralPath (Join-Path $target $name) -PathType Leaf)) { throw "Missing SERVER $name. No files changed." }
}
$config = [xml][IO.File]::ReadAllText((Join-Path $target 'web.config'))
if (!$config.configuration.location.'system.webServer'.aspNetCore) { throw 'Unexpected ASP.NET Core web.config.' }
$app = Join-Path $PSScriptRoot 'app'
$manifest = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'release.json') -Raw | ConvertFrom-Json
if ($manifest.commit -ne $ExpectedCommit) { throw 'Package commit differs from selected workflow commit.' }
if (@($manifest.files).Count -eq 0) { throw 'Empty release manifest.' }
$seen = @{}
foreach ($file in $manifest.files) {
    $relative = [string]$file.path
    if ([IO.Path]::IsPathRooted($relative) -or $relative -match '(^|[\\/])\.\.([\\/]|$)|:|\\') { throw 'Invalid manifest path.' }
    if ($relative -match '(^|/)(web\.config|appsettings[^/]*\.json|\.env[^/]*|secrets\.json|App_Data|logs|uploads|DataProtection-Keys|keys)(/|$)|\.(pfx|pem|key)$') { throw 'Package contains protected files.' }
    if ($seen.ContainsKey($relative)) { throw 'Duplicate manifest path.' }
    $seen[$relative] = $true
    $path = Join-Path $app $relative
    if (!(Test-Path -LiteralPath $path -PathType Leaf) -or (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $file.sha256) { throw "Package integrity failed: $relative" }
}
foreach ($file in Get-ChildItem -LiteralPath $app -Recurse -File) {
    $relative = $file.FullName.Substring($app.Length + 1).Replace('\', '/')
    if (!$seen.ContainsKey($relative)) { throw "Unlisted package file: $relative" }
}
foreach ($name in @('ProjectLens.dll', 'ProjectLens.Infrastructure.dll', 'ProjectLens.deps.json', 'ProjectLens.runtimeconfig.json', 'wwwroot/ProjectLens.styles.css', 'runtimes/win-x64/native/copilot.exe')) {
    if (!$seen.ContainsKey($name)) { throw "Required file absent: $name" }
}
$runtimeConfig = Get-Content -LiteralPath (Join-Path $app 'ProjectLens.runtimeconfig.json') -Raw | ConvertFrom-Json
if ($runtimeConfig.runtimeOptions.tfm -ne 'net10.0') { throw 'Expected net10.0 application.' }
$runtimeList = & 'C:\Program Files\dotnet\dotnet.exe' --list-runtimes
if ($LASTEXITCODE -ne 0 -or !($runtimeList -match '^Microsoft.AspNetCore.App 10\.') -or !($runtimeList -match '^Microsoft.NETCore.App 10\.')) { throw '.NET 10 runtimes missing.' }
Write-Host "Validated release $ExpectedCommit for $target; migration source files: $($manifest.migrationSourceFiles)."
if (!$Deploy) {
    Write-Host 'VALIDATION ONLY: website files, database and IIS state unchanged.'
    if ([int]$manifest.migrationSourceFiles -le 0) { Write-Warning 'Actual deployment blocked until reviewed migrations are committed.' }
    exit 0
}
if ([int]$manifest.migrationSourceFiles -le 0) { throw 'No migration sources: review and commit migration history before deployment.' }
$url = $null
if (![Uri]::TryCreate($SmokeTestUrl, [UriKind]::Absolute, [ref]$url) -or $url.Scheme -ne 'https') { throw 'Set PROJECTLENS_SMOKE_TEST_URL to actual HTTPS login URL.' }
if ((Get-WebAppPoolState -Name 'ProjectLensPool').Value -ne 'Started') { throw 'Existing pool must be Started before deployment.' }
# Database preflight and backup finish before any IIS state or website file changes.
. (Join-Path $PSScriptRoot 'ProjectLens-Database.ps1')
Assert-ProjectLensMigrationsApplied -MigrationIds @($manifest.migrationIds)
$sqlBackup = New-ProjectLensDatabaseBackup
Write-Host "Fresh SQL backup: $($sqlBackup.path); bytes: $($sqlBackup.bytes)."
$backupBase = 'C:\Backups\ProjectLens'
New-Item -ItemType Directory -Path $backupBase -Force | Out-Null
# Backups include production configuration: restrict access to SYSTEM/Administrators.
& icacls.exe $backupBase /inheritance:r /grant:r '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'Could not restrict backup permissions.' }
$backup = Join-Path $backupBase ((Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + $ExpectedCommit.Substring(0, 8) + '-' + [Guid]::NewGuid().ToString('N').Substring(0, 6))
New-Item -ItemType Directory -Path $backup | Out-Null
$copyStarted = $false
try {
    Stop-WebAppPool -Name 'ProjectLensPool'
    for ($attempt = 0; $attempt -lt 60; $attempt++) {
        if ((Get-WebAppPoolState -Name 'ProjectLensPool').Value -eq 'Stopped') { break }
        Start-Sleep -Milliseconds 500
    }
    if ((Get-WebAppPoolState -Name 'ProjectLensPool').Value -ne 'Stopped') { throw 'Pool did not stop.' }
    & robocopy.exe $target $backup /E /COPY:DAT /DCOPY:DAT /XJ /R:1 /W:1 /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { throw 'Site backup failed; release files not copied.' }
    Write-Host "Site-file backup: $backup (not a SQL backup)."
    $copyStarted = $true
    # Overlay only: preserve server configuration, photos, uploads and key directories.
    & robocopy.exe $app $target /E /COPY:DAT /DCOPY:DAT /XJ /R:2 /W:1 /NFL /NDL /NJH /NJS /NP /XF web.config 'appsettings*.json' '.env*' secrets.json '*.pfx' '*.pem' '*.key' /XD logs uploads App_Data DataProtection-Keys keys | Out-Null
    if ($LASTEXITCODE -ge 8) { throw 'Release copy failed.' }
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'release.json') -Destination (Join-Path $backup 'deployed-release.json')
    Start-WebAppPool -Name 'ProjectLensPool'
    $healthy = $false
    for ($attempt = 0; $attempt -lt 12; $attempt++) {
        try {
            $response = Invoke-WebRequest -Uri $url.AbsoluteUri -UseBasicParsing -TimeoutSec 15 -MaximumRedirection 0
            if ([int]$response.StatusCode -eq 200 -and $response.Content -match '(?i)type\s*=\s*["\x27]password["\x27]') { $healthy = $true; break }
        } catch { Write-Host 'Login smoke check not ready; retrying.' }
        Start-Sleep -Seconds 5
    }
    if (!$healthy) { throw 'Login smoke check failed; this is an HTTP check, not a full feature/SQL test.' }
    Write-Host "Deployment succeeded: $ExpectedCommit; login page returned a password field."
} catch {
    if ($copyStarted) {
        if ((Get-WebAppPoolState -Name 'ProjectLensPool').Value -eq 'Started') { Stop-WebAppPool -Name 'ProjectLensPool' }
        Write-Warning 'Pool left stopped. Review logs and database compatibility before file recovery; no automatic database rollback.'
    } elseif ((Get-WebAppPoolState -Name 'ProjectLensPool').Value -eq 'Stopped') { Start-WebAppPool -Name 'ProjectLensPool' }
    Write-Host "Backup location: $backup"
    throw
}
exit 0
