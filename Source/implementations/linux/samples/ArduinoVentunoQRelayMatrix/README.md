# Arduino VENTUNO Q Qwiic relay + LED matrix sample

This Meadow sample connects to a Grove 4-Channel SPDT Relay over the Arduino VENTUNO Q Qwiic I2C bus, cycles relays 1 through 4 in order, and shows the active relay number (`1`-`4`) on the onboard 8 x 13 LED matrix. Both the Qwiic bus and the LED matrix are owned by the STM32H5F5 MCU, so the sample drives them exclusively through the Arduino Bridge companion protocol (`meadow/ventunoq/v1`) over the Arduino Router Unix socket. It has **no local Linux fallback** (no `gpiod`, `/dev/i2c-*`, `/dev/spidev*`, or software emulation).

## Visual how-to guide

For a guided, browser-friendly walkthrough, open [`howto/index.html`](howto/index.html). The guide is split into five static pages:

- **Overview** - what the sample does, the hardware setup, and the three key ideas.
- **How it works** - MPU/MCU ownership, the router/socket/companion path, the Qwiic I2C relay protocol, MessagePack-RPC, and matrix digit frame packing.
- **Deploy** - host-to-board deployment steps, script options, progress output, and verification.
- **Debug** - symptom-first troubleshooting for SSH, deploy artifacts, the relay board, router access, companion sketch, I2C bus/address errors, and matrix errors.
- **Reference** - printable quick reference for paths, RPC methods, error codes, digit frame bytes, settings, relay driver details, and the container runtime recipe.

The pages are self-contained (local CSS/JavaScript and bundled IBM Plex fonts) with a Wilderness Labs-inspired color palette; no build step or network access is required. See [`howto/README.md`](howto/README.md) for details.

## Hardware setup

- Arduino VENTUNO Q with Linux on the MPU and the companion MCU sketch running.
- Grove 4-Channel SPDT Relay board connected to the VENTUNO Q **Qwiic** connector (MCU `Wire1`, Meadow I2C bus `1`).
- Relay I2C address: `0x11` (`17`) by default. The Meadow driver's `DefaultI2cAddress` property reports `18`, but its `FourChannelSpdtRelay` constructor default is `0x11` (`17`). The sample constructs the driver with an explicit address (configurable below) so the intent is unambiguous.
- Relay controller firmware is read through `GetFirmwareVersion()` (I2C register `19` / `0x13`); the sample logs the returned value at startup.

The sample uses the `Meadow.Foundation.Grove.Relays.4-ChannelSpdtRelay` driver API:

```csharp
var i2cBus = Device.CreateI2cBus(1, I2cBusSpeed.Standard); // Qwiic, through the Bridge
var relay = new FourChannelSpdtRelay(i2cBus, 0x11);

var firmware = relay.GetFirmwareVersion(); // reads register 0x13
relay.SetAllOff();                         // writes register 0x10 = 0
relay.Relays[0].State = RelayState.Closed; // writes register 0x10 bitmask
relay.Relays[0].State = RelayState.Open;
```

`FourChannelSpdtRelay` exposes four `Relay` instances in `Relays[0..3]`; each `State` accepts `RelayState.Open` (off) or `RelayState.Closed` (on). Its `Stm32Expander` driver writes the relay bitmask to I2C register `16` (`0x10`), reads firmware from register `19` (`0x13`), and changes the I2C address through register `17` (`0x11`). The driver constructor also writes register `0x10 = 0` as an initial all-off state, so a missing or misaddressed board fails at construction.

### Package reference note

The sample references the relay driver package through central package management:

- `Source/Directory.Packages.props` declares `Meadow.Foundation.Grove.Relays.4-ChannelSpdtRelay` version `2.5.0`.
- `ArduinoVentunoQRelayMatrix.csproj` references it without a version attribute.

The NuGet driver package is compiled against `Meadow.Contracts`, `Meadow.Foundation`, `Meadow.Logging`, and `Meadow.Units` assembly version `2.5.0.0`, while this repository builds those assemblies from local source as version `1.0.0.0` (and the local `IPlatformOS` contract has moved ahead of the 2.5.0 package). The csproj therefore consumes only the driver DLL from the package via `GeneratePathProperty` plus an explicit `Reference`, and `Program.cs` registers an `AssemblyLoadContext.Default.Resolving` handler that binds the driver's `2.5.0.0` core references to the local project assemblies in the app folder. The publish output contains the local `Meadow.Contracts.dll`, `Meadow.Foundation.dll`, `Meadow.Logging.dll`, and `Meadow.Units.dll` (all `1.0.0.0`) alongside `4-ChannelSpdtRelay.dll` (`2.5.0.0`); do not replace the local core assemblies with the 2.5.0 packages, because that causes a runtime `Method not found` error in Meadow cloud startup.

