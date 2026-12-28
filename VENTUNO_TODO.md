# Arduino VENTUNO Q Support — TODO and Implementation Plan

- **Scope:** Add initial Arduino VENTUNO Q support with Arduino UNO Q feature parity, then extend coverage to the majority of VENTUNO Q device features.
- **Target projects:** `Source/implementations/linux/Meadow.Linux` and `Source/Meadow.Core`
- **Protocol:** separate `meadow/ventunoq/v1` companion protocol
- **Status:** planned; no VENTUNO Q implementation exists yet
- **Reference implementation:** the committed Arduino UNO Q Linux platform, Bridge client, companion sketch, diagnostics, samples, deployment scripts, and mock-transport tests.

> **Guardrails:** VENTUNO Q MCU-owned peripherals must only be accessed through the Arduino Router/Bridge with an MCU companion sketch. Never add a Linux GPIO/I2C/SPI/sysfs fallback for MCU-owned resources. Do not broaden `meadow/unoq/v1` or UNO Q detection to cover VENTUNO Q. Every capability must be verified on actual hardware before it is documented as supported.

---

## 1. Agent rules and scope

1. **Verify hardware facts before implementing them.** Treat the facts in section 2 as official starting points, not as verified VENTUNO Q firmware behavior. Record exact FQBN/core versions, device-tree identity, router serial node, bus/controller mapping, permissions, and flashing flow in a sanitized hardware-baseline note.
2. **Keep board support separate.** Give VENTUNO Q its own platform class, pinout, board detection, device info, companion sketch/wrapper, protocol namespace, resource ownership map, capability reporting, errors, samples, and deployment profile. Share reusable Bridge transport/lifecycle/test infrastructure, but never let UNO Q pinouts or protocol validation leak into VENTUNO Q behavior.
3. **Preserve strict resource ownership.**
   - **MCU-owned** (STM32H5F5): UNO headers, ADC, DAC, PWM, SPI, header I2C, Qwiic, MCU UART, 4 MCU RGB LEDs, and 8×13 MCU LED matrix. These are exposed only through the Arduino Router/Bridge + MCU companion.
   - **Linux-owned** (MPU): Linux user button, 40-pin HAT GPIO/I2C/SPI/UART, CAN-FD via SocketCAN, networking, USB, display/audio/media, NVMe, and other OS-managed resources. These use only verified Linux facilities; never guess gpiochip offsets or device nodes.
4. **No silent fallback.** If the Bridge socket, router, or companion method is unavailable, or if a resource is unsupported, throw an explicit `PlatformNotSupportedException`, `InvalidOperationException`, or `Bridge*Exception` with an actionable message. Never fall back to Linux `gpiod`, `/dev/spidev*`, `/dev/i2c-*`, sysfs GPIO, or local emulation for MCU resources.
5. **Never open router-owned serial nodes directly.** The active VENTUNO Q router serial node must be discovered and reserved before coding. Do not assume UNO Q's `/dev/ttyHS1`.
6. **Tests must not require hardware.** Use the mock Bridge transport and injected board-identity/resource data for unit tests. Hardware verification evidence must be recorded separately in sanitized form.
7. **No personal or machine-specific defaults.** Deployment scripts and docs must require or derive target settings. Never commit a default device name, SSH user/key path, remote staging path, container image, OpenOCD path, or GPIO chip path. Use generic placeholders such as `<device>`, `<board-user>`, `<identity-file>`, `<remote-root>`, `<container-image>`, `<openocd>`, `<openocd-dir>`, `<openocd-config>`, and `<gpio-chip-path>`.
8. **Keep companion handlers safe.** `Bridge.provide(...)` handlers must be short-lived and perform one MCU operation per call. Never call `Bridge.call()`, `Bridge.notify()`, `Bridge.update()`, `Bridge.provide()`, `Monitor.print()`, or `Serial` from inside a provided handler.
9. **Document honestly.** Keep `Device.Capabilities` distinct from Bridge availability. Do not claim support for a feature until its path is implemented, tested with mocks, and verified on hardware. Record physical visual checks separately from RPC/register success.
10. **Update checkboxes only with evidence.** Reference build/test results or sanitized hardware verification notes before checking off a task.

---

## 2. Official VENTUNO Q facts (verify on hardware before relying on them)

The following are official hardware/feature starting points gathered from Arduino VENTUNO Q documentation. They must be confirmed against the actual board, OS image, and Arduino Core/Zephyr variant during VENT-001.

### 2.1 Board and processor architecture

| Item | Official/expected fact | Verification note |
| --- | --- | --- |
| Board model | Arduino VENTUNO Q | Confirm `/proc/device-tree/model` and `/proc/device-tree/compatible` |
| MPU | Qualcomm Dragonwing IQ8 (QCS8275), Octa-core Arm Cortex-A | Confirm exact Linux device-tree tokens and SoC-specific nodes |
| MPU OS | Ubuntu Linux per current official docs (Debian support stated as coming soon) | Do not assume UNO Q's Debian release, user, groups, package set, or device nodes |
| MCU | STM32H5F5, Arm Cortex-M33 at 250 MHz, 4 MB flash, 1.5 MB RAM | Confirm Arduino FQBN, core version, and variant files |
| OS integration | Linux + MCU via Arduino App Lab, Arduino Router, and Bridge RPC | Confirm App Lab deployment conventions and router service/socket |
| Networking | Wi-Fi 6 (2.4/5/6 GHz), Bluetooth 5.3, 2.5Gb Ethernet | Validate actual OS interfaces and `NetworkCapabilities` mapping |
| Other MPU interfaces | USB-C host/device, 2× USB 3.0 Type A, HDMI muxed with MIPI DSI, M.2 NVMe Gen.4, camera/media headers | Document as OS-managed features; validate before exposing APIs |
| Expansion | UNO Shield headers, Qwiic connector, 40-pin HAT header, JMEDIA/JMISC/JOMEGA carrier headers | Confirm ownership and pin mapping for each header |

### 2.2 MCU-owned resources (Bridge/companion path only)

