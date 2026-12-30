[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$Device,
    [string]$User = '',
    [string]$IdentityFile = '',
    [Parameter(Mandatory = $true)]
    [string]$RemoteRoot,
    [Parameter(Mandatory = $true)]
    [string]$ContainerImage,
    [string]$ContainerDotnet = 'dotnet',
    [ValidateSet('photo', 'video')]
    [string]$Mode = 'photo',
    [string]$CameraDevice = '/dev/video0',
    [ValidateRange(1, 8192)]
    [int]$Width = 1280,
    [ValidateRange(1, 8192)]
    [int]$Height = 720,
    [ValidateRange(1, 3600)]
    [int]$DurationSeconds = 3,
    [ValidateRange(1, 240)]
    [int]$FramesPerSecond = 30,
    [string]$LocalOutputFile = '',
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

if ([string]::IsNullOrWhiteSpace($CameraDevice) -or -not $CameraDevice.StartsWith('/dev/')) {
    throw 'CameraDevice must be an absolute /dev/ path to the V4L2 capture node (for example /dev/video0).'
}

$Mode = $Mode.ToLowerInvariant()
if ([string]::IsNullOrWhiteSpace($LocalOutputFile)) {
    $LocalOutputFile = if ($Mode -eq 'video') { 'ventunoq-camera.avi' } else { 'ventunoq-camera.jpg' }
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
Assert-SingleQuoteSafe -Name 'CameraDevice' -Value $CameraDevice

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
$sampleProject = Join-Path $sampleDir 'ArduinoVentunoQUsbCamera.csproj'

if (-not (Test-Path -LiteralPath $sampleProject -PathType Leaf)) {
    throw "Sample project not found: $sampleProject"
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
$appRemoteDir = "$remoteRootPath/usb-camera"
$remoteOutputDir = "$remoteRootPath/usb-camera-output"
$remoteOutputFileName = if ($Mode -eq 'video') { 'capture.avi' } else { 'capture.jpg' }
$remoteOutputFile = "$remoteOutputDir/$remoteOutputFileName"
$remoteRunLog = "$remoteRootPath/usb-camera-run.log"
$runTimeoutSeconds = if ($Mode -eq 'video') { $DurationSeconds + 60 } else { 60 }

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

$publishDir = Join-Path ([System.IO.Path]::GetTempPath()) 'meadow-ventunoq-usb-camera-publish'
$modeDescription = if ($Mode -eq 'video') {
    "video, ${DurationSeconds}s @ ${FramesPerSecond} fps"
} else {
    'still photo'
}
Write-Step "Publishing USB camera sample locally" "Configuration: Release; mode: $modeDescription; resolution request: ${Width}x${Height}; output: $publishDir"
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

Write-Step "Preparing remote staging directory on ${Device}:$remoteRootPath" 'Removing the previous staged app, output directory, and run log.'
$prepareScript = @'
set -euo pipefail
mkdir -p '{{REMOTE_ROOT}}'
rm -rf '{{APP_REMOTE}}' '{{REMOTE_OUTPUT_DIR}}'
rm -f '{{REMOTE_LOG}}'
mkdir -p '{{REMOTE_OUTPUT_DIR}}'
'@
$prepareScript = $prepareScript.
    Replace('{{REMOTE_ROOT}}', $remoteRootPath).
    Replace('{{APP_REMOTE}}', $appRemoteDir).
    Replace('{{REMOTE_OUTPUT_DIR}}', $remoteOutputDir).
    Replace('{{REMOTE_LOG}}', $remoteRunLog)
Invoke-RemoteBash $prepareScript
Write-Host '    Remote staging directory is ready.'

$publishFiles = @(Get-ChildItem -LiteralPath $publishDir -Recurse -File)
$publishSizeMb = [Math]::Round((($publishFiles | Measure-Object -Property Length -Sum).Sum) / 1MB, 1)
Write-Step "Staging published sample to ${Device}:$appRemoteDir" "Copying $($publishFiles.Count) files ($publishSizeMb MB) with scp, including deps.json, runtime assets, and app.config.yaml. The transfer may appear silent for up to a minute."
Copy-ToRemote -LocalPath $publishDir -RemotePath $appRemoteDir
Write-Host '    Published sample staged.'

Write-Step "Running USB camera capture on $Device" "Mode: $modeDescription. Container output is captured to ${Device}:$remoteRunLog. The container runs as root and receives only the camera device node, device tree, router socket, staged app (read-only), and output directory."
$runScript = @'
set +e
timeout --preserve-status {{TIMEOUT}} docker run --rm --user 0:0 \
  --device '{{CAMERA_DEVICE}}':'{{CAMERA_DEVICE}}':rwm \
  -v /sys/firmware/devicetree/base:/run/meadow/device-tree:ro \
  -v /var/run/arduino-router.sock:/var/run/arduino-router.sock \
  -v '{{APP_REMOTE}}':/app:ro \
  -v '{{REMOTE_OUTPUT_DIR}}':/output \
  -e DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1 \
  -e MEADOW_DEVICETREE_PATH=/run/meadow/device-tree \
  -e MEADOW_CAMERA_MODE='{{MODE}}' \
  -e MEADOW_CAMERA_DEVICE='{{CAMERA_DEVICE}}' \
  -e MEADOW_CAMERA_OUTPUT=/output/{{OUTPUT_FILE_NAME}} \
  -e MEADOW_CAMERA_WIDTH={{WIDTH}} \
  -e MEADOW_CAMERA_HEIGHT={{HEIGHT}} \
  -e MEADOW_CAMERA_FPS={{FPS}} \
  -e MEADOW_CAMERA_DURATION_SECONDS={{DURATION}} \
  --entrypoint '{{CONTAINER_DOTNET}}' \
  '{{IMAGE}}' /app/ArduinoVentunoQUsbCamera.dll > '{{REMOTE_LOG}}' 2>&1
rc=$?
cat '{{REMOTE_LOG}}'
if [ "$rc" -eq 0 ]; then
  test -s '{{REMOTE_OUTPUT_FILE}}' || rc=2
fi
echo "USB_CAMERA_EXIT=$rc"
exit $rc
'@
$invariantCulture = [System.Globalization.CultureInfo]::InvariantCulture
$runScript = $runScript.
    Replace('{{CAMERA_DEVICE}}', $CameraDevice).
    Replace('{{APP_REMOTE}}', $appRemoteDir).
    Replace('{{REMOTE_OUTPUT_DIR}}', $remoteOutputDir).
    Replace('{{REMOTE_OUTPUT_FILE}}', $remoteOutputFile).
    Replace('{{OUTPUT_FILE_NAME}}', $remoteOutputFileName).
    Replace('{{MODE}}', $Mode).
    Replace('{{WIDTH}}', $Width.ToString($invariantCulture)).
    Replace('{{HEIGHT}}', $Height.ToString($invariantCulture)).
    Replace('{{FPS}}', $FramesPerSecond.ToString($invariantCulture)).
    Replace('{{DURATION}}', $DurationSeconds.ToString($invariantCulture)).
    Replace('{{TIMEOUT}}', $runTimeoutSeconds.ToString($invariantCulture)).
    Replace('{{CONTAINER_DOTNET}}', $ContainerDotnet).
    Replace('{{IMAGE}}', $ContainerImage).
    Replace('{{REMOTE_LOG}}', $remoteRunLog)

& ssh @sshArgs $sshTarget $runScript
$runExitCode = $LASTEXITCODE
if ($runExitCode -ne 0) {
    throw "USB camera capture failed with exit code $runExitCode. Remote log: ${Device}:$remoteRunLog"
}
Write-Host '    Capture completed with exit code 0.'

$localOutputPath = if ([System.IO.Path]::IsPathRooted($LocalOutputFile)) {
    [System.IO.Path]::GetFullPath($LocalOutputFile)
} else {
    [System.IO.Path]::GetFullPath((Join-Path (Get-Location) $LocalOutputFile))
}
$localOutputDirectory = [System.IO.Path]::GetDirectoryName($localOutputPath)
if (-not [string]::IsNullOrEmpty($localOutputDirectory)) {
    [System.IO.Directory]::CreateDirectory($localOutputDirectory) | Out-Null
}

$outputKind = if ($Mode -eq 'video') { 'video' } else { 'image' }
Write-Step "Copying captured $outputKind to $localOutputPath" "Copying ${Device}:$remoteOutputFile to the local machine with scp."
& scp @sshArgs "${sshTarget}:$remoteOutputFile" $localOutputPath
if ($LASTEXITCODE -ne 0) {
    throw "Failed to copy captured $outputKind from $Device to $localOutputPath."
}

$outputBytes = [System.IO.File]::ReadAllBytes($localOutputPath)
if ($Mode -eq 'video') {
    if ($outputBytes.Length -lt 12 -or
        [System.Text.Encoding]::ASCII.GetString($outputBytes, 0, 4) -ne 'RIFF' -or
        [System.Text.Encoding]::ASCII.GetString($outputBytes, 8, 4) -ne 'AVI ') {
        throw "Captured file is not a Motion JPEG AVI video: $localOutputPath"
    }
} elseif ($outputBytes.Length -lt 4 -or $outputBytes[0] -ne 0xFF -or $outputBytes[1] -ne 0xD8) {
    throw "Captured file is not a JPEG image: $localOutputPath"
}
Write-Host "    Captured $outputKind saved: $localOutputPath ($($outputBytes.Length) bytes)"

if ($CleanRemote) {
    Write-Step "Removing remote staging directory ${Device}:$remoteRootPath" 'Cleaning up staged files after a successful capture.'
    Invoke-RemoteBash "rm -rf '$remoteRootPath'"
    Write-Host '    Remote staging directory removed.'
}

$elapsed = (Get-Date) - $scriptStart
Write-Host ''
Write-Host ("USB camera capture succeeded in {0:N1} seconds. {1}: {2}. Remote log: {3}:{4}" -f $elapsed.TotalSeconds, (Get-Culture).TextInfo.ToTitleCase($outputKind), $localOutputPath, $Device, $remoteRunLog) -ForegroundColor Green
