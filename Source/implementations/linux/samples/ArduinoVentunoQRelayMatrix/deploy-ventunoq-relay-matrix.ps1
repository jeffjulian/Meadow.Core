[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$Device,
    [string]$User = '',
    [string]$IdentityFile = '',
    [ValidateRange(1, 127)]
    [int]$RelayAddress = 17,
    [ValidateRange(0.0, 3600.0)]
    [double]$HoldSeconds = 5,
    [switch]$SkipSketchDeploy,
    [ValidateRange(0, 120)]
    [int]$PostFlashDelaySeconds = 6,
    [Parameter(Mandatory = $true)]
    [string]$RemoteRoot,
    [Parameter(Mandatory = $true)]
    [string]$ContainerImage,
    [string]$ContainerDotnet = 'dotnet',
    [string]$OpenOcd = '',
    [string]$OpenOcdDir = '',
    [string]$OpenOcdConfig = '',
    [string]$GpioChipPath = '',
    [string]$Dotnet = 'dotnet',
    [switch]$CleanRemote
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if ([string]::IsNullOrWhiteSpace($Device)) {
    throw 'Device must not be empty. Supply the SSH host name or IP address with -Device.'
}

if ([string]::IsNullOrWhiteSpace($RemoteRoot) -or -not $RemoteRoot.StartsWith('/') -or $RemoteRoot.TrimEnd('/') -eq '') {
    throw 'RemoteRoot must be a non-root absolute path on the board.'
}

if ([string]::IsNullOrWhiteSpace($ContainerImage)) {
    throw 'ContainerImage must not be empty. Supply a board runtime image that contains the .NET 8 runtime with -ContainerImage.'
}

if ([string]::IsNullOrWhiteSpace($ContainerDotnet)) {
    throw 'ContainerDotnet must not be empty. Supply the dotnet executable name or absolute path inside the runtime container.'
}

if (-not $SkipSketchDeploy) {
    $missingSketchParameters = @()
    if ([string]::IsNullOrWhiteSpace($OpenOcd)) { $missingSketchParameters += '-OpenOcd' }
    if ([string]::IsNullOrWhiteSpace($OpenOcdDir)) { $missingSketchParameters += '-OpenOcdDir' }
    if ([string]::IsNullOrWhiteSpace($OpenOcdConfig)) { $missingSketchParameters += '-OpenOcdConfig' }
    if ([string]::IsNullOrWhiteSpace($GpioChipPath)) { $missingSketchParameters += '-GpioChipPath' }

    if ($missingSketchParameters.Count -gt 0) {
        throw "Missing sketch deployment parameters: $($missingSketchParameters -join ', '). Supply them or use -SkipSketchDeploy."
    }
}

function Assert-SingleQuoteSafe {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Name,
        [Parameter(Mandatory = $true)]
        [string]$Value
    )

    if ($Value -match "['\r\n]") {
        throw "$Name contains a single quote or line break, which is not allowed in remote shell paths or names: $Value"
    }
}

Assert-SingleQuoteSafe -Name 'Device' -Value $Device
if (-not [string]::IsNullOrWhiteSpace($User)) {
    Assert-SingleQuoteSafe -Name 'User' -Value $User
}
Assert-SingleQuoteSafe -Name 'RemoteRoot' -Value $RemoteRoot
Assert-SingleQuoteSafe -Name 'ContainerImage' -Value $ContainerImage
Assert-SingleQuoteSafe -Name 'ContainerDotnet' -Value $ContainerDotnet
if (-not $SkipSketchDeploy) {
    Assert-SingleQuoteSafe -Name 'OpenOcd' -Value $OpenOcd
    Assert-SingleQuoteSafe -Name 'OpenOcdDir' -Value $OpenOcdDir
    Assert-SingleQuoteSafe -Name 'OpenOcdConfig' -Value $OpenOcdConfig
    Assert-SingleQuoteSafe -Name 'GpioChipPath' -Value $GpioChipPath
}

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
$sampleProject = Join-Path $sampleDir 'ArduinoVentunoQRelayMatrix.csproj'
$linuxRoot = (Resolve-Path (Join-Path $sampleDir '..\..')).Path
$sketchDir = Join-Path $linuxRoot 'companion\ArduinoVentunoQMeadowBridge'

if (-not (Test-Path -LiteralPath $sampleProject -PathType Leaf)) {
    throw "Sample project not found: $sampleProject"
}

if (-not $SkipSketchDeploy -and -not (Test-Path -LiteralPath (Join-Path $sketchDir 'ArduinoVentunoQMeadowBridge.ino') -PathType Leaf)) {
    throw "Companion sketch not found under: $sketchDir"
}