| Resource | Official/expected VENTUNO Q fact | Verification note |
| --- | --- | --- |
| UNO headers | `D0`–`D21`, `A0`–`A5` | Confirm exact variant pin map and pin-function conflicts |
| ADC | 12-bit ADC on `A0`–`A5` | Confirm raw range (`0..4095`), reference voltage, and core resolution behavior. Do not reuse UNO Q's 14-bit assumption. |
| DAC | `DAC0` and `DAC1` on `A0` and `A1` | Verify Zephyr core DAC APIs, resolution, reference, and pin sharing with ADC |
| PWM | `D3`, `D5`, `D6`, `D9`, `D10`, `D11` | Confirm frequency/resolution behavior and conflicts with SPI on `D10`–`D13` |
| Header I2C (`Wire`) | `D20`/`D21` | Confirm `Wire` controller and bus index |
| Qwiic I2C (`Wire1` / `I2C4`) | Qwiic connector | Confirm bus mapping. UNO Q relay parity expects Qwiic bus `1` at address `0x11`. |
| SPI | `D10`–`D13` | Confirm bus instance and chip-select routing |
| MCU UART (`Serial1`) | `D0`/`D1` | Confirm baud/parity/flow control, buffering, and conflicts |
| MCU RGB LEDs | 4 active-low MCU RGB LEDs | Verify pins, API, brightness/PWM behavior, and companion design |
| LED matrix | 8×13 MCU LED matrix | Verify geometry, packing/frame format, brightness/grayscale APIs, orientation, and core-bundled library version |

### 2.3 Linux-owned resources (MPU path only)

| Resource | Official/expected VENTUNO Q fact | Verification note |
| --- | --- | --- |
| Linux user button | GPIO 79 on `gpiochip2` | Confirm gpiochip label/number, line offset, active polarity, debounce/edge handling, and consumer ownership |
| 40-pin HAT header | Standard Raspberry Pi-compatible HAT header | Confirm Linux GPIO/I2C/SPI/UART controller mapping and device-node permissions |
| HAT pin conflicts | Bluetooth UART conflicts on header pins 8, 10, 11, and 36 | Detect/report conflicts; never expose conflicting functions simultaneously |
| CAN-FD | Accessible through Linux SocketCAN | Confirm interface name, CAN-FD flags, bitrate/data bitrate, kernel driver/overlay, permissions, and transceiver |
| Networking/OS | Wi-Fi, Bluetooth, Ethernet, USB, display, NVMe, audio/media | Keep OS-managed; document capabilities and limitations without pretending they are Meadow MCU features |

### 2.4 Arduino Router/Bridge baseline to verify

- Router service/socket: verify the VENTUNO Q service name, socket path (UNO Q uses `/var/run/arduino-router.sock`), socket owner/mode/group, and approved access method.
- Router serial node: likely `/dev/ttyACM0` or `/dev/ttySTM0` rather than UNO Q's `/dev/ttyHS1`; **verify and reserve the active node** before adding serial guards.
- Router protocol: confirm MessagePack-RPC framing and router error codes on the installed firmware.
- Bridge request-size limit: UNO Q's companion baseline is 256 bytes with 64-byte SPI/I2C chunk caps; confirm whether VENTUNO Q uses the same default before implementing payload limits.
- Companion dependencies: baseline `Arduino_RouterBridge 0.4.4`, `Arduino_RPClite 0.4.0+`, `MsgPack 0.4.2`, and the Zephyr-bundled `Arduino_LED_Matrix`; verify exact compatible versions for the VENTUNO Q core.

---

## 3. Blocking unknowns and discovery checklist

Complete this discovery before implementation. Results must be recorded in sanitized documentation (no personal device names, SSH keys, or local paths).

