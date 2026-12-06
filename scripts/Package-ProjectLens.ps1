#requires -Version 5.1
param(
    [Parameter(Mandatory)][string]$PublishPath,
    [Parameter(Mandatory)][string]$OutputPath,
    [Parameter(Mandatory)][ValidatePattern('^[a-fA-F0-9]{40}$')][string]$Commit,
    [Parameter(Mandatory)][string]$RepositoryPath
)
$ErrorActionPreference = 'Stop'
$published = (Resolve-Path -LiteralPath $PublishPath).Path
$output = [IO.Path]::GetFullPath($OutputPath)
if (Test-Path -LiteralPath $output) { throw 'Choose a new package output directory.' }
if ($output.StartsWith($published.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'Output must be outside publish directory.' }
$app = Join-Path $output 'app'
New-Item -ItemType Directory -Path $app -Force | Out-Null
# Match the old IIS package: server settings and persistent data stay on EC2.
& robocopy.exe $published $app /E /COPY:DAT /DCOPY:DAT /XJ /R:1 /W:1 /NFL /NDL /NJH /NJS /NP /XF web.config 'appsettings*.json' '.env*' secrets.json '*.pfx' '*.pem' '*.key' '*.pdb' /XD App_Data logs uploads DataProtection-Keys keys | Out-Null
if ($LASTEXITCODE -ge 8) { throw 'Package copy failed.' }
foreach ($name in @('ProjectLens.dll', 'ProjectLens.Infrastructure.dll', 'ProjectLens.deps.json', 'ProjectLens.runtimeconfig.json', 'wwwroot/ProjectLens.styles.css', 'runtimes/win-x64/native/copilot.exe')) {
    if (!(Test-Path -LiteralPath (Join-Path $app $name) -PathType Leaf)) { throw "Package missing: $name" }
}
$files = @(Get-ChildItem -LiteralPath $app -Recurse -File | ForEach-Object {
    $relative = $_.FullName.Substring($app.Length + 1).Replace('\', '/')
    if ($relative -match '(^|/)(web\.config|appsettings[^/]*\.json|\.env[^/]*|secrets\.json|App_Data|logs|uploads|DataProtection-Keys|keys)(/|$)|\.(pfx|pem|key)$') { throw "Protected file in package: $relative" }
    [ordered]@{ path = $relative; sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash }
})
$migrations = @(Get-ChildItem -LiteralPath (Join-Path $RepositoryPath 'ProjectLens.Infrastructure/Migrations') -Filter '*.cs' -File -ErrorAction SilentlyContinue)
$migrationIds = @($migrations | ForEach-Object {
    foreach ($match in [regex]::Matches([IO.File]::ReadAllText($_.FullName), '\[Migration\("([^"]+)"\)\]')) { $match.Groups[1].Value }
} | Sort-Object -Unique)
[ordered]@{ commit = $Commit; migrationSourceFiles = $migrations.Count; migrationIds = $migrationIds; files = $files } |
    ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $output 'release.json') -Encoding UTF8
foreach ($name in @('Deploy-ProjectLens.ps1', 'ProjectLens-Database.ps1')) { Copy-Item -LiteralPath (Join-Path $PSScriptRoot $name) -Destination $output }
Write-Host "Packaged $($files.Count) files for $Commit; migration source files: $($migrations.Count)."
if (!$migrations.Count) { Write-Warning 'Migrations absent: validation allowed, actual deployment blocked.' }
# robocopy's success codes 1-7 must not fail the PowerShell workflow step.
exit 0
