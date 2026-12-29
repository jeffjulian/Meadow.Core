# Meadow Linux on Arduino UNO Q

## Scope

The Arduino UNO Q has two processors: a QRB2210 MPU running Debian Linux and an
STM32U585 MCU running Arduino Core/Zephyr.

The `Meadow.ArduinoUnoQ` platform always exposes the resources owned by the Linux
MPU (six kernel LED channels, Wi-Fi, and the Linux OS). MCU-owned Arduino headers,
ADC, PWM, SPI, I2C, and the onboard LED matrix are **not** Linux pins or buses.
They are exposed only through the Arduino Bridge / MCU companion path
(`meadow/unoq/v1`) after `Initialize` or `TryInitializeBridge` verifies that
`arduino-router` and the companion sketch are available. Bridge failures never
fall back to Linux `gpiod`, `/dev/spidev*`, internal Linux I2C buses, or local
emulation, and `/dev/ttyHS1` is never opened directly.

## Capability matrix

| Resource | Support | Owner / notes |
| --- | --- | --- |
| `unoq:user-red1`, `unoq:user-green1`, `unoq:user-blue1` | Exposed to Linux MPU | Linux kernel LED class, RGB LED group 1 |
| `unoq:panic-red2`, `unoq:wlan-green2`, `unoq:bt-blue2` | Exposed to Linux MPU | Linux kernel LED class, RGB LED group 2 |
| `D0`–`D21`, header GPIO | Bridge-backed when available | STM32 MCU; exposed only when `BridgeStatus.IsAvailable`; digital input/output only (no interrupts, bi-directional ports, counters, or signal analyzer) |
| Header I2C (`D20`/`D21`) bus 0, Qwiic bus 1, optional `Wire2` bus 2 | Bridge-backed when available | STM32 MCU; requires companion sketch; no local `i2c-dev` fallback |
| Header SPI (`D10`–`D13`) bus 0 | Bridge-backed when available | STM32 MCU; 8-bit full-duplex transfers; no local spidev fallback |
| Analog `A0`–`A5` (logical pins 14–19) | Bridge-backed when available | STM32 MCU 14-bit ADC; requires companion sketch; no Linux IIO fallback |
| PWM | Bridge-backed when available | STM32 MCU; fixed 500 Hz period, 8-bit duty; supported pins listed below |
| LED matrix (8 × 13) | Bridge-backed when available | STM32 MCU; `matrix/begin`, `matrix/frame`, `matrix/clear`, `matrix/end` via companion sketch |
| MCU RGB LEDs | Not exposed | Not part of the companion protocol |
| Serial `/dev/ttyHS1` | Reserved | Owned by `arduino-router`; do not open directly |
| `/dev/i2c-0`, `/dev/i2c-1`, `/dev/i2c-2` | Reserved | Internal SoC buses, `root:i2c 0660` |
| `/dev/spidev0.0` | Reserved | Internal QUP bus, `root:root 0600` |
| `gpiochip1` LED lines and router lines | Reserved | Kernel consumers `unoq:*` and `arduino-router` |
| Wi-Fi | Available | Linux networking |
| Ethernet | Not available | Reported `hasEthernet: false` |
| Removable storage | Available | Reported `StorageCapabilities(true)` |

`Device.Capabilities` describes the Linux MPU path, not the full MCU-capable
UNO Q board. For example, `Capabilities.Analog.HasAdc` remains `false` even when
the Bridge makes `A0`–`A5` available. Use `BridgeStatus` for Arduino Bridge / MCU
companion availability.

## Onboard LEDs

The six onboard LED channels are kernel-owned and are controlled through sysfs:

```
/sys/class/leds/unoq:user-red1/brightness
/sys/class/leds/unoq:user-green1/brightness
/sys/class/leds/unoq:user-blue1/brightness
/sys/class/leds/unoq:panic-red2/brightness
/sys/class/leds/unoq:wlan-green2/brightness
/sys/class/leds/unoq:bt-blue2/brightness
```

- The pin properties are `Pins.UserRed1`, `Pins.UserGreen1`, `Pins.UserBlue1`,
  `Pins.PanicRed2`, `Pins.WlanGreen2`, and `Pins.BtBlue2`.
- `CreateDigitalOutputPort(pin)` returns a sysfs LED port. Creating the port
  does not write `brightness`: `initialState` is metadata only. Set `State` to
  apply a value; `State` reads `brightness != "0"` and writes `"1"` / `"0"`.