| Area | What to determine | Blocks | Evidence required |
| --- | --- | --- | --- |
| Board identity | Exact `/proc/device-tree/compatible`, model string, NUL behavior, and board revision | VENT-002 | Sanitized device-tree output and wrong-board rejection tests |
| OS/toolchain | Ubuntu version, kernel, .NET availability, `dotnet` version, permissions/group model | VENT-001, deployment | Sanitized probe output |
| Arduino core/FQBN | Exact FQBN (for example `arduino:zephyr:...`), core version, variant/overlay files, `Arduino_LED_Matrix` version/API | VENT-004, VENT-006 | Arduino CLI output and variant references |
| Router service | Service unit, socket path/owner/mode, group access, restart behavior | VENT-003, VENT-004 | Sanitized service/socket inspection |
| Router serial node | Active serial device and baud rate (do not assume `/dev/ttyHS1`) | VENT-002, VENT-003 | Device/unit inspection |
| App Lab deployment | How apps, sketches, and `.NET`/Python code are laid out and run; how the MCU sketch is compiled/flashed/restarted | Deployment scripts/docs | Documented generic flow |
| Companion flashing | Loader/sketch layout, offsets, reset/resume commands, OpenOCD or App Lab flow, post-flash delay | Deployment scripts/docs | Verified generic commands and placeholders |
| I2C controllers | `Wire`, `Wire1`, optional `Wire2` availability; bus indices; controller pins; Linux `/dev/i2c-*` mapping and permissions | VENT-004, VENT-005 | Sanitized core/device-tree and `/dev` probe |
| ADC/DAC | ADC resolution (official 12-bit) and reference; DAC resolution/reference/API; `A0`/`A1` sharing constraints | VENT-004, VENT-101 | Core API check and hardware readings |
| PWM | Frequency/resolution behavior, duty range, pin conflicts with SPI/other functions | VENT-004, VENT-005 | Core/variant evidence and hardware output |
| SPI | Bus instance(s), clock limits, transfer semantics, chip-select pins, `SPI.beginTransaction` behavior | VENT-004, VENT-005 | Core/variant evidence and loopback test |
| MCU UART | `Serial1` availability on `D0`/`D1`, framing options, buffer limits, conflicts | VENT-102 | Core API check and hardware loopback |
| MCU RGB LEDs | Exact pins, active-low behavior, API, brightness/PWM capability, state on boot | VENT-103 | Core API/device-tree evidence and hardware observation |
| LED matrix | Frame format, geometry/orientation, begin/end/clear semantics, brightness/grayscale API, packing bugs | VENT-004, VENT-006, VENT-104 | Core header/source review and orientation test |
| Linux user button | gpiochip label/number, line 79 confirmation, active polarity, edge/debounce behavior, ownership | VENT-105 | Sanitized `gpiodetect`/`gpioinfo` and hardware input test |
| 40-pin HAT | Full pin map, gpiochip(s), I2C/SPI/UART controllers, device nodes, Bluetooth UART conflicts on pins 8/10/11/36 | VENT-106 | Sanitized topology/pinout mapping and conflict tests |
| CAN-FD | Interface name, kernel module/overlay, bitrate/data bitrate, sample point, FD frame support, permissions | VENT-107 | Sanitized `ip -details link`/`ethtool` output and CAN-FD test |
| Network/OS capabilities | Wi-Fi, Bluetooth, Ethernet, storage, display/USB/NVMe support actually exposed by the OS | VENT-108, VENT-109 | Sanitized OS probe and capability mapping |
| Linux-owned LEDs/resources | Any kernel LED classes or other Linux-owned controllable resources (do not assume UNO Q's `unoq:*` LEDs) | VENT-002, VENT-109 | Sanitized `/sys/class/leds` and sysfs inspection |
| Test/verify setup | Available mockable entry points, hardware access method, visual/loopback verification plan | VENT-007 | Documented test plan |

---

## 4. Architecture decisions

### 4.1 Separate board support, shared transport

- Add a separate platform `ArduinoVentunoQ : Linux` (follow repository naming at implementation) with:
  - separate `ArduinoVentunoQBoard` identity/detection and `ArduinoVentunoQDeviceInfo`;
  - separate `ArduinoVentunoQPinout`;
  - separate `ArduinoVentunoQBridgeStatus` / platform OS serial reservations;
  - separate companion wrapper `ArduinoVentunoQCompanion`;
  - separate companion sketch folder under `Source/implementations/linux/companion/` (proposed `ArduinoVentunoQMeadowBridge/`);
  - separate protocol namespace `meadow/ventunoq/v1`;
  - separate samples, diagnostics, deploy profiles, and docs.
- `MeadowOS` platform selection adds a distinct `Meadow.ArduinoVentunoQ` case under `EmbeddedLinux`; it must not match or alter `Meadow.ArduinoUnoQ`.
- Reuse only board-agnostic infrastructure: `ArduinoRouterClient`, `IBridgeTransport`, Bridge exception types, probe/timeout/lifecycle patterns, atomic `BridgeStatus` snapshot behavior, mock transport, test helpers, parameterized deployment-script conventions, and the generic Linux gpiod/sysfs infrastructure where behavior is identical.
- Do **not** share VENTUNO pinouts, companion method validation, RPC method-name constants, resource ownership, capabilities, or error messages through UNO Q-specific types. Extract genuinely generic pieces only when UNO Q behavior and tests remain unchanged.

### 4.2 Resource ownership and capabilities

- `Device.Capabilities` reports only verified Linux MPU capabilities. It must not claim MCU-owned ADC/PWM/GPIO/buses just because Bridge support is available.
- `BridgeStatus` reports router/companion availability separately. When unavailable, Bridge-backed header pins are not exposed and operations fail with an explicit Bridge error.
- MCU-owned resources are exposed only through Bridge-backed types, and every creation overload must reject fallback or unsupported paths before touching local Linux devices.
- Linux-owned resources are exposed only through verified Linux interfaces (for example `gpiod` for the user button/HAT GPIO, SocketCAN for CAN-FD, sysfs LED class only if verified on VENTUNO Q). Do not infer offsets from UNO Q's `gpiochip1`/LED map or guessed pin numbers.
- Reserved router serial node(s) must be excluded from generic serial-port enumeration and guarded against direct opens with a clear message. Confirm the exact VENTUNO Q node first.
- Bridge failures never fall back to Linux `gpiod`, `/dev/spidev*`, `/dev/i2c-*`, sysfs GPIO, or local emulation.

### 4.3 Initial companion protocol (UNO Q parity)

The initial VENTUNO Q companion should provide parity with the UNO Q method set under the separate `meadow/ventunoq/v1` namespace:

| Method | Purpose | VENTUNO Q validation notes |
| --- | --- | --- |
| `meadow/ventunoq/v1/info` | Return protocol version string | Must return exactly `meadow/ventunoq/v1` |
| `meadow/ventunoq/v1/digital/configure` | Configure header pin direction/pull mode | Validate VENTUNO Q header pins/modes |
| `meadow/ventunoq/v1/digital/write` | Write header digital output | Reject invalid pins and conflicts as documented |
| `meadow/ventunoq/v1/digital/read` | Read header digital input | Return boolean state |
| `meadow/ventunoq/v1/analog/read` | Read 12-bit ADC channel on `A0`–`A5` | Validate raw range `0..4095`; scale in .NET using board-specific resolution/reference |
| `meadow/ventunoq/v1/pwm/write` | Write PWM duty | Validate duty range and VENTUNO Q PWM-capable pins (`D3`, `D5`, `D6`, `D9`, `D10`, `D11`) |
| `meadow/ventunoq/v1/spi/configure` | Configure header SPI bus | Validate bus/mode/speed; verify VENTUNO Q SPI bus mapping |
| `meadow/ventunoq/v1/spi/transfer` | Full-duplex SPI transfer | Enforce request/payload limits; chunk in .NET wrapper |
| `meadow/ventunoq/v1/i2c/configure` | Configure header or Qwiic I2C bus | Validate supported VENTUNO Q buses/controllers and speed |
| `meadow/ventunoq/v1/i2c/write` | I2C write | Validate 7-bit address, bus configured, payload limits |
| `meadow/ventunoq/v1/i2c/read` | I2C read | Validate bus configured, address, length, returned count |
| `meadow/ventunoq/v1/i2c/exchange` | I2C write-then-read | Handle write/read limits and repeated-start caveats documented for the core |
| `meadow/ventunoq/v1/matrix/begin` | Initialize MCU LED matrix | Verify VENTUNO Q matrix API |
| `meadow/ventunoq/v1/matrix/frame` | Write packed matrix frame | Validate geometry/frame length and begun state |
| `meadow/ventunoq/v1/matrix/clear` | Clear matrix | Validate begun state |
| `meadow/ventunoq/v1/matrix/end` | End matrix session | Reset local begun state |

Companion constraints:

- Use `Bridge.provide(...)` / `provide_safe(...)` registration; keep handlers short and never call back into Bridge or `Monitor`/`Serial` inside a handler.
- Keep the 256-byte request limit and 64-byte SPI/I2C chunk limits until VENTUNO Q firmware proves different values. Document any difference discovered in VENT-001.
- Expose application error codes consistently with UNO Q where semantics match (invalid pin/parameter, unsupported bus, not configured, matrix state, analog error, setup incomplete), and document VENTUNO Q-specific differences.
- Do not modify or broaden `meadow/unoq/v1`; the VENTUNO Q companion is a separate sketch with VENTUNO-specific validation and board documentation.

### 4.4 Samples and relay parity

- Port the LED matrix and relay+matrix samples only after the platform/Bridge parity is verified; keep separate VENTUNO Q sample projects and deploy scripts rather than overloading UNO Q projects.
- Relay sample parity, if ported to VENTUNO Q:
  - Qwiic I2C bus `1`, relay address `0x11`, default hold `5` seconds per channel;
  - local `Meadow.*` `1.0.0.0` assemblies paired with `4-ChannelSpdtRelay.dll` `2.5.0.0`;
  - explicit relay address configuration and startup firmware-version logging;
  - verify the VENTUNO Q Qwiic bus mapping and relay controller firmware on hardware before claiming parity.
- Physical relay contact/indicator behavior and physical LED matrix orientation/brightness/clear behavior require visual observation on hardware; RPC/register success alone is not physical verification.

### 4.5 Deployment and documentation conventions

- Deploy scripts must require or derive target settings; do not hardcode a device, SSH user, key path, remote staging path, container image, OpenOCD path/config, or GPIO chip path.
- Required target parameters: `-Device`, `-RemoteRoot` (non-root absolute path), and `-ContainerImage`.
- Optional SSH parameters: `-User` (omit to use the SSH target without an explicit user) and `-IdentityFile` (omit to use the SSH agent/config; do not pass `-i` or `IdentitiesOnly`).
- Sketch deployment parameters (for example `-OpenOcd`, `-OpenOcdDir`, `-OpenOcdConfig`, `-GpioChipPath`, or VENTUNO Q equivalents discovered in VENT-001) are required unless `-SkipSketchDeploy` is used.
- Reject single quotes and line breaks in shell-interpolated paths/names with an `Assert-SingleQuoteSafe` style check before constructing remote shell commands.
- Use generic placeholders in docs and illustrative logs; replace captured personal paths, hostnames, timestamps, and device-specific verification claims with generic examples and explicit expectations.
- Do not assume UNO Q's OpenOCD flash offsets, loader filenames, `/dev/gpiochip1`, container image, or App Lab layout on VENTUNO Q. VENT-001 must document the actual flow and generic derivation/discovery steps.

---

## 5. Phase V1 — Initial VENTUNO Q support (UNO Q parity)

**Goal:** Deliver a working initial VENTUNO Q platform with board identity/detection, platform selection, Linux MPU platform, Bridge/companion verification, UNO headers/ADC/PWM/SPI/I2C/Qwiic/matrix parity, diagnostics, deployment documentation, samples if verified, and mock-transport tests.

### VENT-001 — Hardware discovery and sanitized baseline

- [ ] Verify every item in section 3 on an actual VENTUNO Q board.
- [ ] Record sanitized facts in `Source/implementations/linux/arduino-ventuno-q.md` (mirroring `arduino-uno-q.md`): exact device-tree tokens, OS, core/FQBN, router service/socket/serial node, bus/controller mapping, ADC/DAC/PWM/SPI/UART details, matrix/RGB LED APIs, Linux user button/HAT/CAN-FD topology, and deployment/flashing flow.
- [ ] Resolve blocking unknowns or explicitly mark features as unsupported until resolved. Do not guess pin maps, bus numbers, permissions, or offsets.
- [ ] Verify that no UNO Q-specific compatible/model tokens match VENTUNO Q.

**Acceptance:** Sanitized baseline document contains concrete, reproducible discoveries and no personal device names, local paths, SSH keys, or captured local-only details.

### VENT-002 — Platform identity, detection, selection, and Linux MPU platform

- [ ] Add `ArduinoVentunoQBoard` identity validation using verified device-tree compatible/model tokens. Reject mismatches early with `PlatformNotSupportedException` naming detected values.
- [ ] Add `ArduinoVentunoQDeviceInfo` / platform OS reporting the verified model name.
- [ ] Add a distinct `Meadow.ArduinoVentunoQ` platform-selection case in `MeadowOS` under `EmbeddedLinux`; add selection tests that prove UNO Q selects `Meadow.ArduinoUnoQ` and VENTUNO Q selects `Meadow.ArduinoVentunoQ` independently.
- [ ] Implement `ArduinoVentunoQ : Linux` exposing only verified Linux MPU-owned resources for the initial scope; if no Linux-controlled pin/bus is verified for V1, keep the Linux path identity/capability/guard-only until V2 tasks add the user button/HAT/CAN-FD.
- [ ] Report `DeviceCapabilities` from verified Linux MPU facts only. Keep MCU capabilities (ADC/PWM/GPIO/buses/matrix) out of `Device.Capabilities` and report Bridge availability through `BridgeStatus`.
- [ ] Guard local Linux I2C/SPI creation for MCU-owned header buses and analog/PWM creation for MCU-owned channels with clear `PlatformNotSupportedException` messages. Guard direct access to the verified router-owned serial node(s) and exclude them from generic serial enumeration.
- [ ] Add board-validation, capabilities, platform-selection, and serial/guard unit tests.
- [ ] Update public XML documentation for the new platform.

**Acceptance:** Wrong-board detection, platform selection, capability reporting, and unsupported-path guards are covered by unit tests with no physical hardware; `Meadow.Core` and `Meadow.Linux` build with warnings as errors.

### VENT-003 — Reuse/extend Bridge transport and lifecycle test infrastructure

- [ ] Reuse `ArduinoRouterClient`, `IBridgeTransport`, Bridge exception types, and the atomic bridge-status/probe lifecycle pattern for VENTUNO Q without copying UNO Q-specific protocol constants into shared transport code.
- [ ] Add VENTUNO Q Bridge probe status (`ArduinoVentunoQBridgeStatus` or shared generic status type if extraction is clean) with `NotInitialized`, `Unavailable`, and `Available` states, socket path, protocol version, and actionable unavailable reason.
- [ ] Implement `TryInitializeBridge()` probing `meadow/ventunoq/v1/info` with a bounded probe timeout, disposing failed probes, and never falling back or throwing for expected unavailable conditions.
- [ ] Ensure `Pins` exposes Bridge-backed header pins only when Bridge support is available; `GetPin` for header pins while unavailable throws a clear reason.
- [ ] Extend mock transport tests for success, timeout, cancellation, disconnect/reconnect, missing method, protocol mismatch, socket permission failure (via injected transport), and concurrent callers.

**Acceptance:** Mock-transport Bridge tests cover lifecycle, reconnect, errors, and concurrency; no direct serial access occurs; UNO Q Bridge tests remain unchanged and passing.

### VENT-004 — VENTUNO Q companion sketch and `meadow/ventunoq/v1` protocol

- [ ] Add the separate companion sketch (proposed `Source/implementations/linux/companion/ArduinoVentunoQMeadowBridge/`) targeting the verified VENTUNO Q FQBN/core with a pinned `sketch.yaml` profile.
- [ ] Implement the 16 parity RPC methods from section 4.3 with `Bridge.provide(...)` / `provide_safe(...)`, short handlers, and no Bridge/Monitor/Serial calls inside handlers.
- [ ] Apply VENTUNO Q-specific validation: verified header pin map, 12-bit ADC range for `A0`–`A5`, VENTUNO Q PWM-capable pin set, verified SPI/I2C controller/bus mapping, and matrix frame/state validation.
- [ ] Document complete method table, payload limits, startup order, failure semantics, application/router/RPClite error codes, wiring/loopback notes, and deployment/flashing flow.
- [ ] Add `.NET` companion wrapper `ArduinoVentunoQCompanion` with method constants under `meadow/ventunoq/v1`, local argument validation, chunking (SPI/I2C), and explicit exception propagation.
- [ ] Mock tests cover every method success and local validation errors, sketch error propagation, router missing-method `2`, timeout, disconnect, and protocol-version mismatch.

**Acceptance:** Companion compiles for the verified VENTUNO Q target; wrapper tests cover all methods and failures with mock transport; protocol namespace is isolated from `meadow/unoq/v1`.

### VENT-005 — Bridge-backed logical pins, ports, and buses (parity)

- [ ] Model VENTUNO Q header logical pins (`D0`–`D21`, `A0`–`A5`) as Bridge-backed pins only, never `LinuxFlexiPin`/gpiod pins.
- [ ] Implement Bridge-backed digital output/input, analog input/array, PWM, SPI, and I2C wrappers/buses with VENTUNO Q pin metadata and explicit latency/error semantics.
- [ ] ADC scaling uses VENTUNO Q's verified resolution (12-bit official; verify raw range/reference) rather than UNO Q's 14-bit constant.
- [ ] PWM metadata and validation use the verified VENTUNO Q PWM-capable pin set and frequency/resolution behavior; reject non-PWM pins before RPC.
- [ ] SPI/I2C metadata and bus validation use verified VENTUNO Q controller/bus mapping; preserve payload limits and chunking.
- [ ] Bridge failure never triggers local gpiod/spidev/i2c fallback.
- [ ] Add mock tests for every port/bus operation, unsupported overloads, invalid pins/modes, analog scaling boundaries, PWM validation, SPI/I2C chunking and protocol validation, and disconnect/timeout behavior.

**Acceptance:** Mock-transport tests cover pinout exposure (with/without Bridge), all supported operations, unsupported paths, and failure propagation; no local fallback path exists.

### VENT-006 — MCU 8×13 LED matrix parity

- [ ] Confirm VENTUNO Q core's `Arduino_LED_Matrix` API/version and frame format during VENT-001; confirm whether UNO Q's 13-byte packing and any library helper bugs apply.
- [ ] Implement matrix methods in `meadow/ventunoq/v1`: `matrix/begin`, `matrix/frame`, `matrix/clear`, `matrix/end`, with begun-state and exact frame-length validation in both sketch and .NET wrapper.
- [ ] Document logical geometry/orientation, frame packing, bounds/state errors, and physical mounting caveat.
- [ ] Add mock tests for begin/frame/clear/end success, invalid frame length, frame/clear before begin, sketch error propagation, local begun-state reset after end/error, missing method, timeout, and disconnect.
- [ ] Hardware verification: send known logo/orientation frames through the companion, confirm RPC success, and perform visual orientation/brightness/clear checks on a physically observed board.

**Acceptance:** Mock tests cover all matrix paths; hardware verification records both RPC outcomes and any visual/physical limitations explicitly. Physical orientation/brightness remains open until visually confirmed.

### VENT-007 — Diagnostics and test coverage

- [ ] Add a VENTUNO Q diagnostics sample under `Source/implementations/linux/samples/` (separate project) that prints model, platform, capabilities, Bridge status, exposed pins/ports, and exercises supported Bridge/Linux paths while confirming unsupported calls fail cleanly.
- [ ] Add/extend unit tests for board detection, platform selection, capabilities, guards, Bridge probe/lifecycle, companion methods, Bridge-backed ports/buses, matrix behavior, and deployment-script validation.
- [ ] Run builds with warnings as errors and the full Linux unit test suite.
- [ ] Record sanitized local build/test results and sanitized on-hardware diagnostics output.

**Acceptance:** Diagnostics runs with evidence on an actual VENTUNO Q; unit tests do not require hardware; unsupported API checks produce clear errors with no device-node side effects.

### VENT-008 — Samples, deployment scripts, and documentation parity

- [ ] Add separate VENTUNO Q sample projects (at minimum diagnostics; port LED matrix and relay+matrix samples after parity verification) with separate deploy scripts and generic parameter validation.
- [ ] If relay+matrix sample is included, preserve relay behavior parity: Qwiic bus `1`, address `0x11`, hold `5` seconds, local `Meadow.*` `1.0.0.0` + `4-ChannelSpdtRelay.dll` `2.5.0.0`, explicit address configuration, firmware logging, and cleanup.
- [ ] Deploy scripts require `-Device`, `-RemoteRoot`, and `-ContainerImage`; optionally accept `-User`/`-IdentityFile`; require sketch deployment parameters unless `-SkipSketchDeploy`; validate shell-interpolated paths/names against single quotes/line breaks.
- [ ] No default device names, personal key paths, remote paths, container image tags, OpenOCD paths/configs, or GPIO chip paths in scripts/docs. Use `<device>`, `<board-user>`, `<identity-file>`, `<remote-root>`, `<container-image>`, `<openocd>`, `<openocd-dir>`, `<openocd-config>`, `<gpio-chip-path>`, and VENTUNO-specific placeholders discovered in VENT-001.
- [ ] Documentation covers capability matrix (Linux MPU vs MCU/Bridge), unsupported/reserved paths, permissions/socket access, companion build/deploy/startup-order/failure behavior, sample usage, and troubleshooting using generic illustrative output.
- [ ] Validate static how-to pages/links/anchors if HTML docs are included.

**Acceptance:** Scripts fail early on missing required parameters or unsafe path quoting; docs contain no personal/local setup values; sample/deploy behavior is documented and verified on hardware where applicable.

**V1 exit criteria:**

- [ ] `Meadow.Core`, `Meadow.Linux`, diagnostics, samples, and tests build with 0 warnings/0 errors under the repository's warnings-as-errors settings.
- [ ] All mock-transport unit tests pass; no test requires hardware.
- [ ] Board detection rejects non-VENTUNO Q hardware and UNO Q detection/protocol behavior is unchanged.
- [ ] Bridge probe, all 16 parity RPC methods, header ports/buses, ADC/PWM/SPI/I2C/Qwiic/matrix, and unsupported-path guards are verified on hardware and documented with sanitized evidence.
- [ ] No MCU-owned resource can fall back to local Linux GPIO/I2C/SPI/sysfs.
- [ ] Physical-only checks (matrix orientation/brightness/clear, relay contact/indicator behavior) are either performed and recorded or explicitly documented as open limitations.

---

## 6. Phase V2 — Majority VENTUNO Q device-feature coverage roadmap

These features extend the initial parity deliverable. Each task requires mock tests, hardware verification, and sanitized documentation. If an API abstraction does not exist in `Meadow.Core`/`Meadow.Linux`, implement or extend the abstraction as part of the task or an explicitly reviewed prerequisite.

### VENT-101 — MCU DAC (`DAC0`/`DAC1` on `A0`/`A1`)

- [ ] Verify DAC APIs/resolution/reference and `A0`/`A1` sharing with ADC in the installed VENTUNO Q core.
- [ ] Add a Meadow.Core DAC abstraction if none exists (currently Meadow.Core has no DAC abstraction), or extend an approved existing contract.
- [ ] Add `meadow/ventunoq/v1/dac/*` RPC method(s) with explicit pin/channel validation, raw/voltage conversion, and error codes.
- [ ] Add `ArduinoVentunoQ` Bridge-backed DAC port creation; reject non-DAC pins and (if required) conflict with analog input.
- [ ] Document resolution/reference and conflict behavior; add mock tests and hardware voltage/scope verification.

**Acceptance:** Mock tests cover conversion boundaries, invalid pins/values, RPC/state errors, and disconnect/timeout; hardware output matches expected voltage within documented tolerance.

### VENT-102 — MCU UART on `D0`/`D1` (`Serial1`)

- [ ] Verify `Serial1` behavior on `D0`/`D1`, framing options, buffer limits, and pin conflicts.
- [ ] Decide the public .NET contract: reuse `ISerialPort`/`SerialPortBase` through a Bridge-backed port, or add an approved MCU UART contract without pretending it is a Linux serial device.
- [ ] Add companion RPC methods for UART configure/write/read or session-based streaming with request-size limits, non-blocking/timeout behavior, and explicit error codes.
- [ ] Ensure the Bridge-backed UART never conflicts silently with digital GPIO on `D0`/`D1`; document and test conflicts.
- [ ] Add mock tests for configuration, data transfer, framing, buffer limits, missing companion, timeout, and disconnect; verify hardware loopback.

**Acceptance:** Mock tests cover all UART operations/errors; hardware loopback confirms byte transfer and framing; no local serial-node or `/dev/tty*` fallback is used for the MCU UART.

### VENT-103 — Four MCU RGB LEDs (active-low)

- [ ] Verify exact pins, active-low drive, core API, brightness/PWM capability, and boot state in VENT-001/VENT-101 discovery.
- [ ] Add VENTUNO Q-compatible companion RPC methods for the 4 MCU RGB LEDs (state and brightness/color as supported) under `meadow/ventunoq/v1`.
- [ ] Model LEDs as MCU-owned Bridge resources only (never Linux sysfs/gpiod fallback); expose pin/port APIs consistent with Meadow conventions and document active-low behavior.
- [ ] Add mock tests for each LED/channel, active-low state mapping, invalid indices/values, companion errors, timeout, and disconnect; verify physically on hardware.

**Acceptance:** Mock tests cover all LED operations/errors; hardware observation confirms each LED and channel (or explicitly records visual limitations).

### VENT-104 — LED matrix brightness/grayscale verification and expansion

- [ ] Verify whether the VENTUNO Q core's `Arduino_LED_Matrix` supports per-pixel brightness/grayscale, global brightness, or only binary on/off frames.
- [ ] If supported, add explicit companion RPC/API for brightness/grayscale with validation, frame-format documentation, and fallback-free error behavior; if unsupported, document the limitation and throw clear unsupported errors.
- [ ] Verify physical brightness/grayscale response and clear behavior on hardware; update orientation/packing tests.
- [ ] Add mock tests for supported brightness/grayscale paths and unsupported requests.

**Acceptance:** Supported behavior is implemented, mock-tested, and hardware-verified; unsupported behavior produces explicit errors and documentation.

### VENT-105 — Linux user button (`GPIO 79` on `gpiochip2`)

- [ ] Verify gpiochip label/number, line 79, active polarity, debounce/edge behavior, and ownership in VENT-001.
- [ ] Expose the button as a Linux-owned `IPin`/digital input using existing Linux gpiod/sysfs infrastructure only after verifying the chip/line mapping; never borrow UNO Q `gpiochip1` assumptions.
- [ ] Decide interrupt/edge support based on hardware verification; reject unsupported interrupt modes clearly.
- [ ] Add mock/injected tests for identity, pin lookup, input state, active polarity, unsupported modes, and missing/inaccessible chip errors; verify button press/release on hardware.

**Acceptance:** Mock tests cover Linux button behavior/errors; hardware input verification confirms active level and edge behavior.

### VENT-106 — 40-pin HAT header (Linux GPIO/I2C/SPI/UART)

- [ ] Document the complete 40-pin header pin map, Linux controller/gpiochip mapping, and device-node permissions from VENT-001.
- [ ] Implement Linux gpiod pin definitions for verified HAT GPIO pins using the existing Linux GPIO infrastructure; no guessed offsets and no overlap with MCU-owned UNO headers.
- [ ] Expose verified Linux HAT I2C/SPI/UART buses through existing Linux `I2cBus`/`SpiBus`/serial abstractions with board-specific bus/pin metadata and permission/error messages.
- [ ] Enforce/validate pin-function conflicts, including Bluetooth UART conflicts on header pins 8, 10, 11, and 36; reject conflicting simultaneous configurations.
- [ ] Add mock/injected tests for pin lookup, bus creation validation, unsupported/conflicting pins, and capability metadata; verify GPIO/loopback/I2C/SPI/UART on hardware as applicable.

**Acceptance:** HAT resources are Linux-owned, conflict-aware, documented, mock-tested, and hardware-verified without exposing conflicting Bluetooth UART pins unintentionally.

### VENT-107 — CAN-FD via Linux SocketCAN

- [ ] Verify the SocketCAN interface name, CAN-FD kernel support/overlay, bitrate/data bitrate/sample-point behavior, transceiver, and permissions in VENT-001.
- [ ] Add a Meadow.Core CAN/CAN-FD abstraction prerequisite if none exists (currently Meadow.Core has no CAN abstraction), or extend an approved contract.
- [ ] Implement Linux SocketCAN transport for `ArduinoVentunoQ` (raw CAN and CAN-FD frames, filters, error/state reporting, close/dispose semantics) using verified interface discovery rather than hardcoded interface assumptions.
- [ ] Clear error behavior when the interface is missing, CAN-FD is unsupported, permissions are insufficient, or the link is down. Never fall back to MCU GPIO bit-banging.
- [ ] Add tests using injected SocketCAN transport or mock socket layer; hardware verification with two CAN-FD nodes or loopback where possible.

**Acceptance:** CAN/CAN-FD abstraction and Linux transport compile, mock tests cover frame send/receive/filters/errors/lifecycle, and hardware verification records interface topologies and results.

### VENT-108 — Network capability validation

- [ ] Probe actual Wi-Fi 6, Bluetooth 5.3, and 2.5Gb Ethernet hardware/OS support and interface naming in VENT-001.
- [ ] Map verified capabilities into `NetworkCapabilities` (and document Bluetooth separately if the current capability model does not represent it or needs an approved extension).
- [ ] Ensure `Device.Capabilities` reflects only verified Linux MPU networking and never claims MCU/wireless functions that the OS does not expose.
- [ ] Add tests for capability composition and board-specific reporting; document OS/network management expectations and permissions.

**Acceptance:** Capability values match verified hardware/OS behavior and are covered by unit tests and sanitized documentation.

### VENT-109 — OS-managed features documentation and final support matrix

- [ ] Document OS-managed VENTUNO Q features that are outside Meadow's hardware API but relevant to users: networking, Bluetooth, USB host/device, HDMI/MIPI DSI, camera/media headers, audio, NVMe storage, and Linux system services/permissions.
- [ ] Finalize `Source/implementations/linux/arduino-ventuno-q.md` capability matrix distinguishing Linux MPU-owned, MCU/Bridge-owned, reserved, unsupported, and OS-managed features.
- [ ] Document known limitations, conflicts, permission/group requirements, and deployment/App Lab assumptions without personal or local setup details.
- [ ] Review all VENTUNO Q XML docs, READMEs, sample docs, and deployment docs for accuracy and generic placeholders.

**Acceptance:** Documentation matches implemented behavior and verified facts; capability matrix is complete and honest; no unsupported features are advertised.

---

## 7. Feature matrix (initial vs. majority coverage)

| Capability | Owner | V1 initial parity | V2 majority target | Notes |
| --- | --- | --- | --- | --- |
| Board identity/detection + platform selection | MPU/platform | Included | — | Separate from UNO Q detection; `Meadow.ArduinoVentunoQ` |
| Linux MPU platform identity/capabilities/guards | MPU/platform | Included | Refined by VENT-108 | `Device.Capabilities` reports Linux MPU only |
| Bridge transport + probe/status/lifecycle | MPU↔MCU | Included | — | Shared transport; VENTUNO-specific companion/protocol |
| Header digital GPIO `D0`–`D21` | STM32 MCU | Included (Bridge) | Conflict refinements as features are added | No Linux fallback; interrupts/bi-directional/counters not claimed unless implemented |
| ADC `A0`–`A5` | STM32 MCU | Included (Bridge) | — | Official 12-bit; verify raw range/reference |
| PWM `D3`/`D5`/`D6`/`D9`/`D10`/`D11` | STM32 MCU | Included (Bridge) | — | Verify frequency/resolution and SPI conflicts |
| Header SPI `D10`–`D13` | STM32 MCU | Included (Bridge) | — | Verify bus mapping and chunking limits |
| Header I2C `D20`/`D21` (`Wire`) | STM32 MCU | Included (Bridge) | — | Verify bus index |
| Qwiic I2C (`Wire1`/`I2C4`) | STM32 MCU | Included (Bridge) | — | Relay parity expects bus `1`, address `0x11` |
| MCU LED matrix 8×13 | STM32 MCU | Included (Bridge) | Brightness/grayscale via VENT-104 | Verify geometry/API/orientation |
| MCU DAC `DAC0`/`DAC1` on `A0`/`A1` | STM32 MCU | — | VENT-101 | Requires DAC abstraction/API design |
| MCU UART `D0`/`D1` (`Serial1`) | STM32 MCU | — | VENT-102 | Requires Bridge-backed serial contract |
| 4 MCU RGB LEDs (active-low) | STM32 MCU | — | VENT-103 | Bridge/companion, not Linux sysfs |
| Linux user button `GPIO 79` / `gpiochip2` | MPU Linux | — | VENT-105 | Verify chip/line/polarity |
| 40-pin HAT GPIO/I2C/SPI/UART | MPU Linux | — | VENT-106 | Enforce Bluetooth UART conflicts on pins 8/10/11/36 |
| CAN-FD via SocketCAN | MPU Linux | — | VENT-107 | Requires CAN abstraction/SocketCAN transport |
| Network capability validation | MPU Linux | Baseline only if verified in VENT-001 | VENT-108 | Wi-Fi 6/Bluetooth 5.3/2.5Gb Ethernet |
| OS-managed features/API documentation | MPU Linux/OS | — | VENT-109 | USB, display/audio/media, NVMe, services |
| Diagnostics/samples/deploy scripts/docs | Mixed | Included | Updated per feature | Generic parameters/placeholders only |

---

## 8. Cross-cutting test coverage requirements

- **Board/platform:** compatible/model matching, mismatch exceptions, NUL parsing, model fallback policy if any, `MeadowOS` selection of `ArduinoVentunoQ` vs `ArduinoUnoQ`, `Information.Model`, platform enum reporting.
- **Capabilities/Linux path:** Linux MPU capabilities, unsupported local I2C/SPI/analog/PWM exceptions before touching `/dev`, reserved router serial-node guards, no local fallback.
- **Bridge:** mock transport success/error/timeout/cancellation/disconnect/reconnect/concurrency, `meadow/ventunoq/v1/info` protocol mismatch, socket errors, `BridgeStatus` transitions and pin exposure.
- **Companion wrapper:** every RPC method success, local validation, chunking/completeness checks, application error code propagation, router missing-method `2`, RPClite error handling, timeout, disconnect.
- **Bridge-backed ports/buses:** digital output/input (pull modes), 12-bit ADC scaling boundaries, PWM pin/duty validation, SPI configure/transfer/chunking, I2C configure/write/read/exchange/chunking and bus validation, matrix begin/frame/clear/end and state machine.
- **V2 features:** DAC conversion/validation, UART framing/limits, RGB LED indexing/active-low mapping, matrix brightness/grayscale supported/unsupported paths, Linux user button polarity/pin lookup, HAT pin/bus/conflict validation, CAN/CAN-FD frame/filter/error lifecycle, network capability composition.
- **Deployment scripts:** missing-parameter failures (`-Device`, `-RemoteRoot`, `-ContainerImage`, sketch params unless `-SkipSketchDeploy`), optional `-User`/`-IdentityFile` behavior, `Assert-SingleQuoteSafe` rejection of single quotes/line breaks, generic placeholder/script documentation checks.

---

## 9. Hardware verification checklist (run on an actual VENTUNO Q, then sanitize records)

```bash
cat /proc/device-tree/model; echo
cat /proc/device-tree/compatible; echo
cat /etc/os-release
id
gpiodetect
gpioinfo
ls -l /sys/class/leds
systemctl status arduino-router --no-pager
ls -l /var/run/arduino-router.sock
ls -l /dev/tty* /dev/i2c-* /dev/spidev* 2>/dev/null
ls -l /sys/class/net
ip -details link
arduino-cli core list
arduino-cli board list
```

- [ ] Confirm exact board model/compatible tokens and that UNO Q detection does not match.
- [ ] Confirm router service/socket path/ownership/mode, approved socket access, and active router serial node; verify no code opens the serial node directly.
- [ ] Confirm companion FQBN/core version, build output, flashing/App Lab deployment flow, and startup order.
- [ ] Confirm Bridge probe returns `meadow/ventunoq/v1` and header pins are exposed only when available.
- [ ] Confirm header digital output/input, ADC 12-bit reading/scaling, PWM output, SPI loopback, header I2C and Qwiic behavior, full 64-byte/chunked transfers, and clear errors for invalid pins/buses/missing companion.
- [ ] Confirm matrix begin/frame/clear/end through the companion and record physical orientation/brightness/clear observations (or explicitly note lack of visual verification).
- [ ] Confirm unsupported local Linux I2C/SPI/analog/PWM paths throw before opening `/dev` nodes.
- [ ] Restore any modified board state after testing (outputs low/default, PWM stopped, matrix cleared/ended, companion/routers left in their expected state).

---

## 10. Risks, caveats, and open decisions

- **Unverified hardware assumptions:** exact FQBN/core version, device-tree compatible/model, router socket/service details, router-owned serial node, I2C controller set, PWM frequency/resolution, matrix library/API, RGB LED details, Linux button gpiochip/line mapping, HAT topology, CAN-FD interface, and App Lab/flashing conventions must be verified before implementation.
- **OS differences from UNO Q:** VENTUNO Q is Ubuntu-based per official docs, while UNO Q is Debian-based; user/group/permission/package paths and service names may differ.
- **Protocol isolation:** keep `meadow/ventunoq/v1` separate from `meadow/unoq/v1`; do not broaden UNO Q protocol or detection. Shared transport code must remain board-agnostic.
- **API prerequisites:** Meadow.Core currently has no DAC or CAN abstraction; confirm/extend the serial/UART contract for Bridge-backed MCU UART, and decide whether matrix brightness/grayscale and RGB LED APIs fit existing contracts or need approved additions.
- **Shared-code refactoring risk:** extracting generic Bridge/Linux infrastructure must not regress UNO Q or Raspberry Pi behavior; run the full existing test suite after each extraction.
- **Deployment assumptions:** do not copy UNO Q OpenOCD paths/offsets/loader names or App Lab assumptions to VENTUNO Q; discover and document the actual flow.
- **Physical verification limits:** RPC/register success does not prove physical relay contacts, LED matrix orientation/brightness/clear appearance, RGB LED visuals, DAC voltage, or CAN-FD bus behavior. Record visual/physical limitations explicitly until observed.
- **Conflicts and permissions:** enforce HAT/Bluetooth UART conflicts, SPI/PWM pin sharing on `D10`–`D13`, ADC/DAC sharing on `A0`/`A1`, socket/group permissions, and CAN-FD interface setup. Never work around permissions with insecure changes (for example `chmod 666` or world-writable sockets).
- **Open decisions:** exact public/platform class names, whether shared Bridge-status/lifecycle helpers should be extracted into generic Linux types, the UART/DAC/CAN API contracts, whether V1 exposes any Linux-owned pin/resource before V2, and the VENTUNO Q deployment tooling/placeholder names discovered in VENT-001.

---

## 11. Relevant files and references

### Existing UNO Q implementation (reference/model)

- `Source/implementations/linux/Meadow.Linux/Hardware/Platforms/Arduino Uno Q/` — platform, pinout, board detection, Bridge status, Bridge-backed ports/buses, LED support.
- `Source/implementations/linux/Meadow.Linux/Bridge/` — shared `ArduinoRouterClient`, `IBridgeTransport`, Bridge exceptions, and UNO Q companion wrapper.
- `Source/implementations/linux/companion/ArduinoUnoQMeadowBridge/` — UNO Q companion sketch, helper header, `sketch.yaml`, protocol/dependency documentation.
- `Source/implementations/linux/samples/ArduinoUnoQDiagnostics/`, `ArduinoUnoQLedMatrix/`, `ArduinoUnoQRelayMatrix/` — diagnostics, samples, deploy scripts, HTML how-to docs.
- `Source/implementations/linux/tests/Meadow.Linux.Unit.Tests/` — UNO Q platform, Bridge, companion, and mock-transport tests.
- `Source/implementations/linux/arduino-uno-q.md` — existing platform/capability documentation template.
- `Source/Meadow.Core/MeadowOS.cs` — platform selection switch.
- `Source/implementations/linux/Meadow.Linux/Linux.cs`, `LinuxDeviceInfo.cs`, `PlatformOS/LinuxPlatformOS.cs`, `gpiod/`, `Hardware/Communications/LinuxSerialPort.cs` — Linux base facilities and gpiod/serial infrastructure to reuse where verified.

### Proposed VENTUNO Q additions (names to confirm during VENT-001)

- `Source/implementations/linux/Meadow.Linux/Hardware/Platforms/Arduino Ventuno Q/` — VENTUNO Q platform, pinout, detection, Bridge status, ports/buses, Linux-owned resources.
- `Source/implementations/linux/Meadow.Linux/Bridge/ArduinoVentunoQCompanion.cs` — VENTUNO Q companion wrapper (`meadow/ventunoq/v1`).
- `Source/implementations/linux/companion/ArduinoVentunoQMeadowBridge/` — VENTUNO Q companion sketch, helper header, `sketch.yaml`, README.
- `Source/implementations/linux/samples/ArduinoVentunoQDiagnostics/` and sample projects — diagnostics/samples/deploy scripts/how-to docs.
- `Source/implementations/linux/tests/Meadow.Linux.Unit.Tests/` — VENTUNO Q unit/mock-transport tests.
- `Source/implementations/linux/arduino-ventuno-q.md` — sanitized platform facts, capability matrix, deployment/usage docs.

### References

- Arduino VENTUNO Q product documentation: <https://docs.arduino.cc/hardware/ventuno-q/> (verify current datasheet, pinout, user manual, App Lab, and ArduinoCore-zephyr VENTUNO Q variant/overlay pages before implementation).
- Arduino UNO Q documentation in this repository: `Source/implementations/linux/arduino-uno-q.md`.
- Arduino Router/Bridge and companion dependency details: `Source/implementations/linux/companion/ArduinoUnoQMeadowBridge/README.md` (use as a pattern, not as VENTUNO Q protocol truth).