## What the sample does

1. Logs the device model, OS, platform, and Arduino Bridge status (state, initialization/availability flags, router socket path, protocol version, unavailable reason, and companion availability).
2. If the Bridge or companion is unavailable, logs an actionable error and exits with a non-zero exit code without issuing any relay or matrix RPCs.
3. Loads and validates the four packed digit frames from `Assets/relay-1-13x8.packed.txt` through `Assets/relay-4-13x8.packed.txt`:
   - parses whitespace-separated hexadecimal bytes;
   - requires exactly 13 bytes (104 bits) per frame;
   - verifies the documented lit-pixel counts (`10`, `14`, `14`, `14`).
4. Creates Qwiic I2C bus `1` through the Bridge at `100 kHz`, constructs `FourChannelSpdtRelay` at the configured address, reads and logs the firmware version, and turns all relays off.
5. Calls `MatrixBeginAsync()` and then cycles the relays in order:
   - relay `1` closed, matrix frame `1`, hold;
   - relay `1` open, relay `2` closed, matrix frame `2`, hold;
   - relay `2` open, relay `3` closed, matrix frame `3`, hold;
   - relay `3` open, relay `4` closed, matrix frame `4`, hold.
6. In `finally`, turns all relays off (`SetAllOff()`), and if the matrix was begun, calls `MatrixClearAsync()` and `MatrixEndAsync()`, guarding and reporting any cleanup failure. The I2C bus is disposed.

The default hold is **5 seconds per channel** (`20` seconds total), matching the requested cycle timing.

## Hardware verification status

As of 2026-12-28, the shared deployment path and companion sketch have been verified end-to-end with the LED matrix sample: publish/stage, companion `arduino-cli compile --profile default`, OpenOCD flash via `flash_sketch.cfg`, Bridge probe of `meadow/ventunoq/v1/info`, and matrix RPCs all succeeded with exit code 0. Live diagnostics and a parity harness also exercised the companion.

**Live relay result (2026-12-30, successful):** after physically reseating the Qwiic cable, a bus `1` address scan found the relay at `0x11` (buses `0` and `2` had no ACK addresses). The relay sample ran in the root container with the companion running and logged Bridge `Available` / companion available, loaded all four digit frames, read firmware version `1` from register `0x13`, initialized the driver at `0x11`, cycled relays `1` through `4` in order with matching matrix frames (`1`-`4` visible on the panel), and cleaned up with all relays off plus `matrix/clear` and `matrix/end`. Physical relay switching on/off and the displayed digits were observed. An earlier 2026-12-28 run had failed initializing the relay at `0x11` with application error `1005` (`i2c/write failed`) and a zero-ACK scan before the cable reseat; external relay contact continuity/load switching remains open.

## Requirements

- An Arduino VENTUNO Q board running Linux on the MPU, an account that can run the sample/deployment tooling, and a container image on the board that provides a .NET 8 runtime (or a .NET runtime wherever you run the sample manually). Host and stock App Lab `.NET` availability is unresolved on VENTUNO Q; the deployment script uses `-ContainerImage` and `-ContainerDotnet`. A runtime-only .NET 8 container image has been verified end-to-end for the LED matrix sample using the same script flow.
- A Grove 4-Channel SPDT Relay connected to the Qwiic connector at `0x11` (or set a different address through configuration).
- The VENTUNO Q companion sketch deployed and started so the `meadow/ventunoq/v1` protocol (including `meadow/ventunoq/v1/info`, `i2c/*`, and `matrix/*`) is registered with `arduino-router`.
  - Source and full deployment/RPC documentation: [`../../companion/ArduinoVentunoQMeadowBridge/README.md`](../../companion/ArduinoVentunoQMeadowBridge/README.md)
- `arduino-router` running on the Linux MPU. The Meadow Bridge client connects to `/var/run/arduino-router.sock`.
- Router socket permissions: the socket is typically owned by `root:arduino-router` with mode `0660`. The account running the sample must have approved access to the socket (for example via the appropriate group membership configured on the board). Do not bypass this with a world-writable socket; if the process cannot access the socket, the Bridge probe fails with `BridgeTransportException` and the sample reports it clearly.
- No Qwiic, relay, or matrix access is attempted until the companion sketch has registered the required `meadow/ventunoq/v1` methods. Do not use the Arduino Serial Monitor as an application data channel; `arduino-router` owns `/dev/ttySTM0`.

