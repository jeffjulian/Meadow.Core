# Arduino VENTUNO Q USB camera capture sample

This Meadow sample captures a still JPEG image from a USB Video Class (UVC) camera attached to the Arduino VENTUNO Q Linux MPU. Capture is implemented inside Meadow via `LinuxUsbPhotoCamera : IPhotoCamera` using the Linux V4L2 streaming API (libc P/Invoke for `open`, `ioctl`, `mmap`, `poll`, and `close`). It does **not** shell out to GStreamer, FFmpeg, `v4l2-ctl`, or any other auxiliary capture tool, and it does **not** use the MCU companion sketch, Arduino Bridge, or any GPIO/SPI/I2C fallback. No `Meadow.Contracts` changes are required; the existing `IPhotoCamera` contract (`Task<byte[]> CapturePhoto()`) is reused unchanged.

## What the sample does

- Logs the device model, OS, platform, and Arduino Bridge state. The Bridge is not used for camera capture, so a `Bridge state: Unavailable` result does not block capture.
- Opens the configured V4L2 capture device (default `/dev/video0`) and verifies it is a video-capture device with streaming I/O.
- Enumerates V4L2 capture formats and selects `MJPG` or `JPEG`. Formats such as `YUYV` are rejected with an explicit `NotSupportedException` rather than silently converted.
- Negotiates the requested width and height, requests 4 memory-mapped buffers, starts streaming, polls up to 10 seconds for a frame, and dequeues the first non-empty frame.
- Extracts the JPEG payload from the MJPEG frame (validating the SOI/EOI markers and trimming any trailing driver padding after EOI) and writes the uncompressed camera JPEG bytes to the output path.
- Logs the negotiated width/height, pixel format, and JPEG byte count, then exits. On failure it logs the exception type and message and sets exit code `1`.

## Configuration

| Environment variable | Default | Description |
| --- | --- | --- |
| `MEADOW_CAMERA_DEVICE` | `/dev/video0` | Linux V4L2 capture device path inside the process/container. |
| `MEADOW_CAMERA_OUTPUT` | `/tmp/ventunoq-camera.jpg` | Output JPEG path. Parent directories are created if needed. |
| `MEADOW_CAMERA_WIDTH` | `1280` | Requested capture width in pixels (positive integer; invalid values fall back to the default with a warning). |
| `MEADOW_CAMERA_HEIGHT` | `720` | Requested capture height in pixels (positive integer; invalid values fall back to the default with a warning). |

The driver may negotiate a different resolution than requested if the camera does not support it; the sample logs the negotiated values.

## Build

```powershell
dotnet build Source/implementations/linux/samples/ArduinoVentunoQUsbCamera/ArduinoVentunoQUsbCamera.csproj -warnaserror
```

## Deploy from a host with the deploy script

[`deploy-ventunoq-usb-camera.ps1`](deploy-ventunoq-usb-camera.ps1) publishes the sample locally, stages it on the board, runs it in a root container with access to the camera device node, then copies the captured JPEG back to the host and validates its JPEG SOI marker. It requires `ssh` and `scp` on the host and uses only generic single-quote-safe parameters:

```powershell
./deploy-ventunoq-usb-camera.ps1 `
  -Device <board-host-or-ip> -User <board-user> `
  -RemoteRoot <staging-dir> `
  -ContainerImage <runtime-image-with-dotnet-8> `
  -CameraDevice /dev/video0 `
  -Width 1280 -Height 720 `
  -LocalOutputFile ventunoq-camera.jpg
```

Optional parameters:

| Parameter | Default | Description |
| --- | --- | --- |
| `-IdentityFile` | (none) | SSH identity file used with `-i`. |
| `-ContainerDotnet` | `dotnet` | `dotnet` executable or absolute path inside the runtime container (used as `--entrypoint`). |
| `-Dotnet` | `dotnet` | Host `dotnet` executable used to publish the sample. |
| `-CameraDevice` | `/dev/video0` | V4L2 capture node on the board; passed with `--device <node>:<node>:rwm`. |
| `-Width` / `-Height` | `1280` / `720` | Requested dimensions (`1..8192`). |
| `-LocalOutputFile` | `ventunoq-camera.jpg` | Local path for the retrieved JPEG. |
| `-CleanRemote` | (switch) | Remove the remote staging directory after a successful capture. |

The container runs with `--user 0:0` and mounts only the camera device node (`--device`), the device tree at `/run/meadow/device-tree` (ro), the router socket (for board identity/Bridge status), the staged app at `/app` (ro), and the output directory. It uses environment variables only for configuration and **never** uses `--privileged` or host `.NET`/`ip`/ARM64 library mounts. The run has a 60-second timeout.

## Run manually on the board

Publish the sample locally, copy the publish output to `/path/to/publish` on the board, then run it in a .NET 8 runtime container with the capture device node passed explicitly:

```bash
docker run --rm --user 0:0 \
  --device /dev/video0:/dev/video0:rwm \
  -v /sys/firmware/devicetree/base:/run/meadow/device-tree:ro \
  -v /var/run/arduino-router.sock:/var/run/arduino-router.sock \
  -v /path/to/publish:/app:ro \
  -v /path/to/output:/output \
  -e DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1 \
  -e MEADOW_DEVICETREE_PATH=/run/meadow/device-tree \
  -e MEADOW_CAMERA_DEVICE=/dev/video0 \
  -e MEADOW_CAMERA_OUTPUT=/output/capture.jpg \
  -e MEADOW_CAMERA_WIDTH=1280 \
  -e MEADOW_CAMERA_HEIGHT=720 \
  --entrypoint dotnet \
  <container-image> /app/ArduinoVentunoQUsbCamera.dll
```

