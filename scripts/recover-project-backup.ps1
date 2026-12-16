param(
    [Parameter(Mandatory=$true)][string]$Backup,
    [Parameter(Mandatory=$true)][string]$ProjectCache,
    [Parameter(Mandatory=$true)][string]$Destination,
    [Parameter(Mandatory=$true)][string]$NewId
)
$ErrorActionPreference = 'Stop'
if ($NewId -cnotmatch '^[a-z0-9][a-z0-9-]{0,62}$') { throw 'NewId must contain lowercase ASCII letters, digits or hyphens.' }
if (Test-Path -LiteralPath $Destination) { throw 'Destination must not already exist.' }
$snapshot = Get-Content -LiteralPath $Backup -Raw | ConvertFrom-Json
if ($snapshot.version -ne 1 -or $snapshot.id -eq $NewId) { throw 'Unsupported backup, or NewId matches the original project.' }
$state = [Convert]::FromBase64String($snapshot.state)
foreach ($hash in $snapshot.media) { if ($hash -cnotmatch '^[0-9a-f]{64}$') { throw 'Invalid media hash in backup.' } }
New-Item -ItemType Directory -Path $Destination | Out-Null
[IO.File]::WriteAllBytes((Join-Path $Destination 'collaboration.bin'), $state)
@{ version = 1; id = $NewId; media = @($snapshot.media) } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $Destination 'project.json') -Encoding utf8
@{ name = "$($snapshot.name) (recovered)"; logo = $null } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $Destination 'metadata.json') -Encoding utf8
$missing = @()
if ($snapshot.media.Count -gt 0) {
    $mediaDir = Join-Path $Destination 'media'
    New-Item -ItemType Directory -Path $mediaDir | Out-Null
    foreach ($hash in $snapshot.media) {
        $source = Join-Path (Join-Path $ProjectCache 'editing/media') $hash
        if (Test-Path -LiteralPath $source -PathType Leaf) { Copy-Item -LiteralPath $source -Destination (Join-Path $mediaDir $hash) }
        else { $missing += $hash }
    }
}
Write-Host "Recovery folder created: $Destination. Open it using Open folder in Animastory."
if ($missing.Count -gt 0) { Write-Warning "Some media is missing: $($missing -join ', ')" }
