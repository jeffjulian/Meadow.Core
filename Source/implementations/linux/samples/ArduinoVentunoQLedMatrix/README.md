# Arduino VENTUNO Q LED matrix sample

This Meadow sample displays the Wilderness Labs logo on the Arduino VENTUNO Q onboard 8 × 13 LED matrix. The matrix is owned by the STM32H5F5 MCU, so the sample drives it exclusively through the Arduino Bridge companion protocol (`meadow/ventunoq/v1`) over the Arduino Router Unix socket. It has **no local Linux fallback** (no gpiod, `/dev/spidev*`, or software emulation).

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

## Hardware verification status

As of 2026-12-28, the full deployment flow was verified end-to-end on an Arduino VENTUNO Q: publishing the sample, compiling the companion sketch with `--profile default`, flashing it with `flash_sketch.cfg` through OpenOCD, probing `meadow/ventunoq/v1/info` over `/var/run/arduino-router.sock`, and running the matrix `begin`/`frame`/`clear`/`end` RPCs for both the logo and corner/orientation frames, exiting with `LED_MATRIX_EXIT=0`. The RPC/completion path is therefore verified on hardware. Live diagnostics also completed (`Diagnostics complete.`), and a parity harness exercised all 16 companion methods plus live router/application error paths. The only harness failures were relay I2C calls on Qwiic bus `1` at `0x11` (`i2c/read`/`write`/`exchange` returned `1005`); the relay sample also failed relay initialization with `1005` and a bus scan found zero ACK addresses. A 2026-12-30 live visual sweep showed a uniform blue all-on panel, a visible 3-bit grayscale-ramp gradient, and an unlit panel after clear/end; exact panel orientation direction and per-level intensity linearity still require visual confirmation. Successful I2C device transfer/relay cycling, SPI loopback/electrical checks, ADC/PWM electrical calibration, timeout/disconnect live paths, and App Lab/IDE-managed deployment remain hardware-open.

## Requirements

- An Arduino VENTUNO Q board running Linux on the MPU, an account that can run the sample/deployment tooling, and a container image on the board that provides a .NET 8 runtime (or a .NET runtime wherever you run the sample manually). Host and stock App Lab `.NET` availability is unresolved on VENTUNO Q; the deployment script uses `-ContainerImage` and `-ContainerDotnet`. A runtime-only .NET 8 container image has been verified end-to-end for this sample.
- The VENTUNO Q companion sketch deployed and started so the `meadow/ventunoq/v1` protocol (including `meadow/ventunoq/v1/info`) is registered with `arduino-router`.
  - Source and full deployment/RPC documentation: [`../../companion/ArduinoVentunoQMeadowBridge/README.md`](../../companion/ArduinoVentunoQMeadowBridge/README.md)
- `arduino-router` running on the Linux MPU. The Meadow Bridge client connects to `/var/run/arduino-router.sock`.
- Router socket permissions: the socket is typically owned by `root:arduino-router` with mode `0660`. The account running the sample must have approved access to the socket (for example via the appropriate group membership configured on the board). Do not bypass this with a world-writable socket; if the process cannot access the socket, the Bridge probe fails with `BridgeTransportException` and the sample reports it clearly.
- No matrix access is attempted until the companion sketch has registered `meadow/ventunoq/v1/info`, `matrix/begin`, `matrix/frame`, `matrix/clear`, and `matrix/end`. Do not use the Arduino Serial Monitor as an application data channel; `arduino-router` owns `/dev/ttySTM0`.

## Deploy and start the companion sketch

The companion sketch lives at:

```text
Source/implementations/linux/companion/ArduinoVentunoQMeadowBridge/
```

Compile it against the VENTUNO Q Zephyr core:

```bash
arduino-cli compile --fqbn arduino:zephyr:ventunoq \
  Source/implementations/linux/companion/ArduinoVentunoQMeadowBridge
```

Deploy/upload/start the sketch through the Arduino App tooling or IDE (as described in the [companion sketch README](../../companion/ArduinoVentunoQMeadowBridge/README.md)). The sketch must be running and its `setup()` must have completed successfully; if `Bridge.begin()` or a `Bridge.provide(...)` registration fails, the sketch halts and `meadow/ventunoq/v1/info` is not available. Start/restart the sketch after `arduino-router` is running.

