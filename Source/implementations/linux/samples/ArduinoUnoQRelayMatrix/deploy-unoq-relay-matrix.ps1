[CmdletBinding()]
param(
    [string]$Device = 'UNOQ02',
    [string]$User = 'arduino',
    [string]$IdentityFile = "$env:USERPROFILE\.ssh\unoq02_ed25519",
    [ValidateRange(1, 127)]
    [int]$RelayAddress = 17,
    [ValidateRange(0.0, 3600.0)]
    [double]$HoldSeconds = 5,
    [switch]$SkipSketchDeploy,
    [ValidateRange(0, 120)]
    [int]$PostFlashDelaySeconds = 6,
    [string]$RemoteRoot = '/home/arduino/meadow_deploy',
    [string]$ContainerImage = 'ghcr.io/arduino/app-bricks/python-apps-base:0.14.1',
    [string]$OpenOcd = '/opt/openocd/bin/openocd',
    [string]$OpenOcdDir = '/opt/openocd',
    [string]$OpenOcdConfig = 'openocd_gpiod.cfg',
    [string]$Dotnet = 'dotnet',
    [switch]$CleanRemote
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$scriptStart = Get-Date
$script:stepNumber = 0

function Write-Step {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Message,
        [string]$Detail = ''
    )

    $script:stepNumber++
    $timestamp = Get-Date -Format 'HH:mm:ss'
    Write-Host ''
    Write-Host ("[{0}] Step {1}: {2}" -f $timestamp, $script:stepNumber, $Message) -ForegroundColor Cyan
    if ($Detail) {
        Write-Host "    $Detail"
    }
}

$sampleDir = $PSScriptRoot
$sampleProject = Join-Path $sampleDir 'ArduinoUnoQRelayMatrix.csproj'
$linuxRoot = (Resolve-Path (Join-Path $sampleDir '..\..')).Path
$sketchDir = Join-Path $linuxRoot 'companion\ArduinoUnoQMeadowBridge'

if (-not (Test-Path -LiteralPath $sampleProject -PathType Leaf)) {
    throw "Sample project not found: $sampleProject"
}

if (-not $SkipSketchDeploy -and -not (Test-Path -LiteralPath (Join-Path $sketchDir 'ArduinoUnoQMeadowBridge.ino') -PathType Leaf)) {
    throw "Companion sketch not found under: $sketchDir"
}

if (-not (Test-Path -LiteralPath $IdentityFile -PathType Leaf)) {
    throw "SSH identity file not found: $IdentityFile"
}

foreach ($command in @('ssh', 'scp', $Dotnet)) {
    if (-not (Get-Command $command -ErrorAction SilentlyContinue)) {
        throw "Required host command not found on PATH: $command"
    }
}

$sshArgs = @(
    '-i', $IdentityFile,
    '-o', 'IdentitiesOnly=yes',
    '-o', 'BatchMode=yes',
    '-o', 'ConnectTimeout=10'
)

$remoteRootPath = $RemoteRoot.TrimEnd('/')
$appRemoteDir = "$remoteRootPath/relay-matrix"
$sketchRemoteDir = "$remoteRootPath/ArduinoUnoQMeadowBridge"
$sketchBuildDir = "$remoteRootPath/sketch-build"
$remoteRunLog = "$remoteRootPath/relay-matrix-run.log"

function Invoke-RemoteBash {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Command
    )

    & ssh @sshArgs "$User@$Device" $Command
    $exitCode = $LASTEXITCODE
    if ($exitCode -ne 0) {
        throw "Remote command failed on $Device with exit code $exitCode."
    }
}

function Copy-ToRemote {
    param(
        [Parameter(Mandatory = $true)]
        [string]$LocalPath,
        [Parameter(Mandatory = $true)]
        [string]$RemotePath
    )

    & scp @sshArgs -r $LocalPath "${User}@${Device}:$RemotePath"
    if ($LASTEXITCODE -ne 0) {
        throw "Failed to copy '$LocalPath' to '$RemotePath' on $Device."
    }
}

$publishDir = Join-Path ([System.IO.Path]::GetTempPath()) 'meadow-unoq-relay-matrix-publish'
Write-Step "Publishing relay matrix sample locally" "Configuration: Release; relay address: 0x$($RelayAddress.ToString('X2')); hold per channel: $HoldSeconds s; output: $publishDir"
if (Test-Path -LiteralPath $publishDir) {
    Write-Host "    Removing previous publish directory: $publishDir"
    Remove-Item -LiteralPath $publishDir -Recurse -Force
}