## Deploy and start the companion sketch

The companion sketch lives at:

```text
Source/implementations/linux/companion/ArduinoVentunoQMeadowBridge/
```

Compile it against the VENTUNO Q Zephyr core:

```bash
arduino-cli compile --profile default \
  Source/implementations/linux/companion/ArduinoVentunoQMeadowBridge
```

Deploy/upload/start the sketch through the Arduino App tooling or IDE (as described in the [companion sketch README](../../companion/ArduinoVentunoQMeadowBridge/README.md)). The sketch must be running and its `setup()` must have completed successfully; if `Bridge.begin()` or a `Bridge.provide(...)` registration fails, the sketch halts and `meadow/ventunoq/v1/info` is not available. Start/restart the sketch after `arduino-router` is running.

## Build and run the .NET sample

Build from the repository root:

```bash
dotnet build Source/implementations/linux/samples/ArduinoVentunoQRelayMatrix/ArduinoVentunoQRelayMatrix.csproj
```

The build copies `app.config.yaml` and the `Assets/` folder (packed digit frames, text grids, and `Assets/README.md`) next to the output assembly. On the VENTUNO Q, run the built output as the account you use for board deployment:

```bash
dotnet Source/implementations/linux/samples/ArduinoVentunoQRelayMatrix/bin/Debug/net8.0/ArduinoVentunoQRelayMatrix.dll
```

Or run directly with the .NET SDK:

```bash
dotnet run --project Source/implementations/linux/samples/ArduinoVentunoQRelayMatrix/ArduinoVentunoQRelayMatrix.csproj
```

Run from the output/deployment directory (or use the full path to the DLL) so the `Assets/` folder is present next to the executable.

### Configuration

| Environment variable | Default | Description |
| --- | --- | --- |
| `MEADOW_RELAY_HOLD_SECONDS` | `5` | How long each relay stays closed while its number is displayed. Any non-negative finite number of seconds is accepted; `0` skips the delay and advances immediately. Fractional values such as `0.5` are allowed. Invalid/negative values log a warning and fall back to the default. |
| `MEADOW_RELAY_I2C_ADDRESS` | `0x11` (`17`) | 7-bit I2C address of the Grove relay board, decimal (`17`) or `0x`-prefixed hex (`0x11`). Must be `1..127`; invalid values log a warning and use `0x11`. |

Examples:

Run these as your board deployment account (replace `<board-user>` if using `sudo`):

```bash
sudo -u <board-user> env MEADOW_RELAY_HOLD_SECONDS=1 dotnet ArduinoVentunoQRelayMatrix.dll
sudo -u <board-user> env MEADOW_RELAY_HOLD_SECONDS=5 dotnet ArduinoVentunoQRelayMatrix.dll
sudo -u <board-user> env MEADOW_RELAY_I2C_ADDRESS=0x11 MEADOW_RELAY_HOLD_SECONDS=5 dotnet ArduinoVentunoQRelayMatrix.dll
```

## Deploy, flash, and test from a Windows host

[`deploy-ventunoq-relay-matrix.ps1`](deploy-ventunoq-relay-matrix.ps1) publishes the sample locally, stages the complete publish output on the VENTUNO Q, optionally compiles/flashes the companion sketch to the STM32 MCU, and runs the sample in the Arduino app container:

```powershell
# Full deployment: publish, compile/flash the companion sketch, and run the relay cycle
.\Source\implementations\linux\samples\ArduinoVentunoQRelayMatrix\deploy-ventunoq-relay-matrix.ps1 `
  -Device <device> `
  -RemoteRoot <remote-root> `
  -ContainerImage <container-image> `
  -OpenOcd <openocd> `
  -OpenOcdDir <openocd-dir> `
  -OpenOcdConfig <openocd-config> `
  -GpioChipPath <gpio-chip-path> `
  -HoldSeconds 5

# App-only run when the companion sketch is already deployed
.\Source\implementations\linux\samples\ArduinoVentunoQRelayMatrix\deploy-ventunoq-relay-matrix.ps1 `
  -Device <device> `
  -RemoteRoot <remote-root> `
  -ContainerImage <container-image> `
  -SkipSketchDeploy -HoldSeconds 1
```

