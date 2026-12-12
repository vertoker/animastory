param(
    [Parameter(Mandatory)][string]$Project,
    [Parameter(Mandatory)][int]$ProcessId,
    [Parameter(Mandatory)][string]$StartFile,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [ValidateRange(1, 600)][int]$DurationSeconds = 45
)
$ErrorActionPreference = 'Stop'
if ($Project -cnotmatch '^load-[a-f0-9]{12}$') { throw 'Only generated load project IDs are allowed.' }
New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
function Send-Editor($command) {
    $pipe = [IO.Pipes.NamedPipeClientStream]::new('.', "animastory-editor-v1-$Project", [IO.Pipes.PipeDirection]::InOut)
    try {
        $pipe.Connect(5000)
        $writer = [IO.StreamWriter]::new($pipe); $writer.AutoFlush = $true
        $reader = [IO.StreamReader]::new($pipe)
        $writer.WriteLine(($command | ConvertTo-Json -Compress))
        $reply = $reader.ReadLine() | ConvertFrom-Json
        if ($reply.error) { throw $reply.error }
        return $reply.data
    } finally { $pipe.Dispose() }
}
Send-Editor @{action='seek';project=$Project;timeMs=0} | Out-Null
while (!(Test-Path -LiteralPath $StartFile)) { Start-Sleep -Milliseconds 100 }
$start = [DateTimeOffset]::Parse((Get-Content -LiteralPath $StartFile -Raw), [Globalization.CultureInfo]::InvariantCulture)
$samples = [Collections.Generic.List[object]]::new()
$proc = Get-Process -Id $ProcessId
$proc.Refresh()
$samples.Add([pscustomobject]@{utc=[DateTimeOffset]::UtcNow.ToString('O');rssBytes=$proc.WorkingSet64;phase='before'})
while ([DateTimeOffset]::UtcNow -lt $start) { Start-Sleep -Milliseconds 10 }
try {
    Send-Editor @{action='playback';project=$Project;playing=$true} | Out-Null
    $playSent = [DateTimeOffset]::UtcNow.ToString('O')
    while ([DateTimeOffset]::UtcNow -lt $start.AddSeconds($DurationSeconds)) {
        $proc.Refresh()
        $samples.Add([pscustomobject]@{utc=[DateTimeOffset]::UtcNow.ToString('O');rssBytes=$proc.WorkingSet64;phase='playing'})
        Start-Sleep -Milliseconds 1000
    }
} finally {
    Send-Editor @{action='playback';project=$Project;playing=$false} | Out-Null
}
$proc.Refresh()
$samples.Add([pscustomobject]@{utc=[DateTimeOffset]::UtcNow.ToString('O');rssBytes=$proc.WorkingSet64;phase='paused'})
$samples | Export-Csv -NoTypeInformation -Path (Join-Path $OutputDirectory 'desktop-rss.csv')
Send-Editor @{action='state'} | ConvertTo-Json -Depth 30 | Set-Content -Encoding utf8 -Path (Join-Path $OutputDirectory 'desktop-state.json')
"Scheduled $($start.ToString('O')); play command completed $playSent; samples $($samples.Count)."