## Build and run the .NET sample

Build from the repository root:

```bash
dotnet build Source/implementations/linux/samples/ArduinoVentunoQLedMatrix/ArduinoVentunoQLedMatrix.csproj
```

The build copies `app.config.yaml` and the `Assets/` folder (including `Assets/wilderness-logo-13x8.packed.txt`) next to the output assembly. On the VENTUNO Q, run the built output with the account you use for board deployment (use the board's approved mechanism to switch/run as that account):

```bash
dotnet Source/implementations/linux/samples/ArduinoVentunoQLedMatrix/bin/Debug/net8.0/ArduinoVentunoQLedMatrix.dll
```

Or run directly with the .NET SDK:

```bash
dotnet run --project Source/implementations/linux/samples/ArduinoVentunoQLedMatrix/ArduinoVentunoQLedMatrix.csproj
```

Run from the output/deployment directory (or use the full path to the DLL) so the `Assets/` folder is present next to the executable.

### Configuration

| Environment variable | Default | Description |
| --- | --- | --- |
| `MEADOW_MATRIX_HOLD_SECONDS` | `15` | How long to keep the frame displayed before clearing and ending the matrix. Any non-negative finite number of seconds is accepted; `0` holds no delay and clears immediately. Fractional values such as `0.5` are allowed. Invalid/negative values log a warning and fall back to the default. |
| `MEADOW_MATRIX_TEST_PATTERN` | unset | Set to `corner` or `orientation` to display the orientation test pattern instead of the logo. Any other non-empty value logs a warning and displays the logo. |

Examples (replace `<board-user>` if using `sudo`):

```bash
sudo -u <board-user> env MEADOW_MATRIX_HOLD_SECONDS=0 dotnet ArduinoVentunoQLedMatrix.dll
sudo -u <board-user> env MEADOW_MATRIX_HOLD_SECONDS=30 dotnet ArduinoVentunoQLedMatrix.dll
sudo -u <board-user> env MEADOW_MATRIX_TEST_PATTERN=corner MEADOW_MATRIX_HOLD_SECONDS=10 dotnet ArduinoVentunoQLedMatrix.dll
```

## Deploy, flash, and test from a Windows host

[`deploy-ventunoq-led-matrix.ps1`](deploy-ventunoq-led-matrix.ps1) publishes the sample locally, stages the complete publish output on the VENTUNO Q, optionally compiles/flashes the companion sketch to the STM32 MCU, and runs the sample in the Arduino app container:

```powershell
# Full deployment: publish, compile/flash the companion sketch, and run the logo
.\Source\implementations\linux\samples\ArduinoVentunoQLedMatrix\deploy-ventunoq-led-matrix.ps1 `
  -Device <device> `
  -RemoteRoot <remote-root> `
  -ContainerImage <container-image> `
  -OpenOcd <openocd> `
  -OpenOcdDir <openocd-dir> `
  -OpenOcdConfig <openocd-config> `
  -GpioChipPath <gpio-chip-path> `
  -Pattern logo -HoldSeconds 15

# App-only run when the companion sketch is already deployed
.\Source\implementations\linux\samples\ArduinoVentunoQLedMatrix\deploy-ventunoq-led-matrix.ps1 `
  -Device <device> `
  -RemoteRoot <remote-root> `
  -ContainerImage <container-image> `
  -SkipSketchDeploy -Pattern corner -HoldSeconds 5
```

Required parameters: `-Device`, `-RemoteRoot` (a non-root absolute path on the board), and `-ContainerImage` (a container image already available on the board that provides the .NET 8 runtime). `-OpenOcd`, `-OpenOcdDir`, `-OpenOcdConfig`, and `-GpioChipPath` are also required unless `-SkipSketchDeploy` is set; supply the paths discovered on your board's installation. `-User` and `-IdentityFile` are optional; when omitted, SSH uses the default target user and key configuration. Optional defaults are pattern `logo`, hold `15` seconds, post-flash delay `6` seconds, `-ContainerDotnet dotnet`, `-Dotnet dotnet`, and no remote cleanup. Host and stock App Lab `.NET` availability is unresolved; the deployment path relies on the supplied runtime container.

Other options:

- `-User <user>` sets the SSH target user (`<user>@<device>`); when omitted, the target is `<device>`.
- `-IdentityFile <path>` supplies a private key to `ssh` and `scp`; when omitted, no `-i` or `IdentitiesOnly` argument is added.
- `-ContainerDotnet <path>` sets the `dotnet` executable name or absolute path inside the runtime container (default `dotnet`); it is validated for single quotes and line breaks like the other remote-interpolated values.
- `-Dotnet <path>` sets the local `dotnet` executable used for `dotnet publish` (default `dotnet`).
- `-Pattern logo|corner|orientation` selects the logo or orientation test frame.
- `-HoldSeconds <0.0..3600.0>` sets the frame hold duration.
- `-SkipSketchDeploy` skips sketch staging/compilation/flashing and only publishes/runs the sample.
- `-PostFlashDelaySeconds <0..120>` waits after flashing for the MCU sketch and router (default `6`).
- `-CleanRemote` deletes the remote staging directory after a successful run.

What the script does:

1. Runs `dotnet publish -c Release` and copies the entire publish folder to `<remote-root>/led-matrix`. Deploying the whole folder, including `ArduinoVentunoQLedMatrix.deps.json`, is required: `Meadow.Linux` references `System.Text.Json` 9.0.2 (`System.Text.Json.dll` assembly version `9.0.0.0`), and the .NET host will not probe the app directory for that assembly without the `.deps.json` entry. Copying `System.Text.Json.dll` by itself without the matching `.deps.json` produces `FileNotFoundException: Could not load file or assembly 'System.Text.Json, Version=9.0.0.0'`.
2. Unless `-SkipSketchDeploy` is set, copies the companion sketch to `<remote-root>/ArduinoVentunoQMeadowBridge`, compiles it on the device with `arduino-cli compile --profile default --build-path <remote-root>/sketch-build`, and flashes the resulting `.ino.elf-zsk.bin` with the official `flash_sketch.cfg` via `<openocd>` (using scripts directory `<openocd-dir>`, board config `<openocd-config>`, and debug GPIO access through `<gpio-chip-path>`). The loader is taken from the installed Zephyr core, `flash_sketch.cfg` writes the sketch at `0x8100000`, and the MCU is resumed. The installed `boards.txt` contains duplicate `ventunoq.upload.address` entries (`0x80F0000` and `0x08100000`), so the effective `remoteocd` upload address still needs hardware verification; the script invokes OpenOCD with `flash_sketch.cfg` directly rather than relying on the board's `arduino-flash.sh` helper. This direct `flash_sketch.cfg` flow has been verified live.
3. Runs the sample with `docker run --rm --user 0:0`, mounting `/sys/firmware/devicetree/base` read-only at `/run/meadow/device-tree` with `MEADOW_DEVICETREE_PATH=/run/meadow/device-tree` (Docker masks `/sys/firmware` inside the container, so the platform cannot read `/proc/device-tree` directly there), mounting the staged app read-only (the app at `/app`), mounting `/var/run/arduino-router.sock`, setting `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1` plus the matrix environment variables, and using `-ContainerDotnet` as the container entrypoint with `-ContainerImage`. The root container can open the router socket regardless of host account group membership; no product code or socket permissions are changed.
4. Writes the sample output to `<remote-root>/led-matrix-run.log` on the device and exits non-zero if the sample fails.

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

## Hardware verification expectations

On a working VENTUNO Q setup with the companion sketch running:

- The companion registers `meadow/ventunoq/v1/info`, Bridge state reports `Available`, and the platform exposes the expected header/pin set.
- A logo run logs `matrix/begin`, `matrix/frame` with the 13-byte logo (`40 00 0C 98 33 FB A6 BB 32 E6 C7 27 20`, 45 lit pixels), `matrix/clear`, and `matrix/end`, and exits with code `0`.
- An orientation-pattern run (`MEADOW_MATRIX_TEST_PATTERN=corner`) logs the 13-byte top-left `L` pattern (`07 20 00 00 00 00 00 00 00 00 00 00 00`) and exits with code `0`.
- Companion protocol checks cover matrix begin/frame/clear/end, local 12-byte rejection, sketch error `1002` for an invalid frame length, and sketch error `1006` for frame/clear before begin.

**Limitation:** the device has no usable camera or human visual observer for remote verification. Bridge RPC success confirms the frames were accepted, but the physical row/column orientation, observed brightness, and visual clear behavior of the mounted panel must be verified on a physically observed board. Use the orientation test pattern and the documented packing to verify/adjust orientation there.

## Frame and RPC limits

- `matrix/frame` requires **exactly 13 bytes**; any other length is rejected by the companion with application error `1002` (`Invalid parameter`). The sample validates the asset to exactly 13 bytes before sending.
- `matrix/frame` and `matrix/clear` require a preceding `matrix/begin`; otherwise the companion returns application error `1006` (`Matrix error`).
- The companion's RPC request buffer is **256 bytes** (`arduino-router`/RPClite path), and binary payloads are capped at 64 bytes per call. The 13-byte matrix frame fits comfortably inside both limits; the sample sends it in a single `matrix/frame` call.
- A missing or stopped companion sketch (unregistered method) surfaces as Arduino Router error code `2`, i.e. `BridgeRpcException.IsMethodNotAvailable == true`. A missing/unreachable router socket or permission failure surfaces as `BridgeTransportException`; an unresponsive call surfaces as `BridgeTimeoutException`; malformed responses surface as `BridgeProtocolException`.

## Expected log output

On a successful run with the logo (hold default 15 seconds):

```text
Model: Arduino Ventuno Q
OS: <os version>
Platform: EmbeddedLinux
Bridge state: Available
Bridge initialized: True
Bridge available: True
Bridge socket path: /var/run/arduino-router.sock
Bridge protocol version: meadow/ventunoq/v1
Bridge unavailable reason: <none>
Bridge companion: available
Loaded logo frame from Assets/wilderness-logo-13x8.packed.txt: 13 bytes, 45 lit pixels: 40 00 0C 98 33 FB A6 BB 32 E6 C7 27 20
Selected frame: Wilderness Labs logo (13 bytes): 40 00 0C 98 33 FB A6 BB 32 E6 C7 27 20
Hold duration: 15 seconds (configure with MEADOW_MATRIX_HOLD_SECONDS, default 15).
Calling meadow/ventunoq/v1/matrix/begin...
Calling meadow/ventunoq/v1/matrix/frame with 13 bytes...
LED matrix frame displayed successfully: Wilderness Labs logo.
Holding frame for 15 seconds...
Hold complete.
Calling meadow/ventunoq/v1/matrix/clear...
LED matrix cleared.
Calling meadow/ventunoq/v1/matrix/end...
LED matrix ended.
```

With `MEADOW_MATRIX_TEST_PATTERN=corner`, the selected/displayed frame line reports the orientation test pattern and `07 20 00 00 00 00 00 00 00 00 00 00 00`.

## Failure behavior

- **Companion sketch not deployed/started, or `meadow/ventunoq/v1/info` not registered:** the platform probe records `BridgeStatus` as `Unavailable` with a reason such as the companion protocol not being registered, and `BridgeCompanion` is `null`. The sample logs the Bridge status and an error explaining how to deploy/start the companion sketch and check router socket access, sets `Environment.ExitCode = 1`, and terminates via `MeadowOS.TerminateRun()` without attempting any matrix calls.
- **Router socket missing, unreachable, or not accessible to the process:** the probe reports a transport failure in `UnavailableReason`; the sample follows the same clear-error, no-fallback, non-zero-exit path.
- **Logo asset missing or invalid:** the sample logs `Failed to load or validate ...`, sets `Environment.ExitCode = 1`, and terminates without matrix calls.
- **Bridge error during a matrix call:** the sample logs the `BridgeException` subtype and message, sets `Environment.ExitCode = 1`, and still attempts cleanup. If `matrix/begin` succeeded, `matrix/clear` and `matrix/end` are each attempted in `finally`; cleanup exceptions are caught and logged individually (and also set exit code `1`). If `matrix/begin` itself failed, no cleanup RPC is attempted.
- There is no local fallback path on any failure.
