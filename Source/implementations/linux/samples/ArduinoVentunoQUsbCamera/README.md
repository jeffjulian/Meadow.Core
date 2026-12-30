# Arduino VENTUNO Q USB camera capture sample

This Meadow sample captures a still JPEG image or records Motion JPEG AVI video from a USB Video Class (UVC) camera attached to the Arduino VENTUNO Q Linux MPU. Both paths are implemented inside Meadow using the Linux V4L2 streaming API (libc P/Invoke for `open`, `ioctl`, `mmap`, `poll`, `munmap`, and `close`):

- **Photo:** `LinuxUsbPhotoCamera : IPhotoCamera` reuses the sibling `Meadow.Contracts` `IPhotoCamera` contract (`Task<byte[]> CapturePhoto()`) unchanged.
- **Video:** `LinuxUsbVideoCamera` records MJPEG frames into a Motion JPEG AVI container through `MjpegAviWriter` and returns a `LinuxUsbVideoRecording` result. Frame rate is requested with `VIDIOC_S_PARM` when the driver supports it.

Neither path shells out to GStreamer, FFmpeg, `v4l2-ctl`, or any other auxiliary capture tool, and neither uses the MCU companion sketch, Arduino Bridge, or any GPIO/SPI/I2C fallback. No `Meadow.Contracts` changes are required.

## What the sample does

- Logs the device model, OS, platform, and Arduino Bridge state. The Bridge is not used for camera capture, so a `Bridge state: Unavailable` result does not block capture or recording.
- Opens the configured V4L2 capture device (default `/dev/video0`) and verifies it is a video-capture device with streaming I/O.
- Enumerates V4L2 capture formats and selects `MJPG` or `JPEG`. Formats such as `YUYV` are rejected with an explicit `NotSupportedException` rather than silently converted.
- Negotiates the requested width and height, requests 4 memory-mapped buffers, starts streaming, polls for frames with a 10-second frame timeout, and dequeues non-empty frames.
- **Photo mode:** writes the first captured MJPEG frame's JPEG payload after validating the SOI/EOI markers and trimming trailing driver padding.
- **Video mode:** requests the configured frame rate, records the number of frames corresponding to the requested duration at the negotiated frame rate, and writes each trimmed JPEG frame as a `00dc` chunk in a Motion JPEG AVI file with an `idx1` index.
- Logs negotiated media details and exits. On failure it logs the exception type and message and sets exit code `1`.

## Configuration

| Environment variable | Default | Description |
| --- | --- | --- |
| `MEADOW_CAMERA_MODE` | `photo` | `photo` to capture a still JPEG or `video` to record a Motion JPEG AVI. Unknown values log a warning and fall back to `photo`. |
| `MEADOW_CAMERA_DEVICE` | `/dev/video0` | Linux V4L2 capture device path inside the process/container. |
| `MEADOW_CAMERA_OUTPUT` | `/tmp/ventunoq-camera.jpg` in photo mode; `/tmp/ventunoq-camera.avi` in video mode | Output JPEG or AVI path. Parent directories are created if needed. |
| `MEADOW_CAMERA_WIDTH` | `1280` | Requested capture width in pixels (positive integer; invalid values fall back to the default with a warning). |
| `MEADOW_CAMERA_HEIGHT` | `720` | Requested capture height in pixels (positive integer; invalid values fall back to the default with a warning). |
| `MEADOW_CAMERA_FPS` | `30` | Video-mode requested frame rate (positive integer; invalid values fall back to the default with a warning). |
| `MEADOW_CAMERA_DURATION_SECONDS` | `3` | Video-mode requested duration in seconds (positive integer; invalid values fall back to the default with a warning). |

The driver may negotiate a different resolution than requested if the camera does not support it; the sample logs the negotiated values. In video mode, the AVI container uses the negotiated frame rate and a frame count derived from the requested duration, so playback length is based on the stored frames and frame rate rather than wall-clock startup time.

## Build

```powershell
dotnet build Source/implementations/linux/samples/ArduinoVentunoQUsbCamera/ArduinoVentunoQUsbCamera.csproj -warnaserror
```

## Deploy from a host with the deploy script

[`deploy-ventunoq-usb-camera.ps1`](deploy-ventunoq-usb-camera.ps1) publishes the sample locally, stages it on the board, runs it in a root container with access to the camera device node, then copies the captured JPEG or AVI back to the host and validates its JPEG SOI marker or RIFF/AVI header. It requires `ssh` and `scp` on the host and uses generic single-quote-safe parameters:

```powershell
# Still photo (default)
./deploy-ventunoq-usb-camera.ps1 `
  -Device <board-host-or-ip> -User <board-user> `
  -RemoteRoot <staging-dir> `
  -ContainerImage <runtime-image-with-dotnet-8> `
  -CameraDevice /dev/video0 `
  -Width 1280 -Height 720 `
  -LocalOutputFile ventunoq-camera.jpg

# Video recording
./deploy-ventunoq-usb-camera.ps1 `
  -Device <board-host-or-ip> -User <board-user> `
  -RemoteRoot <staging-dir> `
  -ContainerImage <runtime-image-with-dotnet-8> `
  -Mode video -DurationSeconds 3 -FramesPerSecond 30 `
  -CameraDevice /dev/video0 `
  -Width 1280 -Height 720 `
  -LocalOutputFile ventunoq-camera.avi
```

Parameters:

| Parameter | Default | Description |
| --- | --- | --- |
| `-Device` | (required) | SSH host name or IP address of the board. |
| `-RemoteRoot` | (required) | Non-root absolute staging directory on the board. |
| `-ContainerImage` | (required) | Board runtime image containing the .NET 8 runtime. |
| `-User` | (none) | Optional SSH user name. |
| `-IdentityFile` | (none) | SSH identity file used with `-i`. |
| `-ContainerDotnet` | `dotnet` | `dotnet` executable or absolute path inside the runtime container (used as `--entrypoint`). |
| `-Mode` | `photo` | `photo` or `video`. |
| `-CameraDevice` | `/dev/video0` | V4L2 capture node on the board; passed with `--device <node>:<node>:rwm`. |
| `-Width` / `-Height` | `1280` / `720` | Requested dimensions (`1..8192`). |
| `-DurationSeconds` | `3` | Video-mode duration (`1..3600`). |
| `-FramesPerSecond` | `30` | Video-mode frame rate (`1..240`). |
| `-LocalOutputFile` | `ventunoq-camera.jpg` for photo; `ventunoq-camera.avi` for video | Local path for the retrieved file. |
| `-Dotnet` | `dotnet` | Host `dotnet` executable used to publish the sample. |
| `-CleanRemote` | (switch) | Remove the remote staging directory after a successful run. |

The container runs with `--user 0:0` and mounts only the camera device node (`--device`), the device tree at `/run/meadow/device-tree` (ro), the router socket (for board identity/Bridge status), the staged app at `/app` (ro), and the output directory. It uses environment variables only for configuration and **never** uses `--privileged` or host `.NET`/`ip`/ARM64 library mounts. The run timeout is 60 seconds for photo mode and `DurationSeconds + 60` seconds for video mode.

## Run manually on the board

Publish the sample locally, copy the publish output to `/path/to/publish` on the board, then run it in a .NET 8 runtime container with the capture device node passed explicitly.

Still photo:

```bash
docker run --rm --user 0:0 \
  --device /dev/video0:/dev/video0:rwm \
  -v /sys/firmware/devicetree/base:/run/meadow/device-tree:ro \
  -v /var/run/arduino-router.sock:/var/run/arduino-router.sock \
  -v /path/to/publish:/app:ro \
  -v /path/to/output:/output \
  -e DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1 \
  -e MEADOW_DEVICETREE_PATH=/run/meadow/device-tree \
  -e MEADOW_CAMERA_MODE=photo \
  -e MEADOW_CAMERA_DEVICE=/dev/video0 \
  -e MEADOW_CAMERA_OUTPUT=/output/capture.jpg \
  -e MEADOW_CAMERA_WIDTH=1280 \
  -e MEADOW_CAMERA_HEIGHT=720 \
  --entrypoint dotnet \
  <container-image> /app/ArduinoVentunoQUsbCamera.dll
```

Motion JPEG AVI video:

```bash
docker run --rm --user 0:0 \
  --device /dev/video0:/dev/video0:rwm \
  -v /sys/firmware/devicetree/base:/run/meadow/device-tree:ro \
  -v /var/run/arduino-router.sock:/var/run/arduino-router.sock \
  -v /path/to/publish:/app:ro \
  -v /path/to/output:/output \
  -e DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1 \
  -e MEADOW_DEVICETREE_PATH=/run/meadow/device-tree \
  -e MEADOW_CAMERA_MODE=video \
  -e MEADOW_CAMERA_DEVICE=/dev/video0 \
  -e MEADOW_CAMERA_OUTPUT=/output/capture.avi \
  -e MEADOW_CAMERA_WIDTH=1280 \
  -e MEADOW_CAMERA_HEIGHT=720 \
  -e MEADOW_CAMERA_FPS=30 \
  -e MEADOW_CAMERA_DURATION_SECONDS=3 \
  --entrypoint dotnet \
  <container-image> /app/ArduinoVentunoQUsbCamera.dll
