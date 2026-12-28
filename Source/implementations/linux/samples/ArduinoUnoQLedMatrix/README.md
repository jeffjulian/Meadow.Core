# Arduino UNO Q LED matrix sample

This Meadow sample displays the Wilderness Labs logo on the Arduino UNO Q onboard 8 × 13 LED matrix. The matrix is owned by the STM32U585 MCU, so the sample drives it exclusively through the Arduino Bridge companion protocol (`meadow/unoq/v1`) over the Arduino Router Unix socket. It has **no local Linux fallback** (no gpiod, `/dev/spidev*`, or software emulation).

## Visual how-to guide

For a guided, browser-friendly walkthrough, open [`howto/index.html`](howto/index.html). The guide is split into five static pages:

- **Overview** — what the sample does and the three key ideas.
- **How it works** — MPU/MCU ownership, the router/socket/companion path, MessagePack-RPC, and matrix frame packing.
- **Deploy** — host-to-board deployment steps, script options, progress output, and verification.
- **Debug** — symptom-first troubleshooting for SSH, deploy artifacts, router access, companion sketch, matrix errors, and flashing.
- **Reference** — printable quick reference for paths, RPC methods, error codes, frame bytes, settings, and the container runtime recipe.

The pages are self-contained (local CSS/JavaScript and bundled IBM Plex fonts) with a Wilderness Labs-inspired color palette; no build step or network access is required. See [`howto/README.md`](howto/README.md) for details.

## What the sample does

1. Logs the device model, OS, platform, and Arduino Bridge status (state, initialization/availability flags, router socket path, protocol version, unavailable reason, and companion availability).
2. If the Bridge or companion is unavailable, logs an actionable error and exits with a non-zero exit code without issuing any matrix RPCs.
3. Loads and validates the packed logo frame from `Assets/wilderness-logo-13x8.packed.txt` at runtime:
   - parses whitespace-separated hexadecimal bytes;
   - requires exactly 13 bytes (104 bits);
   - verifies the frame has 45 lit pixels, matching `Assets/README.md`.
4. Calls `MatrixBeginAsync()`, sends the 13-byte frame with `MatrixFrameAsync(...)`, logs success, and holds the frame for the configured duration.
5. In `finally`, if the matrix was begun, calls `MatrixClearAsync()` and `MatrixEndAsync()`, guarding and reporting any cleanup failure.

## Requirements

- An Arduino UNO Q board running Linux on the MPU with the `arduino` user and .NET 8 available.
- The UNO Q companion sketch deployed and started so the `meadow/unoq/v1` protocol (including `meadow/unoq/v1/info`) is registered with `arduino-router`.
  - Source and full deployment/RPC documentation: [`../../companion/ArduinoUnoQMeadowBridge/README.md`](../../companion/ArduinoUnoQMeadowBridge/README.md)
- `arduino-router` running on the Linux MPU. The Meadow Bridge client connects to `/var/run/arduino-router.sock`.
- Router socket permissions: the socket is typically owned by `root:arduino-router` with mode `0660`. The `arduino` user must have approved access to the socket (for example via the appropriate group membership configured on the board). Do not bypass this with a world-writable socket; if the process cannot access the socket, the Bridge probe fails with `BridgeTransportException` and the sample reports it clearly.
- No matrix access is attempted until the companion sketch has registered `meadow/unoq/v1/info`, `matrix/begin`, `matrix/frame`, `matrix/clear`, and `matrix/end`. Do not use the Arduino Serial Monitor as an application data channel; `arduino-router` owns `/dev/ttyHS1`.

## Deploy and start the companion sketch

The companion sketch lives at:

```text
Source/implementations/linux/companion/ArduinoUnoQMeadowBridge/
```

Compile it against the UNO Q Zephyr core:

```bash
arduino-cli compile --fqbn arduino:zephyr:unoq \
  Source/implementations/linux/companion/ArduinoUnoQMeadowBridge
```

Deploy/upload/start the sketch through the Arduino App tooling or IDE (as described in the [companion sketch README](../../companion/ArduinoUnoQMeadowBridge/README.md)). The sketch must be running and its `setup()` must have completed successfully; if `Bridge.begin()` or a `Bridge.provide(...)` registration fails, the sketch halts and `meadow/unoq/v1/info` is not available. Start/restart the sketch after `arduino-router` is running.

## Build and run the .NET sample as `arduino`