- On Arduino UNO Q, setting `State = false` first checks the LED's `trigger`
  file. If it has an active selected trigger (the bracketed entry, other than
  `none`), the port throws `InvalidOperationException` before writing
  `brightness`, naming the active trigger and trigger file path, because
  writing brightness `0` detaches an active kernel trigger (verified: writing
  `0` while `[default-on]` was selected changed the selection to `[none]`).
  The guard does not modify the trigger file; clear the trigger explicitly by
  writing `none` to it before turning the LED off. `State = true` is allowed
  (the trigger may still override brightness), and when the `trigger` file is
  missing normal brightness writes are preserved. This guard is specific to
  `ArduinoUnoQ.LedOutputPort`; base `LinuxLedOutputPort` / Raspberry Pi
  behavior is unchanged.
- `max_brightness` is `1` on the verified channels, so binary on/off is the
  only supported brightness control.
- LED files are `root:gpiod` with mode `0664`. The `arduino` user must be a
  member of the `gpiod` group; do not use `chmod 666`.
- Do **not** write to `gpiochip1` LED lines directly. The kernel has already
  claimed lines 39, 40, 41, 42, 47, and 60. The platform does not probe gpiod
  or sysfs GPIO for the UNO Q.
- An LED trigger (for example `panic`, `default-on`, `bluetooth-power`, or
  `rfkill*`) can override `brightness` writes, and writing brightness `0`
  while a trigger is active detaches the kernel trigger (writing `1` leaves
  the trigger active). The platform does not silently disable triggers:
  `ArduinoUnoQ.LedOutputPort.State = false` throws `InvalidOperationException`
  while an active trigger other than `none` is selected, and `State = true`
  remains allowed. Check `/sys/class/leds/unoq:*/trigger` if an LED does not
  follow writes directly, and clear a trigger explicitly only when intended.

## Board detection and validation

At startup the platform checks `/proc/device-tree/compatible`. When that value
is present and non-empty, it must contain the exact case-insensitive
NUL-separated token `arduino,imola`; near-miss or conflicting compatible values
are rejected even if the model matches. Only when `compatible` is absent or
empty does it fall back to `/proc/device-tree/model` containing `Arduino Uno Q`
or `Arduino UnoQ` (case-insensitive), because verified UNO Q firmware reports
`Arduino UnoQ` terminated by NUL. On any other hardware the `ArduinoUnoQ`
constructor fails early with a `PlatformNotSupportedException` describing the
detected values. `Information.Model` reports `Arduino Uno Q`, and the platform
reports `MeadowPlatform.EmbeddedLinux`.

The device-tree root defaults to `/proc/device-tree` and can be overridden with
`MEADOW_DEVICETREE_PATH`. Inside containers Docker masks `/sys/firmware`, so the
sample deploy scripts mount the host `/sys/firmware/devicetree/base` read-only at
`/run/meadow/device-tree` and set `MEADOW_DEVICETREE_PATH=/run/meadow/device-tree`.

## Arduino Bridge / MCU companion (Phase 2)

### Transport and protocol

The Linux-side Bridge client is `Meadow.Bridge.ArduinoRouterClient`. It connects
to the Arduino Router Unix domain socket at `/var/run/arduino-router.sock` and
speaks the router's MessagePack-RPC protocol:

- request: `[0, msgid, method, [args...]]`;
- response: `[1, msgid, error, result]`;
- notification: `[2, method, [args...]]`.

MessagePack objects are concatenated on the stream without length framing. The
client correlates concurrent calls by message ID, serializes outgoing writes,
uses timeouts and cancellation, fails pending calls on disconnect, and reconnects
lazily on the next call after a router restart. It never opens `/dev/ttyHS1`.

The router socket is typically `root:arduino-router` mode `0660`; the process must
have approved access to the socket (for example via group membership or service
permissions) or Bridge probing fails. A missing or unreachable socket surfaces as
`BridgeTransportException`, a timeout as `BridgeTimeoutException`, a malformed or
unexpected response as `BridgeProtocolException`, and an application-level router
or sketch error as `BridgeRpcException` with `Code`, `IsMethodNotAvailable`, and
`Method`. Router error code `2` means the called method is not available (for
example the companion sketch is missing, stopped, or did not register the method).

### Companion sketch

The MCU side is implemented by the companion sketch in
[`companion/ArduinoUnoQMeadowBridge/`](companion/ArduinoUnoQMeadowBridge/README.md).
It registers the fixed versioned protocol `meadow/unoq/v1` (16 RPC methods) with
`Bridge.provide(...)` and is compiled for `arduino:zephyr:unoq` with
`Arduino_RouterBridge 0.4.4`, `Arduino_RPClite >= 0.4.0`, `MsgPack 0.4.2`, and the
core-bundled `Arduino_LED_Matrix 0.1.3`.

