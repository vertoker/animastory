param(
    [string]$Cli = (Join-Path $PSScriptRoot '../src/Animastory.Cli/bin/Release/net10.0/win-x64/publish/Animastory.Cli.exe')
)
$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($env:ANIMASTORY_TOKEN)) { throw 'Set ANIMASTORY_TOKEN in the environment.' }
if ($env:ANIMASTORY_URL -ne 'http://127.0.0.1:5089') { throw 'Forward the server to 127.0.0.1:5089 and set ANIMASTORY_URL.' }
$project = 'usb-sync-' + [Guid]::NewGuid().ToString('N')
'# USB sync: Network target' | & $Cli append $project | Out-Null
if ($LASTEXITCODE) { throw 'Could not create the test project.' }

adb reverse tcp:5089 tcp:5089 | Out-Null
if ($LASTEXITCODE) { throw 'Could not forward the USB device port.' }
$env:ANIMASTORY_TOKEN | adb shell "run-as net.vertoker.animastory sh -c 'umask 077; cat > files/usb-smoke-token'"
if ($LASTEXITCODE) { throw 'Could not configure the debug APK on the device.' }

$phone = Start-Job -ScriptBlock {
    param($id)
    adb shell am instrument -w -r -e project $id net.vertoker.animastory/.UsbSync
} -ArgumentList $project

try {
    $end = [DateTimeOffset]::UtcNow.AddSeconds(35)
    do {
        $state = & $Cli show $project | ConvertFrom-Json
        if ($LASTEXITCODE) { throw 'Windows could not read the shared project.' }
        if ($state.script.Contains('Android_USB')) { break }
        if ($phone.State -in @('Completed', 'Failed', 'Stopped')) {
            Receive-Job -Job $phone
            throw 'Android stopped before submitting its edit.'
        }
        Start-Sleep -Milliseconds 250
    } while ([DateTimeOffset]::UtcNow -lt $end)
    if (!$state.script.Contains('Android_USB')) { throw 'Android did not send its edit by the deadline.' }

    'Windows_CLI' | & $Cli append $project | Out-Null
    if ($LASTEXITCODE) { throw 'Windows could not write the shared project.' }
    $result = Receive-Job -Job $phone -Wait
    $result
    if (!($result -match 'INSTRUMENTATION_CODE: -1')) { throw 'Android did not acknowledge the Windows edit.' }

    $state = & $Cli show $project | ConvertFrom-Json
    if ($LASTEXITCODE -or !$state.script.Contains('Windows_CLI') -or !$state.script.Contains('Android_USB') -or
        $state.clips[0].quote -ne 'Network target' -or $state.clips[0].name -ne '岸.png') {
        throw 'Final shared state is incorrect.'
    }
    "Verified Windows CLI and physical USB Android device against the shared server ($project)"
} finally {
    if ($phone.State -eq 'Running') { Stop-Job -Job $phone }
    Remove-Job -Job $phone
    adb shell run-as net.vertoker.animastory rm -f files/usb-smoke-token | Out-Null
}