Write-Host '    Running dotnet publish (output streams below)...'
& $Dotnet publish $sampleProject -c Release -o $publishDir --nologo
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE."
}
Write-Host "    Publish completed: $publishDir"

$deploySketch = -not $SkipSketchDeploy
$prepareDetail = if ($deploySketch) {
    'Removing the previous staged app, run log, companion sketch source, and sketch build directory.'
} else {
    'Removing the previous staged app and run log (sketch deploy is skipped).'
}
Write-Step "Preparing remote staging directory on ${Device}:$remoteRootPath" $prepareDetail
$prepareScript = @'
set -euo pipefail
mkdir -p '{{REMOTE_ROOT}}'
rm -rf '{{APP_REMOTE}}'
rm -f '{{REMOTE_LOG}}'
if [ '{{DEPLOY_SKETCH}}' = '1' ]; then
  rm -rf '{{SKETCH_REMOTE}}' '{{SKETCH_BUILD}}'
fi
'@
$prepareScript = $prepareScript.
    Replace('{{REMOTE_ROOT}}', $remoteRootPath).
    Replace('{{APP_REMOTE}}', $appRemoteDir).
    Replace('{{REMOTE_LOG}}', $remoteRunLog).
    Replace('{{DEPLOY_SKETCH}}', $(if ($deploySketch) { '1' } else { '0' })).
    Replace('{{SKETCH_REMOTE}}', $sketchRemoteDir).
    Replace('{{SKETCH_BUILD}}', $sketchBuildDir)
Invoke-RemoteBash $prepareScript
Write-Host '    Remote staging directory is ready.'

$publishFiles = @(Get-ChildItem -LiteralPath $publishDir -Recurse -File)
$publishSizeMb = [Math]::Round((($publishFiles | Measure-Object -Property Length -Sum).Sum) / 1MB, 1)
Write-Step "Staging published sample to ${Device}:$appRemoteDir" "Copying $($publishFiles.Count) files ($publishSizeMb MB) with scp, including deps.json, runtime assets, app.config.yaml, Assets/, and the Grove relay driver. The transfer may appear silent for up to a minute."
Copy-ToRemote -LocalPath $publishDir -RemotePath $appRemoteDir
Write-Host '    Published sample staged.'

if ($deploySketch) {
    Write-Step "Staging companion sketch to ${Device}:$sketchRemoteDir" "Copying $sketchDir with scp."
    Copy-ToRemote -LocalPath $sketchDir -RemotePath $sketchRemoteDir
    Write-Host '    Companion sketch staged.'

    Write-Step "Compiling companion sketch on $Device with arduino-cli" "Profile: default; build path: $sketchBuildDir. Compilation can take a few minutes; wait for the next step message after the compiler output."
    $compileScript = @'
set -euo pipefail
mkdir -p '{{SKETCH_BUILD}}'
arduino-cli compile --profile default --build-path '{{SKETCH_BUILD}}' '{{SKETCH_REMOTE}}'
test -s '{{SKETCH_BUILD}}/ArduinoUnoQMeadowBridge.ino.elf-zsk.bin'
'@
    $compileScript = $compileScript.
        Replace('{{SKETCH_BUILD}}', $sketchBuildDir).
        Replace('{{SKETCH_REMOTE}}', $sketchRemoteDir)
    Invoke-RemoteBash $compileScript
    Write-Host '    Companion sketch compiled successfully.'

    Write-Step "Flashing companion sketch to the STM32 MCU on $Device via OpenOCD" "Verifies or writes the Zephyr loader and the sketch at 0x8100000 using flash_sketch.cfg, then resets and resumes the MCU. Wait for OpenOCD to print 'shutdown command invoked'."
    $flashScript = @'
set -euo pipefail

sketch_bin='{{SKETCH_BUILD}}/ArduinoUnoQMeadowBridge.ino.elf-zsk.bin'
test -s "$sketch_bin"

core_root="$(find "$HOME/.arduino15/packages/arduino/hardware/zephyr" -mindepth 1 -maxdepth 1 -type d | sort -V | tail -n 1)"
flash_cfg="$core_root/variants/arduino_uno_q_stm32u585xx/flash_sketch.cfg"
loader_elf="$core_root/firmwares/zephyr-arduino_uno_q_stm32u585xx.elf"

test -f "$flash_cfg"
test -s "$loader_elf"
test -x '{{OPENOCD}}'
test -f '{{OPENOCD_DIR}}/{{OPENOCD_CONFIG}}'
test -r /dev/gpiochip1
test -w /dev/gpiochip1

echo "Loader: $loader_elf"
echo "Flash config: $flash_cfg"
echo "Sketch: $sketch_bin"

'{{OPENOCD}}' -s '{{OPENOCD_DIR}}' \
  -f '{{OPENOCD_CONFIG}}' \
  -c "set filename0 $loader_elf" \
  -c "set filename1 $sketch_bin" \
  -f "$flash_cfg"
'@
    $flashScript = $flashScript.
        Replace('{{SKETCH_BUILD}}', $sketchBuildDir).
        Replace('{{OPENOCD}}', $OpenOcd).
        Replace('{{OPENOCD_DIR}}', $OpenOcdDir).
        Replace('{{OPENOCD_CONFIG}}', $OpenOcdConfig)
    Invoke-RemoteBash $flashScript
    Write-Host '    OpenOCD flash/reset completed.'

    if ($PostFlashDelaySeconds -gt 0) {
        Write-Step "Waiting for the MCU sketch and Arduino Router to become ready" "Waiting $PostFlashDelaySeconds seconds before running the sample."
        Start-Sleep -Seconds $PostFlashDelaySeconds
        Write-Host '    Post-flash wait complete.'
    }
    else {
        Write-Host '    Skipping post-flash delay (PostFlashDelaySeconds = 0).'
    }
}