Important constraints:

- The sketch request buffer is **256 bytes**
  (`RPCLITE_REQUEST_BUFFER_SIZE` / `BRIDGE_RPC_BUFFER_SIZE`). The generic client
  does not silently truncate or split payloads.
- SPI and I2C binary payloads are limited to **64 bytes per RPC call**. The
  `ArduinoUnoQCompanion` wrapper automatically chunks larger SPI/I2C transfers.
- `Bridge.provide` handlers run from the Bridge update thread; they never call
  back into `Bridge`, `Monitor`, or `Serial`. Handlers are intentionally
  short-lived and perform one MCU operation per call.
- The companion sketch README documents the complete method table, payload
  limits, deployment steps, startup order, and sketch application error codes
  (`1001`–`1009`) as well as RPClite codes (`0xFB`–`0xFF`).

### Bridge initialization and availability reporting

`Initialize(MeadowPlatform.EmbeddedLinux)` (used by `App<ArduinoUnoQ>` startup)
calls `TryInitializeBridge()` once. `TryInitializeBridge()` is synchronous and
performs a single `meadow/unoq/v1/info` probe with a two-second timeout through
the router socket. It can be called again later to retry after the router or
companion sketch is fixed.

`BridgeStatus` is an immutable snapshot published atomically by the platform:

- `State`: `NotInitialized`, `Unavailable`, or `Available`;
- `IsInitialized`: true once probing has been attempted;
- `IsAvailable`: true only when both the router socket and companion protocol are
  reachable and verified;
- `SocketPath`: the configured router socket path, when probing is enabled;
- `ProtocolVersion`: the verified `meadow/unoq/v1` version when available;
- `UnavailableReason`: an actionable reason when unavailable, otherwise `null`.

`BridgeCompanion` returns the verified `ArduinoUnoQCompanion` wrapper when
available, or `null` otherwise.

If probing fails (socket missing, permission denied, router not running, sketch
not registered, method not available, timeout, or an unexpected protocol version),
`Initialize` / `TryInitializeBridge` record `Unavailable` with the reason, leave
the pinout LED-only, return `false` without throwing for expected Bridge failures,
and never fall back to local Linux buses or GPIO. `GetPin("D13")` (and all other
header pins) then throws `KeyNotFoundException` with the availability reason in
the message. When Bridge support is available, `Pins.AllPins` contains 34 pins:
the six LED pins plus `D0`–`D21` and `A0`–`A5` (A0–A5 are aliases of D14–D19).
Header pins are `ArduinoUnoQ.BridgePin` instances with `LogicalPin`,
`IsAnalogCapable`, and `IsPwmCapable` metadata; they are never `LinuxFlexiPin` or
gpiod pins.

### Bridge-backed pins, ports, and buses

Every Bridge port operation is a synchronous MessagePack-RPC round trip over the
router socket. There is no implicit caching of external input values and no local
fallback. RPC failures propagate as `BridgeException` subtypes. Callers should
expect full round-trip latency per operation (configuration, writes, reads, and
transfers) and should use the wrapper/bus asynchronous APIs when they need
non-blocking behavior or cancellation.

#### Digital output

`CreateDigitalOutputPort(pin, initialState, outputType)` accepts only Bridge pins
and supports `OutputType.PushPull` only; other output types throw
`PlatformNotSupportedException`. Construction sends `digital/configure` (OUTPUT)
and `digital/write` with `initialState`. Setting `State` sends `digital/write`;
the getter returns the last confirmed written state without an RPC. If an RPC
fails ambiguously (for example a timeout after the MCU may have applied the
write), the cached getter remains the last confirmed value until the next
successful write; there is no readback fallback.

#### Digital input

`CreateDigitalInputPort(pin, resistorMode)` accepts only Bridge pins. Construction
sends `digital/configure`; `ResistorMode.InternalPullUp` selects `INPUT_PULLUP`,
`InternalPullDown` selects `INPUT_PULLDOWN`, and `Disabled` / external pull modes
configure a plain `INPUT`. Every `State` getter performs a synchronous
`digital/read` RPC and is not cached. Setting `Resistor` sends another
`digital/configure` RPC.

#### Analog input

`CreateAnalogInputPort` and `CreateAnalogInputArray` accept only analog-capable
Bridge pins `A0`–`A5` (logical pins 14–19). The MCU sketch configures the ADC for
14-bit resolution. Raw readings are validated to `0..16383` and converted with

```text
voltage = ReferenceVoltage.Volts * raw / 16383
```