```

Then copy the JPEG or AVI out of `/path/to/output/`.

## Video format details

- The AVI container is a standard RIFF AVI with one `vids` stream using handler `MJPG`, a 24-bit `BITMAPINFOHEADER` with `MJPG` compression, `00dc` frame chunks, and an `idx1` keyframe index. Each chunk stores the camera's original JPEG payload without re-encoding.
- The frame rate is stored as a rational `dwRate`/`dwScale` pair derived from the V4L2 `timeperframe` negotiation. If `VIDIOC_S_PARM` is unsupported by the driver (`EINVAL`/`ENOTTY`), the requested frame rate is used as container metadata and the sample logs that negotiated rate.
- `LinuxUsbVideoRecording` reports `OutputPath`, `Width`, `Height`, `PixelFormat`, `FrameCount`, `FramesPerSecond`, `Duration` (playback duration from frame count and frame rate), and `Bytes`.
- Cancellation finalizes the partial AVI before propagating `OperationCanceledException`; exceptions during capture also finalize whatever frames were written before the error is rethrown.

## Camera device selection notes

- Use the UVC **capture** node, normally `/dev/video0`. The attached camera also exposes a UVC metadata node (`/dev/video1`); opening it fails the capture-capability check with an explicit `NotSupportedException`.
- Do not use `/dev/video32` or `/dev/video33` for camera capture on this board: those are Qualcomm Iris VPU mem2mem codec nodes (`msm_vidc_v4l2`, `qcom,qcs8300-iris`), not camera sensors.
- `/dev/v4l/by-id/` and `/dev/v4l/by-path/` symlinks on the host point at the capture node. Inside a container those symlinks are only present if the mounted paths include them; the script therefore accepts an explicit `-CameraDevice` node path. To pin a specific camera by its by-id path, pass that path to `-CameraDevice` and ensure the corresponding symlink and target node are visible in the container.
- The sample requests an MJPEG/JPEG format; it does not convert raw YUYV frames or save PNG/BMP output.

## Error behavior

| Condition | Exception / message |
| --- | --- |
| Device path empty/whitespace | `ArgumentException` (constructor) |
| Width/height/frame-rate not positive | `ArgumentOutOfRangeException` (constructor) |
| Video output path empty | `ArgumentException` (`RecordVideoAsync`) |
| Video duration not positive | `ArgumentOutOfRangeException` (`RecordVideoAsync`) |
| Device node missing | `FileNotFoundException` naming the path and suggesting `--device /dev/video0:/dev/video0:rwm` |
| Permission denied / operation not permitted | `UnauthorizedAccessException` suggesting `video` group or device-node access |
| Device busy | `IOException` reporting `EBUSY` |
| Device is not a capture/streaming device (for example metadata node) | `NotSupportedException` with V4L2 capabilities |
| No MJPEG/JPEG format exposed | `NotSupportedException` listing supported fourcc formats |
| Negotiated format is not MJPEG/JPEG | `NotSupportedException` naming the negotiated fourcc |
| Ioctl/mmap/poll/dequeue failure | `IOException` with operation, errno, and description |
| No frame within 10 seconds | `TimeoutException` |
| Frame does not contain JPEG SOI/EOI markers | `InvalidDataException` |
| Invalid AVI dimensions/frame-rate/stream | `ArgumentException` / `ArgumentOutOfRangeException` (`MjpegAviWriter`) |
| Cancellation | `OperationCanceledException`; partial AVI is finalized first |
| AVI exceeds 4 GB RIFF limit | `IOException` |

## Live verification status

- **Unit tests (2026-12-30):** `LinuxUsbPhotoCameraTests` (21 tests) covers constructor defaults/validation and `ExtractJpegPayload`; `LinuxUsbVideoCameraTests` (37 tests) covers video constructor/argument validation, cancellation-before-hardware, rational frame-count/playback-duration math, Motion JPEG AVI header/frame/index/padding layout, partial-recording finalization on dispose, and invalid writer inputs. The full Linux unit suite reports **524 passed / 0 failed / 0 skipped**, and `Meadow.Linux` plus this sample build with `-warnaserror` (0 warnings / 0 errors).
- **Hardware photo capture (2026-12-30):** with a USB UVC camera attached to the board (`uvcvideo` bound; capture node `/dev/video0`, metadata node `/dev/video1`), the published sample ran in a root .NET 8 runtime container with `--device /dev/video0:/dev/video0:rwm` (no `--privileged`). It logged `Captured 1280x720 MJPG frame` and `Saved capture to /output/capture.jpg`, exiting with code `0`. Captures were decoded as valid 1280x720 JPEG images and visually checked as a real indoor scene with a bright window and foreground objects; exposure/camera controls were not tuned.
- **Hardware video recording (2026-12-30):** the same root-container setup recorded 3 seconds at 1280x720 / 30 fps: the sample logged `Recorded 90 frames at 1280x720 MJPG (30 fps, 3s playback, 10825888 bytes AVI)` and exited `0`. The retrieved AVI was verified with `ffprobe` as `avi`, `mjpeg`/`MJPG`, 1280x720, `r_frame_rate=30/1`, `nb_frames=90`, `duration=3.000000`; `ffmpeg -v error -i <file> -f null -` decoded all frames with no errors, and an extracted frame decoded as a 1280x720 JPEG. A second 1-second / 15 fps recording logged `Recorded 15 frames at 1280x720 MJPG (15 fps, 1s playback, 1652798 bytes AVI)`, exited `0`, and was verified by `ffprobe` as 15 frames at `15/1` with `duration=1.000000` and by a clean `ffmpeg` decode. A 1-second recording requested at 24 fps negotiated 25 fps through `VIDIOC_S_PARM`, logged `Recorded 25 frames at 1280x720 MJPG (25 fps, 1s playback, 2960134 bytes AVI)`, exited `0`, and was verified by `ffprobe` as 25 frames at `25/1` with `duration=1.000000` and by a clean `ffmpeg` decode, confirming that the requested frame rate is negotiated rather than merely copied into the container.
- **Cancellation and partial AVI (2026-12-30):** a temporary harness using the public `LinuxUsbVideoCamera` API requested 5 seconds at 30 fps with a 2-second `CancellationToken`. It propagated `OperationCanceledException` as expected and left a finalized 5,485,528-byte partial AVI; `ffprobe` reported 1280x720 `MJPG`, `r_frame_rate=30/1`, `nb_frames=46`, `duration=1.533333`, and `ffmpeg` decoded all frames with no errors. The harness was not added to the repository.
- **Post-refactor photo regression (2026-12-30):** after extracting the shared V4L2 stream session and adding video support, photo mode still logged a 1280x720 MJPG frame (`121331 bytes JPEG`) and exited `0`.
- **Explicit error paths (2026-12-30):** running in video mode without a device mapping and with `MEADOW_CAMERA_DEVICE=/dev/video99` failed with `FileNotFoundException` and exit code `1`; passing the metadata node (`--device /dev/video1:/dev/video1:rwm`, `MEADOW_CAMERA_DEVICE=/dev/video1`) failed with `NotSupportedException: The V4L2 device is not a video capture device (capabilities 0x04A00000)` and exit code `1`. The same missing/metadata-node checks were also verified in photo mode.
- The deploy script's PowerShell parsing was verified with the PowerShell parser; the same root-container invocation shape (camera device node + device tree + router socket + staged app + output directory, no `--privileged`) was exercised directly on the board for the captures and recordings above.

## Limitations and open checks

- Only V4L2 `MJPG`/`JPEG` capture is implemented. Raw `YUYV` output (also exposed by the camera at 640x480 and 320x240) is rejected with an explicit `NotSupportedException`; JPEG conversion/encoding is not performed.
- Video is recorded as Motion JPEG AVI with no audio, transcoding, or container alternatives (for example MP4); each run records one clip for the requested duration.
- The requested-rate fallback used when a driver rejects `VIDIOC_S_PARM` with `EINVAL`/`ENOTTY` is implemented but was not live-exercised because this camera's driver accepts `VIDIOC_S_PARM`.
- Camera control ioctls (exposure, brightness, gain, white balance, focus) are not implemented, so images and video use the camera/driver defaults.
- `MEADOW_CAMERA_DEVICE` is an explicit device path (for example `/dev/video0`); the sample does not auto-discover `/dev/v4l/by-id` symlinks.
- App Lab camera device passthrough has not been verified; the verified path is the direct root container with `--device /dev/video0:/dev/video0:rwm` and a .NET 8 runtime image. For App Lab, the Python base image lacks .NET and the local-brick sidecar pattern would need a device mapping added to the brick compose file.

## Requirements

- Arduino VENTUNO Q (Linux MPU) with a USB UVC camera bound to `uvcvideo`.
- A .NET 8 runtime image available on the board; the host and stock App Lab Python image do not provide .NET.
- Access to the V4L2 capture node in the container (`--device <node>:<node>:rwm`) and the mounted device tree at `/run/meadow/device-tree` with `MEADOW_DEVICETREE_PATH` (needed by Meadow's board detection; the router socket is mounted so the sample can log Bridge status).