Build from the repository root:

```bash
dotnet build Source/implementations/linux/samples/ArduinoUnoQLedMatrix/ArduinoUnoQLedMatrix.csproj
```

The build copies `app.config.yaml` and the `Assets/` folder (including `Assets/wilderness-logo-13x8.packed.txt`) next to the output assembly. On the UNO Q, run the built output as the `arduino` user (use the board's approved mechanism to switch/run as `arduino`):

```bash
dotnet Source/implementations/linux/samples/ArduinoUnoQLedMatrix/bin/Debug/net8.0/ArduinoUnoQLedMatrix.dll
```

Or run directly with the .NET SDK:

```bash
dotnet run --project Source/implementations/linux/samples/ArduinoUnoQLedMatrix/ArduinoUnoQLedMatrix.csproj
```

Run from the output/deployment directory (or use the full path to the DLL) so the `Assets/` folder is present next to the executable.

### Configuration

| Environment variable | Default | Description |
| --- | --- | --- |
| `MEADOW_MATRIX_HOLD_SECONDS` | `15` | How long to keep the frame displayed before clearing and ending the matrix. Any non-negative finite number of seconds is accepted; `0` holds no delay and clears immediately. Fractional values such as `0.5` are allowed. Invalid/negative values log a warning and fall back to the default. |
| `MEADOW_MATRIX_TEST_PATTERN` | unset | Set to `corner` or `orientation` to display the orientation test pattern instead of the logo. Any other non-empty value logs a warning and displays the logo. |

Examples:

```bash
sudo -u arduino env MEADOW_MATRIX_HOLD_SECONDS=0 dotnet ArduinoUnoQLedMatrix.dll
sudo -u arduino env MEADOW_MATRIX_HOLD_SECONDS=30 dotnet ArduinoUnoQLedMatrix.dll
sudo -u arduino env MEADOW_MATRIX_TEST_PATTERN=corner MEADOW_MATRIX_HOLD_SECONDS=10 dotnet ArduinoUnoQLedMatrix.dll
```

## Deploy, flash, and test from a Windows host

[`deploy-unoq-led-matrix.ps1`](deploy-unoq-led-matrix.ps1) publishes the sample locally, stages the complete publish output on the UNO Q, optionally compiles/flashes the companion sketch to the STM32 MCU, and runs the sample in the Arduino app container:

```powershell
# Full deployment: publish, compile/flash the companion sketch, and run the logo
.\Source\implementations\linux\samples\ArduinoUnoQLedMatrix\deploy-unoq-led-matrix.ps1 -Pattern logo -HoldSeconds 15

# App-only run when the companion sketch is already deployed
.\Source\implementations\linux\samples\ArduinoUnoQLedMatrix\deploy-unoq-led-matrix.ps1 -SkipSketchDeploy -Pattern corner -HoldSeconds 5
```

Defaults: device `UNOQ02`, SSH user `arduino`, identity file `$env:USERPROFILE\.ssh\unoq02_ed25519`, remote staging root `/home/arduino/meadow_deploy`, and image `ghcr.io/arduino/app-bricks/python-apps-base:0.14.1`. Use `-Device`, `-User`, `-IdentityFile`, `-RemoteRoot`, and `-ContainerImage` to override them. Other options:

- `-Pattern logo|corner|orientation` selects the logo or orientation test frame.
- `-HoldSeconds <0.0..3600.0>` sets the frame hold duration.
- `-SkipSketchDeploy` skips sketch staging/compilation/flashing and only publishes/runs the sample.
- `-PostFlashDelaySeconds <0..120>` waits after flashing for the MCU sketch and router (default `6`).
- `-CleanRemote` deletes the remote staging directory after a successful run.

What the script does:

1. Runs `dotnet publish -c Release` and copies the entire publish folder to `/home/arduino/meadow_deploy/led-matrix`. Deploying the whole folder, including `ArduinoUnoQLedMatrix.deps.json`, is required: `Meadow.Linux` references `System.Text.Json` 9.0.2 (`System.Text.Json.dll` assembly version `9.0.0.0`), and the .NET host will not probe the app directory for that assembly without the `.deps.json` entry. Copying `System.Text.Json.dll` by itself without the matching `.deps.json` produces `FileNotFoundException: Could not load file or assembly 'System.Text.Json, Version=9.0.0.0'`.
2. Unless `-SkipSketchDeploy` is set, copies the companion sketch to `/home/arduino/meadow_deploy/ArduinoUnoQMeadowBridge`, compiles it on the device with `arduino-cli compile --profile default --build-path /home/arduino/meadow_deploy/sketch-build`, and flashes the resulting `.ino.elf-zsk.bin` with the official `flash_sketch.cfg` via `/opt/openocd/bin/openocd` (loader at its configured address, sketch at `0x8100000`) and resumes the MCU. The script does **not** use `/opt/openocd/bin/arduino-flash.sh`, which hardcodes the wrong sketch offset (`0x80F0000`) and can leave the MCU halted on failure.
3. Runs the sample inside `docker run --privileged --user 0:0` with read-only bind mounts for `/sys/firmware/devicetree/base`, `/var/run/arduino-router.sock`, `/usr/share/dotnet`, `/usr/bin/ip`, the host ARM64 libraries, and the staged app. The root container is needed because the host `arduino` user is not in the `arduino-router` group and cannot open the router socket directly; no product code or socket permissions are changed.
4. Writes the sample output to `/home/arduino/meadow_deploy/led-matrix-run.log` on the device and exits non-zero if the sample fails.

Do not paste only some files from `bin/Release/net8.0` or `dotnet publish` into a deployment directory. Always copy the complete publish output so the runtime config, `.deps.json`, native assets, `Assets/`, and `app.config.yaml` stay together.

## Orientation, packing, and test pattern

- The logical matrix is **8 rows × 13 columns** (104 pixels). Row 0 is the top row and column 0 is the left column in the logical framebuffer. `Arduino_LED_Matrix` examples and the asset filename call the same 104-bit canvas `13x8` (13 columns across, 8 rows high); this is the same framebuffer, just named columns-first in that library's canvas terminology.
- The packed frame is **13 bytes = 104 bits**, row-major, LSB-first:
  - LED index `i = row * 13 + column`;
  - byte index `floor(i / 8)`;
  - bit within byte `i % 8`, LSB-first (`bit 0 = 0x01`).
- This matches the companion sketch's `matrix/frame` packing (`led(i) = ((frame[i / 8] >> (i % 8)) & 1) != 0`).
- The physical panel orientation has **not** been visually verified on hardware and may appear rotated 180°, mirrored, or affected by panel scan order (for example serpentine scanning) depending on how the board is mounted. The sample does **not** silently transform the logo frame. After checking the physical panel with the orientation test pattern, adjust the 8 × 13 grid/frame if your hardware mounting requires it.
- The Wilderness Labs logo frame in `Assets/wilderness-logo-13x8.packed.txt` is `40 00 0c 98 33 fb a6 bb 32 e6 c7 27 20` (45 lit pixels). The human-readable grid is in `Assets/wilderness-logo-13x8.txt`, with details in `Assets/README.md`.

### Orientation test pattern

Setting `MEADOW_MATRIX_TEST_PATTERN=corner` (or `orientation`) sends a known asymmetric pattern instead of the logo:

- lit pixels are `(row 0, col 0)`, `(row 0, col 1)`, `(row 0, col 2)`, and `(row 1, col 0)`;
- that is a short top-left "L": a 3-pixel arm along the top row and a 2-pixel arm down the left column, with the origin marker at `(0, 0)`;
- packed bytes (row-major, LSB-first): `07 20 00 00 00 00 00 00 00 00 00 00 00`.

Use this pattern to identify where row 0/column 0 and the row/column directions physically appear on the mounted panel.

## Hardware verification status

Verified on `UNOQ02` on 2026-12-28 after a device reboot, using the rebuilt Release sample and the running companion sketch:

- The companion persisted across the reboot: `meadow/unoq/v1/info` returned protocol version `meadow/unoq/v1`, Bridge state was `Available`, and the platform exposed 34 pins.
- The logo run (`MEADOW_MATRIX_HOLD_SECONDS=1`) exited with code `0` and logged `matrix/begin`, `matrix/frame` with the 13-byte logo (`40 00 0C 98 33 FB A6 BB 32 E6 C7 27 20`, 45 lit pixels), `matrix/clear`, and `matrix/end` all succeeding.
- The orientation-pattern run (`MEADOW_MATRIX_TEST_PATTERN=corner`, `MEADOW_MATRIX_HOLD_SECONDS=1`) exited with code `0` and logged `matrix/begin`, `matrix/frame` with the 13-byte top-left `L` pattern (`07 20 00 00 00 00 00 00 00 00 00 00 00`), `matrix/clear`, and `matrix/end` all succeeding.
- The companion/router hardware harness passed all 29 checks with 0 failures and exit code `0`, including matrix begin/frame/clear/end, local 12-byte rejection, sketch error `1002` for an invalid frame length, and sketch error `1006` for frame/clear before begin.

**Limitation:** the device has no usable camera or human visual observer for remote verification. The Bridge RPCs accept the frames and the sample completes cleanly, but the physical row/column orientation, observed brightness, and visual clear behavior of the mounted panel have **not** been visually confirmed. Use the orientation test pattern and the documented packing to verify/adjust orientation on a physically observed board.

## Frame and RPC limits

- `matrix/frame` requires **exactly 13 bytes**; any other length is rejected by the companion with application error `1002` (`Invalid parameter`). The sample validates the asset to exactly 13 bytes before sending.
- `matrix/frame` and `matrix/clear` require a preceding `matrix/begin`; otherwise the companion returns application error `1006` (`Matrix error`).
- The companion's RPC request buffer is **256 bytes** (`arduino-router`/RPClite path), and binary payloads are capped at 64 bytes per call. The 13-byte matrix frame fits comfortably inside both limits; the sample sends it in a single `matrix/frame` call.
- A missing or stopped companion sketch (unregistered method) surfaces as Arduino Router error code `2`, i.e. `BridgeRpcException.IsMethodNotAvailable == true`. A missing/unreachable router socket or permission failure surfaces as `BridgeTransportException`; an unresponsive call surfaces as `BridgeTimeoutException`; malformed responses surface as `BridgeProtocolException`.

## Expected log output

On a successful run with the logo (hold default 15 seconds):

```text
Model: Arduino Uno Q
OS: <os version>
Platform: EmbeddedLinux
Bridge state: Available
Bridge initialized: True
Bridge available: True
Bridge socket path: /var/run/arduino-router.sock
Bridge protocol version: meadow/unoq/v1
Bridge unavailable reason: <none>
Bridge companion: available
Loaded logo frame from Assets/wilderness-logo-13x8.packed.txt: 13 bytes, 45 lit pixels: 40 00 0C 98 33 FB A6 BB 32 E6 C7 27 20
Selected frame: Wilderness Labs logo (13 bytes): 40 00 0C 98 33 FB A6 BB 32 E6 C7 27 20
Hold duration: 15 seconds (configure with MEADOW_MATRIX_HOLD_SECONDS, default 15).
Calling meadow/unoq/v1/matrix/begin...
Calling meadow/unoq/v1/matrix/frame with 13 bytes...
LED matrix frame displayed successfully: Wilderness Labs logo.
Holding frame for 15 seconds...
Hold complete.
Calling meadow/unoq/v1/matrix/clear...
LED matrix cleared.
Calling meadow/unoq/v1/matrix/end...
LED matrix ended.
```

With `MEADOW_MATRIX_TEST_PATTERN=corner`, the selected/displayed frame line reports the orientation test pattern and `07 20 00 00 00 00 00 00 00 00 00 00 00`.

## Failure behavior

- **Companion sketch not deployed/started, or `meadow/unoq/v1/info` not registered:** the platform probe records `BridgeStatus` as `Unavailable` with a reason such as the companion protocol not being registered, and `BridgeCompanion` is `null`. The sample logs the Bridge status and an error explaining how to deploy/start the companion sketch and check router socket access, sets `Environment.ExitCode = 1`, and terminates via `MeadowOS.TerminateRun()` without attempting any matrix calls.
- **Router socket missing, unreachable, or not accessible to the process:** the probe reports a transport failure in `UnavailableReason`; the sample follows the same clear-error, no-fallback, non-zero-exit path.
- **Logo asset missing or invalid:** the sample logs `Failed to load or validate ...`, sets `Environment.ExitCode = 1`, and terminates without matrix calls.
- **Bridge error during a matrix call:** the sample logs the `BridgeException` subtype and message, sets `Environment.ExitCode = 1`, and still attempts cleanup. If `matrix/begin` succeeded, `matrix/clear` and `matrix/end` are each attempted in `finally`; cleanup exceptions are caught and logged individually (and also set exit code `1`). If `matrix/begin` itself failed, no cleanup RPC is attempted.
- There is no local fallback path on any failure.