The default reference voltage is 3.3 V and must be positive and finite. Each
sample is one `meadow/unoq/v1/analog/read` RPC round trip; the observable overload
supports `sampleCount` and `sampleInterval`. `BridgeAnalogInputArray.Refresh()`
performs a synchronous read for each constituent port. `StartUpdating` runs a
cancellation-aware background sampling loop, and `StopUpdating` cancels and
drains the active loop without allowing an old loop to clear new sampling state.
Out-of-range results produce `BridgeProtocolException`; RPC failures propagate
(or stop continuous sampling with a logged warning).

#### PWM

`CreatePwmPort(pin, frequency, dutyCycle, invert)` accepts only Bridge pins in
the PWM-capable set: `D2`, `D3`, `D5`, `D6`, `D7`, `D8`, `D9`, `D10`, `D11`,
`D12`, `D13`, `D20`, and `D21`. The UNO Q device tree fixes the MCU PWM period at
2 ms (**500 Hz**); any other requested frequency throws
`PlatformNotSupportedException`. Duty cycle accepts `0.0..1.0`, converted to an
8-bit value `0..255` rounded away from zero. `Start` sends `pwm/write` with the
current duty; `DutyCycle` / `Inverted` updates while running also send
`pwm/write`; `Stop` sends duty `0`. `State` is the cached running state and does
not perform an RPC. As with digital output, an ambiguous RPC failure leaves the
cached state at the last confirmed value until the next successful call.

#### SPI

`CreateSpiBus` exposes only header SPI bus `0` (SCK `D13`, MOSI `D11`, MISO
`D12`, SS `D10`). Pin overloads validate those capabilities and require 8 bits
per word. The bus constructor sends `spi/configure(bus 0, mode, speedHz)`; mode
must be 0..3 and speed must be positive and fit in a 32-bit hertz value.
Transfers are synchronous full-duplex RPC sequences; payloads larger than 64
bytes are automatically split into 64-byte calls, and chip-select output ports
are toggled around the transfer when supplied. An empty transfer still sends one
`spi/transfer` call so sketch bus/configuration validation runs. Zephyr clamps
the effective clock to at least 1 MHz and its `SPI.transfer` does not report
hardware error status, so use loopback or external checks to validate signal
integrity.

#### I2C

`CreateI2cBus` supports:

- bus `0`: header I2C (`Wire`, `D20` SDA / `D21` SCL);
- bus `1`: Qwiic (`Wire1`);
- bus `2`: optional third controller (`Wire2`, shared with A5/A4) when compiled
  in the sketch; otherwise the sketch returns `1007`.

Bus numbers outside `0..2` throw `PlatformNotSupportedException`. Pin overloads
require `D21` for clock and `D20` for data. Supported speeds are `Standard`
(100 kHz), `Fast` (400 kHz), and `FastPlus` (1 MHz); other speeds throw
`ArgumentOutOfRangeException` because Zephyr `Wire.setClock` silently falls back
to 100 kHz for them. Construction and `BusSpeed` changes send `i2c/configure`.
Reads, writes, and exchanges are synchronous RPC sequences, automatically
chunked at 64 bytes. The wrapper validates every returned read length and write
byte count and throws `BridgeProtocolException` on mismatch. When either side of
an exchange exceeds 64 bytes, the operation is split into write chunks followed
by read chunks; this split path is not equivalent to an atomic repeated-start
exchange. If the split path has `readLength == 0`, no `i2c/read` call is sent.
Disposing the bus makes further operations throw `ObjectDisposedException`.

#### LED matrix

The onboard 8 × 13 (104 LED) matrix is MCU-owned and is exposed only through the
companion wrapper's `MatrixBeginAsync` / `MatrixFrameAsync` / `MatrixClearAsync` /
`MatrixEndAsync` methods (and synchronous equivalents). See
[`samples/ArduinoUnoQLedMatrix/`](samples/ArduinoUnoQLedMatrix/README.md) for the
Wilderness Labs logo sample and [`companion/ArduinoUnoQMeadowBridge/README.md`](companion/ArduinoUnoQMeadowBridge/README.md)
for the packed 13-byte frame format and read/write examples. A second sample,
[`samples/ArduinoUnoQRelayMatrix/`](samples/ArduinoUnoQRelayMatrix/README.md),
cycles a Grove 4-Channel SPDT Relay on Qwiic I2C bus 1 (`Wire1`, verified at
`0x11` with firmware version `1`) through `FourChannelSpdtRelay` and displays the
active relay number (`1`-`4`) on the matrix; it binds the `2.5.0` relay driver's
core references to the repository's local `1.0.0.0` Meadow assemblies and has a
self-contained `howto/` guide.