Required parameters: `-Device`, `-RemoteRoot` (a non-root absolute path on the board), and `-ContainerImage` (a container image already available on the board that provides the .NET 8 runtime). `-OpenOcd`, `-OpenOcdDir`, `-OpenOcdConfig`, and `-GpioChipPath` are also required unless `-SkipSketchDeploy` is set; supply the paths discovered on your board's installation. `-User` and `-IdentityFile` are optional; when omitted, SSH uses the default target user and key configuration. Optional defaults are relay address `17` (`0x11`), hold `5` seconds per channel, post-flash delay `6` seconds, `-ContainerDotnet dotnet`, `-Dotnet dotnet`, and no remote cleanup. Host and stock App Lab `.NET` availability is unresolved; the deployment path relies on the supplied runtime container.

Other options:

- `-User <user>` sets the SSH target user (`<user>@<device>`); when omitted, the target is `<device>`.
- `-IdentityFile <path>` supplies a private key to `ssh` and `scp`; when omitted, no `-i` or `IdentitiesOnly` argument is added.
- `-ContainerDotnet <path>` sets the `dotnet` executable name or absolute path inside the runtime container (default `dotnet`); it is validated for single quotes and line breaks like the other remote-interpolated values.
- `-Dotnet <path>` sets the local `dotnet` executable used for `dotnet publish` (default `dotnet`).
- `-RelayAddress <1..127>` sets the 7-bit relay I2C address passed as `MEADOW_RELAY_I2C_ADDRESS`.
- `-HoldSeconds <0.0..3600.0>` sets the per-channel hold duration (default `5` seconds, `20` seconds total).
- `-SkipSketchDeploy` skips sketch staging/compilation/flashing and only publishes/runs the sample.
- `-PostFlashDelaySeconds <0..120>` waits after flashing for the MCU sketch and router (default `6`).
- `-CleanRemote` deletes the remote staging directory after a successful run.

What the script does:

1. Runs `dotnet publish -c Release` and copies the entire publish folder to `<remote-root>/relay-matrix`. Deploying the whole folder, including `ArduinoVentunoQRelayMatrix.deps.json`, is required: `Meadow.Linux` references `System.Text.Json` 9.0.2 (`System.Text.Json.dll` assembly version `9.0.0.0`), and the .NET host will not probe the app directory for that assembly without the `.deps.json` entry. Copying `System.Text.Json.dll` by itself without the matching `.deps.json` produces `FileNotFoundException: Could not load file or assembly 'System.Text.Json, Version=9.0.0.0'`.
2. Unless `-SkipSketchDeploy` is set, copies the companion sketch to `<remote-root>/ArduinoVentunoQMeadowBridge`, compiles it on the device with `arduino-cli compile --profile default --build-path <remote-root>/sketch-build`, and flashes the resulting `.ino.elf-zsk.bin` with the official `flash_sketch.cfg` via `<openocd>` (using scripts directory `<openocd-dir>`, board config `<openocd-config>`, and debug GPIO access through `<gpio-chip-path>`). The loader is taken from the installed Zephyr core, `flash_sketch.cfg` writes the sketch at `0x8100000`, and the MCU is resumed. The installed `boards.txt` contains duplicate `ventunoq.upload.address` entries (`0x80F0000` and `0x08100000`), so the effective `remoteocd` upload address still needs hardware verification; the script invokes OpenOCD with `flash_sketch.cfg` directly rather than relying on the board's `arduino-flash.sh` helper. This direct `flash_sketch.cfg` flow has been verified live with the LED matrix sample.
3. Runs the sample with `docker run --rm --user 0:0`, mounting `/sys/firmware/devicetree/base` read-only at `/run/meadow/device-tree` with `MEADOW_DEVICETREE_PATH=/run/meadow/device-tree` (Docker masks `/sys/firmware` inside the container, so the platform cannot read `/proc/device-tree` directly there), mounting the staged app read-only (the app at `/app`), mounting `/var/run/arduino-router.sock`, setting `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1` plus the relay/matrix environment variables, and using `-ContainerDotnet` as the container entrypoint with `-ContainerImage`. The root container can open the router socket regardless of host account group membership; no product code or socket permissions are changed.
4. Writes the sample output to `<remote-root>/relay-matrix-run.log` on the device and exits non-zero if the sample fails. The timeout is `max(60, ceil(holdSeconds * 4) + 60)` seconds.

Do not paste only some files from `bin/Release/net8.0` or `dotnet publish` into a deployment directory. Always copy the complete publish output so the runtime config, `.deps.json`, native assets, `Assets/`, and `app.config.yaml` stay together.

