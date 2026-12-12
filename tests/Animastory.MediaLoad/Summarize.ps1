param([Parameter(Mandatory = $true)][string]$Path)

$ErrorActionPreference = 'Stop'
$runs = [System.Collections.Generic.List[object]]::new()
$run = $null
$previous = $null
$lineNumber = 0

$stream = [System.IO.FileStream]::new((Resolve-Path -LiteralPath $Path).Path, [System.IO.FileMode]::Open,
    [System.IO.FileAccess]::Read, ([System.IO.FileShare]::ReadWrite -bor [System.IO.FileShare]::Delete))
try {
    $reader = [System.IO.StreamReader]::new($stream)
    try { $contents = $reader.ReadToEnd() } finally { $reader.Dispose() }
} finally { $stream.Dispose() }
$lines = $contents -split "`n"
# A live writer can still be writing the final line. Keep malformed complete lines as errors.
if (!$contents.EndsWith("`n")) { $lines = @($lines | Select-Object -SkipLast 1) }
foreach ($line in $lines) {
    $lineNumber++
    if ([string]::IsNullOrWhiteSpace($line)) { continue }
    try { $sample = $line | ConvertFrom-Json }
    catch { throw "Invalid JSON at line ${lineNumber}: $_" }
    if ($null -eq $sample.utc -or $null -eq $sample.positionMs -or
        $null -eq $sample.elapsedSeconds -or $sample.elapsedSeconds -le 0 -or
        $null -eq $sample.topVideoRenderedFrames) {
        throw "Missing or invalid required profile fields at line $lineNumber"
    }
    # Windows PowerShell may convert JSON dates to local DateTime and lose the offset
    # when cast back to text. Parse the original ISO value instead.
    if ($line -notmatch '"utc"\s*:\s*"([^"\\]+)"') { throw "Invalid UTC timestamp at line $lineNumber" }
    $utc = [DateTimeOffset]::Parse($Matches[1], [System.Globalization.CultureInfo]::InvariantCulture)
    $split = $null -eq $run
    if ($null -ne $previous) {
        $wallSeconds = ($utc - $previous.utc).TotalSeconds
        $positionDelta = [double]$sample.positionMs - $previous.position
        $jump = $positionDelta -lt -100
        if ($sample.runId -and $previous.runId) {
            $split = $sample.runId -ne $previous.runId -or $jump
        } else {
            $split = $wallSeconds -lt 0 -or ($wallSeconds - [double]$sample.elapsedSeconds) -gt 1.0 -or $jump
        }
    }
    if ($split) {
        $run = [ordered]@{
            startUtc = $utc.AddSeconds(-[double]$sample.elapsedSeconds).ToUniversalTime().ToString('o'); endUtc = $null
            startPositionMs = [long]$sample.positionMs; endPositionMs = 0L
            samples = 0; elapsedSeconds = 0.0; topVideoRenderedFrames = 0L
            topVideoWeightedFps = 0.0; frameGapsOver250Ms = 0L
            worstFrameGapIncludingFirstAndTrailingMs = 0.0
            maxFirstFrameDelayMs = 0.0; maxTrailingFrameGapMs = 0.0
            uiTickGapsOver250Ms = 0L; maxUiTickGapMs = 0.0
            maxActiveVideoPlayers = 0; maxActiveAudioPlayers = 0
            audioAdvancingPlayerIntervals = 0L; maxAdvancingAudioPlayers = 0
            activeAudioIntervalsWithoutProgress = 0; playbackErrors = 0L
            maxOpenMs = 0.0; maxClearMs = 0.0; maxManagedBytes = 0L; maxWorkingSetBytes = $null
        }
        $runs.Add($run)
    }
    $run.endUtc = $utc.ToUniversalTime().ToString('o')
    $run.endPositionMs = [long]$sample.positionMs
    $run.samples++
    $run.elapsedSeconds += [double]$sample.elapsedSeconds
    $run.topVideoRenderedFrames += [long]$sample.topVideoRenderedFrames
    $run.topVideoWeightedFps = $run.topVideoRenderedFrames / $run.elapsedSeconds
    $run.frameGapsOver250Ms += [long]$sample.frameGapsOver250Ms
    $run.maxFirstFrameDelayMs = [Math]::Max($run.maxFirstFrameDelayMs, [double]$sample.firstFrameDelayMs)
    $run.maxTrailingFrameGapMs = [Math]::Max($run.maxTrailingFrameGapMs, [double]$sample.trailingFrameGapMs)
    $run.worstFrameGapIncludingFirstAndTrailingMs = [Math]::Max($run.worstFrameGapIncludingFirstAndTrailingMs, [Math]::Max([double]$sample.frameGapMaxMs, [Math]::Max([double]$sample.firstFrameDelayMs, [double]$sample.trailingFrameGapMs)))
    $run.uiTickGapsOver250Ms += [long]$sample.uiTickGapsOver250Ms
    $run.maxUiTickGapMs = [Math]::Max($run.maxUiTickGapMs, [double]$sample.uiTickGapMaxMs)
    $run.maxActiveVideoPlayers = [Math]::Max($run.maxActiveVideoPlayers, [int]$sample.activeVideoPlayers)
    $run.maxActiveAudioPlayers = [Math]::Max($run.maxActiveAudioPlayers, [int]$sample.activeAudioPlayers)
    $run.audioAdvancingPlayerIntervals += [long]$sample.advancingAudioPlayers
    $run.maxAdvancingAudioPlayers = [Math]::Max($run.maxAdvancingAudioPlayers, [int]$sample.advancingAudioPlayers)
    if ($sample.activeAudioPlayers -gt 0 -and $sample.advancingAudioPlayers -eq 0) { $run.activeAudioIntervalsWithoutProgress++ }
    $run.playbackErrors += [long]$sample.playbackErrors
    $run.maxOpenMs = [Math]::Max($run.maxOpenMs, [double]$sample.openMaxMs)
    $run.maxClearMs = [Math]::Max($run.maxClearMs, [double]$sample.clearMaxMs)
    $run.maxManagedBytes = [Math]::Max($run.maxManagedBytes, [long]$sample.managedBytes)
    if ($null -ne $sample.workingSetBytes) {
        if ($null -eq $run.maxWorkingSetBytes) { $run.maxWorkingSetBytes = [long]$sample.workingSetBytes }
        else { $run.maxWorkingSetBytes = [Math]::Max($run.maxWorkingSetBytes, [long]$sample.workingSetBytes) }
    }
    $previous = @{ utc = $utc; position = [double]$sample.positionMs; runId = $sample.runId }
}

[ordered]@{
    grouping = 'Uses runId or backwards seeks; older samples use timestamp gaps and may not distinguish short pauses or forward seeks.'
    frameStallNote = 'Frame gap count excludes first/trailing gaps; worst includes both. A trailing gap can still be in progress.'
    audioNote = 'Advancing players are distinct transports observed advancing per interval; counts can include clip transitions.'
    runs = @($runs.ToArray())
} | ConvertTo-Json -Depth 5
