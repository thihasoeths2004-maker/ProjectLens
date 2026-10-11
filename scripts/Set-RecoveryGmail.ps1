#requires -Version 5.1
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$AppPasswordFile
)

$ErrorActionPreference = 'Stop'
$projectFile = Join-Path $PSScriptRoot '..\ProjectLens\ProjectLens.csproj'
$null = Get-Command dotnet -ErrorAction Stop
$passwordPath = (Resolve-Path -LiteralPath $AppPasswordFile).Path
$appPassword = [regex]::Replace([System.IO.File]::ReadAllText($passwordPath), '\s', '')
if ($appPassword -notmatch '^[a-zA-Z0-9]{16}$') {
    throw 'The file must contain only the 16-character Google app password, optionally separated by spaces or newlines.'
}

[xml]$project = [System.IO.File]::ReadAllText((Resolve-Path -LiteralPath $projectFile).Path)
$secretId = [string]($project.Project.PropertyGroup.UserSecretsId | Where-Object { $_ } | Select-Object -First 1)
if ([string]::IsNullOrWhiteSpace($secretId)) { throw 'The project must have a UserSecretsId.' }
$appData = [Environment]::GetEnvironmentVariable('APPDATA')
if ([string]::IsNullOrWhiteSpace($appData)) {
    $appData = [Environment]::GetFolderPath([Environment+SpecialFolder]::ApplicationData)
}
if ([string]::IsNullOrWhiteSpace($appData)) { throw 'This setup script requires the Windows development user-secret store.' }
$secretPath = Join-Path $appData "Microsoft\UserSecrets\$secretId\secrets.json"
$values = @{}
if (Test-Path -LiteralPath $secretPath) {
    $stored = [System.IO.File]::ReadAllText($secretPath) | ConvertFrom-Json
    foreach ($property in $stored.PSObject.Properties) { $values[$property.Name] = $property.Value }
}

# Preserve the recovery key across setup runs; changing it invalidates pending recovery state.
if ($values.ContainsKey('PasswordRecovery:DigestKey')) {
    try { $keyBytes = [Convert]::FromBase64String([string]$values['PasswordRecovery:DigestKey']) }
    catch { throw 'The existing recovery key is invalid. Resolve it without silently replacing the key.' }
    if ($keyBytes.Length -ne 32) { throw 'The existing recovery key must decode to 32 bytes.' }
} else {
    $keyBytes = New-Object byte[] 32
    $random = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try { $random.GetBytes($keyBytes) } finally { $random.Dispose() }
    $values['PasswordRecovery:DigestKey'] = [Convert]::ToBase64String($keyBytes)
}
$values['GmailEmail:Enabled'] = 'true'
$values['GmailEmail:SenderEmail'] = 'dirace.projectlens@gmail.com'
$values['GmailEmail:SenderName'] = 'ProjectLens | Dirace Technology'
$values['GmailEmail:AppPassword'] = $appPassword
$values['PasswordRecovery:Enabled'] = 'true'

# Pass the values through stdin, never as command-line arguments or a repository file.
$values | ConvertTo-Json -Depth 20 -Compress | dotnet user-secrets set --project $projectFile
if ($LASTEXITCODE -ne 0) { throw 'Unable to update the development user-secret store.' }

# Verify the caller's file before reporting success; do not display any secret values.
$verified = [System.IO.File]::ReadAllText($secretPath) | ConvertFrom-Json
if ([string]$verified.'GmailEmail:AppPassword' -cne $appPassword -or
    [string]$verified.'PasswordRecovery:DigestKey' -cne [string]$values['PasswordRecovery:DigestKey'] -or
    [string]$verified.'GmailEmail:SenderEmail' -cne 'dirace.projectlens@gmail.com' -or
    [string]$verified.'GmailEmail:Enabled' -ine 'true' -or
    [string]$verified.'PasswordRecovery:Enabled' -ine 'true') {
    throw 'The caller''s secret file did not contain the expected settings after setup. Check APPDATA and the project UserSecretsId.'
}
Write-Output ('Verified secret file: ' + $secretPath)
Write-Output 'Gmail and password recovery are enabled for local Development. Restart ProjectLens to apply the settings.'
Write-Output 'This script does not authenticate to Gmail, send email, or change staff passwords.'