## Matrix frames and packing

- The logical matrix is **8 rows x 13 columns** (104 pixels). Row 0 is the top row and column 0 is the left column in the logical framebuffer. `Arduino_LED_Matrix` examples and the asset filenames call the same 104-bit canvas `13x8` (13 columns across, 8 rows high).
- The packed frame is **13 bytes = 104 bits**, row-major, LSB-first:
  - LED index `i = row * 13 + column`;
  - byte index `floor(i / 8)`;
  - bit within byte `i % 8`, LSB-first (`bit 0 = 0x01`).
- This matches the companion sketch's `matrix/frame` packing (`led(i) = ((frame[i / 8] >> (i % 8)) & 1) != 0`).
- Digit frames in `Assets/`:

| Relay | Packed bytes | Lit pixels |
| --- | --- | ---: |
| 1 | `40 00 0C 00 01 20 00 04 80 00 38 00 00` | 10 |
| 2 | `E0 00 22 00 04 40 00 04 40 00 7C 00 00` | 14 |
| 3 | `E0 00 22 00 04 60 00 10 20 02 38 00 00` | 14 |
| 4 | `80 00 18 80 02 48 00 1F 00 01 20 00 00` | 14 |

- The physical panel orientation has **not** been visually verified on hardware and may appear rotated 180 degrees, mirrored, or affected by panel scan order depending on how the board is mounted. The sample does **not** silently transform the frames. The LED matrix sample's orientation test pattern can be used to check mounting; adjust the 8 x 13 grids/frames if your hardware requires it.
- See [`Assets/README.md`](Assets/README.md) for the full grids and generation/packing notes.

## Hardware verification expectations

On a working VENTUNO Q setup with the companion sketch running and a Grove 4-Channel SPDT Relay on Qwiic:

- The Bridge probe reports `Bridge state: Available`, initialized and available flags `True`, socket `/var/run/arduino-router.sock`, protocol `meadow/ventunoq/v1`, and companion available.
- The Qwiic relay board responds on I2C bus `1` at the configured address (`0x11` by default) through the companion sketch's `i2c/*` RPCs; `GetFirmwareVersion()` reads register `0x13`, and the driver constructor writes the all-off state to register `0x10`.
- A default-timing run logs relay `1` through `4` ON/OFF transitions with matching matrix frames, cleanup logs `All relays turned off during cleanup`, `LED matrix cleared`, and `LED matrix ended`, and exits with `RELAY_MATRIX_EXIT=0`.
- The publish folder loads cleanly with no missing-assembly or cloud `Method not found` errors; the local `Meadow.*` assemblies resolve alongside the package relay driver.

**Limitations:** live observation on 2026-12-30 confirmed physical relay switching for relays `1`-`4`, panel digits `1`-`4`, and cleanup to all relays off / matrix cleared-ended. External relay contact continuity/load switching, indicator LEDs (if present), and exact panel orientation/brightness still require physical measurement. Bridge RPC success alone confirms only the I2C register transfers and matrix uploads.

## Failure behavior

- **Companion sketch not deployed/started, or `meadow/ventunoq/v1/info` not registered:** the platform probe records `BridgeStatus` as `Unavailable` with a reason such as the companion protocol not being registered, and `BridgeCompanion` is `null`. The sample logs the Bridge status and an error explaining how to deploy/start the companion sketch and check router socket access, sets `Environment.ExitCode = 1`, and terminates via `MeadowOS.TerminateRun()` without attempting any relay, I2C, or matrix calls.
- **Router socket missing, unreachable, or not accessible to the process:** the probe reports a transport failure in `UnavailableReason`; the sample follows the same clear-error, no-fallback, non-zero-exit path.
- **Digit asset missing or invalid:** the sample logs `Failed to load or validate ...`, sets `Environment.ExitCode = 1`, and terminates without initializing the relay board or matrix.
- **Relay board not present or wrong I2C address:** constructing `FourChannelSpdtRelay` or reading the firmware version fails through the Bridge I2C RPC. The `.NET` side reports the `BridgeException` subtype/message (for example `BridgeRpcException` with sketch error `1005` for an I2C error), sets `Environment.ExitCode = 1`, and still runs the `finally` cleanup path (matrix clear/end if begun; I2C bus dispose).
- **Bridge error during a relay or matrix call:** the sample logs the exception subtype and message, sets `Environment.ExitCode = 1`, and still attempts cleanup. If `matrix/begin` succeeded, `matrix/clear` and `matrix/end` are each attempted in `finally`; cleanup exceptions are caught and logged individually (and also set exit code `1`). If `matrix/begin` itself failed, no matrix cleanup RPC is attempted.
- **Invalid configuration:** invalid `MEADOW_RELAY_HOLD_SECONDS` or `MEADOW_RELAY_I2C_ADDRESS` values log a warning and fall back to the defaults (`5` seconds, `0x11`).
- There is no local fallback path on any failure.