Then copy the JPEG out of `/path/to/output/capture.jpg`.

## Camera device selection notes

- Use the UVC **capture** node, normally `/dev/video0`. The attached camera also exposes a UVC metadata node (`/dev/video1`); opening it fails the sample's capture-capability check with an explicit `NotSupportedException`.
- Do not use `/dev/video32` or `/dev/video33` for camera capture on this board: those are Qualcomm Iris VPU mem2mem codec nodes (`msm_vidc_v4l2`, `qcom,qcs8300-iris`), not camera sensors.
- `/dev/v4l/by-id/` and `/dev/v4l/by-path/` symlinks on the host point at the capture node. Inside a container those symlinks are only present if the mounted paths include them; the script therefore accepts an explicit `-CameraDevice` node path. To pin a specific camera by its by-id path, pass that path to `-CameraDevice` and ensure the corresponding symlink and target node are visible in the container.
- The sample requests an MJPEG/JPEG format; it does not convert raw YUYV frames or save PNG/BMP output.

## Error behavior

| Condition | Exception / message |
| --- | --- |
| Device path empty/whitespace | `ArgumentException` (constructor) |
| Width/height not positive | `ArgumentOutOfRangeException` (constructor) |
| Device node missing | `FileNotFoundException` naming the path and suggesting `--device /dev/video0:/dev/video0:rwm` |
| Permission denied / operation not permitted | `UnauthorizedAccessException` suggesting `video` group or device-node access |
| Device busy | `IOException` reporting `EBUSY` |
| Device is not a capture/streaming device (for example metadata node) | `NotSupportedException` with V4L2 capabilities |
| No MJPEG/JPEG format exposed | `NotSupportedException` listing supported fourcc formats |
| Negotiated format is not MJPEG/JPEG | `NotSupportedException` naming the negotiated fourcc |
| Ioctl/mmap/poll/dequeue failure | `IOException` with operation, errno, and description |
| No frame within 10 seconds | `TimeoutException` |
| Frame does not contain JPEG SOI/EOI markers | `InvalidDataException` |

## Live verification status

- **Unit tests (2026-12-30):** `LinuxUsbPhotoCameraTests` adds 21 tests covering constructor defaults/validation and `ExtractJpegPayload` (exact JPEG passthrough, trailing-padding trimming, first-EOI selection, null/too-small/missing-SOI/missing-EOI rejection). The full Linux unit suite reports **487 passed / 0 failed / 0 skipped**, and `Meadow.Linux` plus this sample build with `-warnaserror` (0 warnings / 0 errors).
- **Hardware capture (2026-12-30):** with a USB UVC camera attached to the board (`uvcvideo` bound; capture node `/dev/video0`, metadata node `/dev/video1`), the published sample ran in a root .NET 8 runtime container with `--device /dev/video0:/dev/video0:rwm` (no `--privileged`). It logged `Capturing still image from '/dev/video0' at 1280x720...`, `Captured 1280x720 MJPG frame (49949 bytes JPEG)`, and `Saved capture to /output/capture.jpg`, exiting with code `0`. The JPEG was pulled to the host, decoded as a valid `1280x720 Jpeg` image, and visually checked: it shows a real dim indoor scene with a bright window with blinds in the background and dark foreground objects. Exposure/camera controls were not tuned, so the image is dark.
- **Explicit error paths (2026-12-30):** running the same container without the device mapping and with `MEADOW_CAMERA_DEVICE=/dev/video99` failed with `FileNotFoundException` and exit code `1`; passing the metadata node (`--device /dev/video1:/dev/video1:rwm`, `MEADOW_CAMERA_DEVICE=/dev/video1`) failed with `NotSupportedException: The V4L2 device is not a video capture device (capabilities 0x04A00000)` and exit code `1`.
- The deploy script's PowerShell parsing was verified with the PowerShell parser; the same root-container invocation shape (camera device node + device tree + router socket + staged app + output directory, no `--privileged`) was exercised directly on the board for the captures above.

## Limitations and open checks

- Only V4L2 `MJPG`/`JPEG` capture is implemented. Raw `YUYV` output (also exposed by the camera at 640x480 and 320x240) is rejected with an explicit `NotSupportedException`; JPEG conversion/encoding is not performed.
- Camera control ioctls (exposure, brightness, gain, white balance, focus) are not implemented, so images use the camera/driver defaults.
- Capture is a single still frame per invocation with a 10-second timeout; video streaming/recording and multiple-frame sequences are not implemented.
- `MEADOW_CAMERA_DEVICE` is an explicit device path (for example `/dev/video0`); the sample does not auto-discover `/dev/v4l/by-id` symlinks.
- App Lab camera device passthrough has not been verified; the verified path is the direct root container with `--device /dev/video0:/dev/video0:rwm` and a .NET 8 runtime image. For App Lab, the Python base image lacks .NET and the local-brick sidecar pattern would need a device mapping added to the brick compose file.

## Requirements

- Arduino VENTUNO Q (Linux MPU) with a USB UVC camera bound to `uvcvideo`.
- A .NET 8 runtime image available on the board; the host and stock App Lab Python image do not provide .NET.
- Access to the V4L2 capture node in the container (`--device <node>:<node>:rwm`) and the mounted device tree at `/run/meadow/device-tree` with `MEADOW_DEVICETREE_PATH` (needed by Meadow's board detection; the router socket is mounted so the sample can log Bridge status).