$holdSecondsText = $HoldSeconds.ToString([System.Globalization.CultureInfo]::InvariantCulture)
$timeoutSeconds = [Math]::Max(60, [int][Math]::Ceiling($HoldSeconds * 4) + 60)
$relayAddressText = $RelayAddress.ToString([System.Globalization.CultureInfo]::InvariantCulture)

Write-Step "Running relay matrix sample on $Device" "Container output is captured to ${Device}:$remoteRunLog and printed when the container exits. Expected wait: up to $timeoutSeconds seconds (four channels at $HoldSeconds s plus startup and cleanup)."
$runScript = @'
set +e
timeout {{TIMEOUT_SECONDS}} docker run --rm --privileged --user 0:0 \
  -v /sys/firmware/devicetree/base:/sys/firmware/devicetree/base:ro \
  -v /var/run/arduino-router.sock:/var/run/arduino-router.sock \
  -v /usr/share/dotnet:/usr/share/dotnet:ro \
  -v /usr/bin/ip:/usr/bin/ip:ro \
  -v /usr/lib/aarch64-linux-gnu:/hostlib:ro \
  -v '{{APP_REMOTE}}':/app:ro \
  -e DOTNET_ROOT=/usr/share/dotnet \
  -e DOTNET_ROLL_FORWARD=Major \
  -e DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1 \
  -e LD_LIBRARY_PATH=/hostlib \
  -e MEADOW_RELAY_HOLD_SECONDS={{HOLD_SECONDS}} \
  -e MEADOW_RELAY_I2C_ADDRESS={{RELAY_ADDRESS}} \
  --entrypoint /usr/share/dotnet/dotnet \
  '{{IMAGE}}' /app/ArduinoUnoQRelayMatrix.dll > '{{REMOTE_LOG}}' 2>&1
rc=$?
cat '{{REMOTE_LOG}}'
echo "RELAY_MATRIX_EXIT=$rc"
exit $rc
'@
$runScript = $runScript.
    Replace('{{TIMEOUT_SECONDS}}', $timeoutSeconds.ToString([System.Globalization.CultureInfo]::InvariantCulture)).
    Replace('{{APP_REMOTE}}', $appRemoteDir).
    Replace('{{HOLD_SECONDS}}', $holdSecondsText).
    Replace('{{RELAY_ADDRESS}}', $relayAddressText).
    Replace('{{IMAGE}}', $ContainerImage).
    Replace('{{REMOTE_LOG}}', $remoteRunLog)

& ssh @sshArgs "$User@$Device" $runScript
$runExitCode = $LASTEXITCODE
if ($runExitCode -ne 0) {
    throw "Relay matrix test failed with exit code $runExitCode. Remote log: ${Device}:$remoteRunLog"
}
Write-Host '    Sample run completed with exit code 0.'

if ($CleanRemote) {
    Write-Step "Removing remote staging directory ${Device}:$remoteRootPath" 'Cleaning up staged files after a successful run.'
    Invoke-RemoteBash "rm -rf '$remoteRootPath'"
    Write-Host '    Remote staging directory removed.'
}

$elapsed = (Get-Date) - $scriptStart
Write-Host ''
Write-Host ("Relay matrix test succeeded in {0:N1} seconds. Remote log: {1}:{2}" -f $elapsed.TotalSeconds, $Device, $remoteRunLog) -ForegroundColor Green