Validation happens both locally and in the sketch:

- The .NET wrapper rejects frames that are not exactly 13 bytes with
  `ArgumentException`. It also tracks the local matrix session: `MatrixFrameAsync`
  / `MatrixClearAsync` (and synchronous equivalents) throw
  `InvalidOperationException` without sending an RPC if `MatrixBeginAsync` /
  `MatrixBegin` has not completed successfully on that wrapper instance. A
  successful `MatrixEndAsync` clears the local begun state, and a sketch-side
  `1006` (`Matrix error`) on frame/clear also clears the local begun state so the
  caller must call `begin` again.
- The sketch independently requires `matrix/begin` before `matrix/frame` or
  `matrix/clear`, returning application error `1006` otherwise, and rejects any
  frame length other than 13 bytes with `1002`. It returns `1009` if Bridge setup
  did not complete. Errors from the router or sketch propagate unchanged as
  `BridgeRpcException`; missing methods surface as router error code `2`
  (`IsMethodNotAvailable == true`).

A 13-byte frame plus envelope fits inside the 256-byte sketch request buffer in
one call. The frame format and logical 8-row × 13-column orientation are fixed by
the protocol; physical panel orientation (including the top-left `L` test pattern
and Wilderness Labs logo), observed brightness, and clear behavior were visually
verified on `UNOQ02`. Other mounting configurations can re-run the orientation
test pattern as documented in the sample README.

### Unsupported APIs and rejection rules

- Serial port creation for any name resolving to `/dev/ttyHS1` throws
  `PlatformNotSupportedException`, and serial discovery filters `ttyHS1` out.
- General Linux GPIO and all non-LED/non-Bridge pins remain unsupported on the
  Linux MPU. LED pins remain output-only and are rejected by input, interrupt,
  bi-directional, counter, signal analyzer, PWM, and bus APIs.
- When Bridge support is unavailable, `GetPin` for header names throws
  `KeyNotFoundException` with the Bridge status/reason, and Bridge-dependent APIs
  (`CreateI2cBus`, `CreateSpiBus`, analog input, PWM, Bridge digital input) throw
  a clear `PlatformNotSupportedException` stating that the resource requires the
  Arduino Bridge / MCU sketch; no local bus or GPIO fallback is attempted.
- When Bridge support is available, Bridge pins support only the operations
  listed above. Interrupts, bi-directional ports, counters, and digital signal
  analyzers remain unsupported on Bridge pins and throw
  `PlatformNotSupportedException`; poll a Bridge digital input port instead.

## Voltage-domain caveat

MPU SoC GPIO on JMISC is 1.8 V and interface-dedicated; Arduino UNO headers are
3.3 V MCU GPIO. They are not electrically or logically interchangeable. Do not
connect 3.3 V or 5 V header signals directly to MPU SoC GPIO.

## Hardware diagnostics

Run `samples/ArduinoUnoQDiagnostics` as a user with access to the UNO Q device
files and (when verifying Bridge) the Arduino Router socket. It logs
`Information.Model`, `Information.OSVersion`, `Information.Platform`, detected
board identity from `<device-tree>/compatible` and `<device-tree>/model`
(`/proc/device-tree` by default, or `MEADOW_DEVICETREE_PATH` when set),
`Device.Capabilities`, the pin count, and the complete `BridgeStatus` (`State`,
initialized/available flags, socket path, protocol version, unavailable reason,
and companion availability).

LED diagnostics print `/sys/class/leds/<pin.Name>/max_brightness` and `trigger`
for all six LEDs, parse the selected active trigger from the bracketed sysfs
entry, warn when a trigger other than `none` is active without changing trigger
state, skip toggling LEDs with active triggers, and verify on/off `State` readback
for the remaining LEDs.

After the LED checks, the diagnostics sample verifies that common unsupported
APIs still fail cleanly (general GPIO, LED input/interrupt/analog/PWM, LED-pin bus
overloads, and reserved `/dev/ttyHS1` serial access). It then branches on Bridge
availability:

- **Bridge unavailable:** verifies `GetPin("D13")` throws `KeyNotFoundException`
  and that default/bus-number I2C and SPI creation fail with
  `PlatformNotSupportedException`, demonstrating that no local fallback exists.
- **Bridge available:** verifies `GetPin("D13")` and `GetPin("A0")` return
  `ArduinoUnoQ.BridgePin` instances with the expected logical pins/capabilities
  and that 34 pins are exposed, and verifies that Bridge interrupts,
  bi-directional ports, counters, signal analyzers, non-analog Bridge pins,
  unsupported I2C/SPI buses, and non-PWM pins still fail cleanly.