if (-not [string]::IsNullOrWhiteSpace($IdentityFile) -and -not (Test-Path -LiteralPath $IdentityFile -PathType Leaf)) {
    throw "SSH identity file not found: $IdentityFile"
}

foreach ($command in @('ssh', 'scp', $Dotnet)) {
    if (-not (Get-Command $command -ErrorAction SilentlyContinue)) {
        throw "Required host command not found on PATH: $command"
    }
}

$sshArgs = @(
    '-o', 'BatchMode=yes',
    '-o', 'ConnectTimeout=10'
)
if (-not [string]::IsNullOrWhiteSpace($IdentityFile)) {
    $sshArgs = @('-i', $IdentityFile, '-o', 'IdentitiesOnly=yes') + $sshArgs
}

$sshTarget = if ([string]::IsNullOrWhiteSpace($User)) { $Device } else { "$User@$Device" }

$remoteRootPath = $RemoteRoot.TrimEnd('/')
$appRemoteDir = "$remoteRootPath/relay-matrix"
$sketchRemoteDir = "$remoteRootPath/ArduinoVentunoQMeadowBridge"
$sketchBuildDir = "$remoteRootPath/sketch-build"
$remoteRunLog = "$remoteRootPath/relay-matrix-run.log"

function Invoke-RemoteBash {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Command
    )

    & ssh @sshArgs $sshTarget $Command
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

    & scp @sshArgs -r $LocalPath "${sshTarget}:$RemotePath"
    if ($LASTEXITCODE -ne 0) {
        throw "Failed to copy '$LocalPath' to '$RemotePath' on $Device."
    }
}

$publishDir = Join-Path ([System.IO.Path]::GetTempPath()) 'meadow-ventunoq-relay-matrix-publish'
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
test -s '{{SKETCH_BUILD}}/ArduinoVentunoQMeadowBridge.ino.elf-zsk.bin'
'@
    $compileScript = $compileScript.
        Replace('{{SKETCH_BUILD}}', $sketchBuildDir).
        Replace('{{SKETCH_REMOTE}}', $sketchRemoteDir)
    Invoke-RemoteBash $compileScript
    Write-Host '    Companion sketch compiled successfully.'

    Write-Step "Flashing companion sketch to the STM32 MCU on $Device via OpenOCD" "Verifies or writes the Zephyr loader and the sketch at 0x8100000 using flash_sketch.cfg, then resets and resumes the MCU. Wait for OpenOCD to print 'shutdown command invoked'."
    $flashScript = @'
set -euo pipefail

sketch_bin='{{SKETCH_BUILD}}/ArduinoVentunoQMeadowBridge.ino.elf-zsk.bin'
test -s "$sketch_bin"

core_root="$(find "$HOME/.arduino15/packages/arduino/hardware/zephyr" -mindepth 1 -maxdepth 1 -type d | sort -V | tail -n 1)"
flash_cfg="$core_root/variants/arduino_ventuno_q_stm32h5f5xx/flash_sketch.cfg"
loader_elf="$core_root/firmwares/zephyr-arduino_ventuno_q_stm32h5f5xx.elf"

test -f "$flash_cfg"
test -s "$loader_elf"
test -x '{{OPENOCD}}'
test -f '{{OPENOCD_DIR}}/{{OPENOCD_CONFIG}}'
test -r '{{GPIO_CHIP_PATH}}'
test -w '{{GPIO_CHIP_PATH}}'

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
        Replace('{{OPENOCD_CONFIG}}', $OpenOcdConfig).
        Replace('{{GPIO_CHIP_PATH}}', $GpioChipPath)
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
timeout {{TIMEOUT_SECONDS}} docker run --rm --user 0:0 \
  -v /sys/firmware/devicetree/base:/run/meadow/device-tree:ro \
  -v /var/run/arduino-router.sock:/var/run/arduino-router.sock \
  -v '{{APP_REMOTE}}':/app:ro \
  -e DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1 \
  -e MEADOW_DEVICETREE_PATH=/run/meadow/device-tree \
  -e MEADOW_RELAY_HOLD_SECONDS={{HOLD_SECONDS}} \
  -e MEADOW_RELAY_I2C_ADDRESS={{RELAY_ADDRESS}} \
  --entrypoint '{{CONTAINER_DOTNET}}' \
  '{{IMAGE}}' /app/ArduinoVentunoQRelayMatrix.dll > '{{REMOTE_LOG}}' 2>&1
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
    Replace('{{CONTAINER_DOTNET}}', $ContainerDotnet).
    Replace('{{IMAGE}}', $ContainerImage).
    Replace('{{REMOTE_LOG}}', $remoteRunLog)

& ssh @sshArgs $sshTarget $runScript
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
