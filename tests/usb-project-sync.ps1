param([string]$Dotnet = 'dotnet')
$ErrorActionPreference = 'Stop'
if (!$env:ANIMASTORY_TOKEN -or $env:ANIMASTORY_URL -ne 'http://127.0.0.1:5089') {
    throw 'Set ANIMASTORY_TOKEN and forward the server to http://127.0.0.1:5089.'
}
$id = 'usb-project-' + [Guid]::NewGuid().ToString('N')
$fixture = Join-Path $env:TEMP $id
$null = New-Item -ItemType Directory -Path $fixture
$video = Join-Path $fixture 'video.mp4'
$audio = Join-Path $fixture 'audio.wav'
$remoteAudio = "/data/local/tmp/$id.wav"
$job = $null
try {
    ffmpeg -v error -f lavfi -i 'testsrc2=size=480x270:rate=30' -f lavfi -i 'sine=frequency=330:sample_rate=48000' `
        -t 6 -c:v libx264 -pix_fmt yuv420p -c:a aac -movflags +faststart $video
    if ($LASTEXITCODE) { throw 'Could not produce the video fixture.' }
    ffmpeg -v error -f lavfi -i 'sine=frequency=520:sample_rate=48000' -t 24 -c:a pcm_s16le $audio
    if ($LASTEXITCODE) { throw 'Could not produce the audio fixture.' }
    adb reverse tcp:5089 tcp:5089 | Out-Null
    if ($LASTEXITCODE) { throw 'Could not forward the test server to Android.' }
    adb push $audio $remoteAudio | Out-Null
    if ($LASTEXITCODE) { throw 'Could not send the Android audio fixture.' }
    adb shell run-as net.vertoker.animastory cp $remoteAudio files/usb-project-audio.wav
    if ($LASTEXITCODE) { throw 'Could not prepare the Android audio fixture.' }
    $env:ANIMASTORY_TOKEN | adb shell "run-as net.vertoker.animastory sh -c 'umask 077; cat > files/usb-smoke-token'"
    if ($LASTEXITCODE) { throw 'Could not configure the debug APK on Android.' }
    $job = Start-Job -ScriptBlock {
        param($id)
        adb shell am instrument -w -r -e project $id -e full 1 net.vertoker.animastory/.UsbSync
    } -ArgumentList $id
    & $Dotnet run --project (Join-Path $PSScriptRoot 'AnimaStory.Probe') -- usb-project $id $video
    $windowsResult = $LASTEXITCODE
    $finished = Wait-Job -Job $job -Timeout 45
    if (!$finished) { throw 'The Android project test timed out.' }
    $result = Receive-Job -Job $job
    $result
    if ($windowsResult -or !($result -match 'INSTRUMENTATION_CODE: -1')) { throw 'The two-device project test failed.' }
    "Verified complete project synchronization on Windows and Android ($id)"
} finally {
    if ($job) { Remove-Job -Job $job -Force }
    adb shell run-as net.vertoker.animastory rm -f files/usb-project-audio.wav files/usb-smoke-token | Out-Null
    adb shell rm -f $remoteAudio | Out-Null
    Remove-Item -LiteralPath $video, $audio -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $fixture -ErrorAction SilentlyContinue
}