## Expected log output

On a successful run with the default 5-second hold:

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
Loaded relay 1 digit frame from Assets/relay-1-13x8.packed.txt: 13 bytes, 10 lit pixels: 40 00 0C 00 01 20 00 04 80 00 38 00 00
Loaded relay 2 digit frame from Assets/relay-2-13x8.packed.txt: 13 bytes, 14 lit pixels: E0 00 22 00 04 40 00 04 40 00 7C 00 00
Loaded relay 3 digit frame from Assets/relay-3-13x8.packed.txt: 13 bytes, 14 lit pixels: E0 00 22 00 04 60 00 10 20 02 38 00 00
Loaded relay 4 digit frame from Assets/relay-4-13x8.packed.txt: 13 bytes, 14 lit pixels: 80 00 18 80 02 48 00 1F 00 01 20 00 00
Relay hold duration per channel: 5 seconds (configure with MEADOW_RELAY_HOLD_SECONDS, default 5).
Qwiic I2C: bus 1, address 0x11 (17), speed Standard (100000 Hz).
Creating Qwiic I2C bus 1 through the Bridge...
Initializing Grove 4-Channel SPDT Relay driver at 0x11...
Grove 4-Channel SPDT Relay ready on Qwiic I2C bus 1 at 0x11; firmware version: 1.
All four relays turned off.
Calling meadow/ventunoq/v1/matrix/begin...
Relay 1 ON (closed).
Calling meadow/ventunoq/v1/matrix/frame with relay 1 digit frame...
LED matrix displaying relay number 1.
Leaving relay 1 running for 5 seconds...
Hold complete for relay 1.
Relay 1 OFF (open).
Relay 2 ON (closed).
Calling meadow/ventunoq/v1/matrix/frame with relay 2 digit frame...
LED matrix displaying relay number 2.
Leaving relay 2 running for 5 seconds...
Hold complete for relay 2.
Relay 2 OFF (open).
Relay 3 ON (closed).
Calling meadow/ventunoq/v1/matrix/frame with relay 3 digit frame...
LED matrix displaying relay number 3.
Leaving relay 3 running for 5 seconds...
Hold complete for relay 3.
Relay 3 OFF (open).
Relay 4 ON (closed).
Calling meadow/ventunoq/v1/matrix/frame with relay 4 digit frame...
LED matrix displaying relay number 4.
Leaving relay 4 running for 5 seconds...
Hold complete for relay 4.
Relay sequence complete: relays 1 through 4 were cycled in order.
All relays turned off during cleanup.
Calling meadow/ventunoq/v1/matrix/clear...
LED matrix cleared.
Calling meadow/ventunoq/v1/matrix/end...
LED matrix ended.
```

## RPC and error limits

- All Bridge calls use MessagePack-RPC over `/var/run/arduino-router.sock`; `/dev/ttySTM0` is never opened by the sample.
- Qwiic is Bridge I2C bus `1` (`i2c/configure`, `i2c/write`, `i2c/read`, `i2c/exchange`), with a 64-byte binary payload cap per call. The relay driver's register accesses are one-byte register/value transfers and fit easily.
- `matrix/frame` requires **exactly 13 bytes**; any other length is rejected by the companion with application error `1002` (`Invalid parameter`). The sample validates each asset to exactly 13 bytes before sending.
- `matrix/frame` and `matrix/clear` require a preceding `matrix/begin`; otherwise the companion returns application error `1006` (`Matrix error`).
- A missing or stopped companion sketch (unregistered method) surfaces as Arduino Router error code `2`, i.e. `BridgeRpcException.IsMethodNotAvailable == true`. A missing/unreachable router socket or permission failure surfaces as `BridgeTransportException`; an unresponsive call surfaces as `BridgeTimeoutException`; malformed responses surface as `BridgeProtocolException`.
- I2C configuration/bus failures from the companion use application error `1005` (`I2C error`) or `1007` (`Unsupported bus`).
