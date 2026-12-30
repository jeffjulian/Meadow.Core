# Arduino VENTUNO Q companion sketch (`meadow/ventunoq/v1`)

This folder contains the VENTUNO Q MCU-side companion sketch for the Meadow Arduino VENTUNO Q Bridge:

- Sketch: [`ArduinoVentunoQMeadowBridge.ino`](ArduinoVentunoQMeadowBridge.ino)
- Sketch helper header: [`MeadowBridgeSupport.h`](MeadowBridgeSupport.h)
- Arduino CLI project profile: [`sketch.yaml`](sketch.yaml)
- Board target: `arduino:zephyr:ventunoq` (`arduino:zephyr` core 1.1.0)
- RPC namespace/version: `meadow/ventunoq/v1`

The sketch registers every operation with `Bridge.provide(...)` in `setup()`. The Linux-side Meadow Bridge client calls these methods through `arduino-router`; the MPU never directly owns the STM32 header pins or buses and must not silently fall back to Linux GPIO/I2C/SPI when the sketch or method is unavailable.

## Hardware, firmware, and dependencies

| Component | Version | Notes |
| --- | --- | --- |
| Board/core | `arduino:zephyr:ventunoq` (`arduino:zephyr` 1.1.0) | VENTUNO Q STM32H5F5 MCU core; provides `Arduino_LED_Matrix` and the Zephyr Arduino APIs |
| `Arduino_RouterBridge` | **0.4.4** | Provides `Bridge`, `Bridge.begin()`, `Bridge.provide()`, and the 256-byte RPC request path |
| `Arduino_RPClite` | **0.4.0 or newer required** | The sketch uses `RpcResponseWrapper<T>` and `throw_err(...)`. Installed **0.3.1 lacks `RpcResponseWrapper<T>` and will not compile this sketch**; 0.4.0 was used for verification and contains the required API. |
| `MsgPack` | **0.4.2** | MessagePack serialization/types used by RPClite (`MsgPack::bin_t`, `MsgPack::str_t`) |
| `Arduino_LED_Matrix` | **0.1.3** (built into the `arduino:zephyr` core) | Header lives in the core's `libraries/Arduino_LED_Matrix`; it is not a separate user library and is therefore not listed in `sketch.yaml` |
| Transitive libraries for the pinned profile | `ArxContainer` 0.7.0, `ArxTypeTraits` 0.3.2, `DebugLog` 0.8.4 | Pulled in by `MsgPack`/RPClite; no direct sketch usage, pinned in `sketch.yaml` for profile builds |

> **RPClite version note:** the originally requested dependency baseline was `Arduino_RouterBridge 0.4.4`, `Arduino_RPClite 0.3.1`, `MsgPack 0.4.2`, and built-in `Arduino_LED_Matrix 0.1.3`. However, 0.3.1's `wrapper.h` only supports plain/void return values. This sketch requires the application-error wrapper, so use `Arduino_RPClite >= 0.4.0` (for example, upgrade it in Library Manager or with `arduino-cli lib install "Arduino_RPClite@0.4.0"` or newer). If the build fails with `'RpcResponseWrapper' was not declared`, the compiler selected 0.3.1.

## Build and deployment

### Sketch location

The source of truth in this repository is:

```text
Source/implementations/linux/companion/ArduinoVentunoQMeadowBridge/
  ArduinoVentunoQMeadowBridge.ino
  MeadowBridgeSupport.h
  sketch.yaml
  README.md
```

The sketch folder name and `.ino` name match, as required by Arduino build tools.

### `sketch.yaml` project profile

`sketch.yaml` is an Arduino CLI sketch project file (Arduino CLI 1.6.0 format) with a `default` profile and `default_profile: default`. It pins:

- board FQBN: `arduino:zephyr:ventunoq`
- platform: `arduino:zephyr (1.1.0)`
- direct libraries: `Arduino_RouterBridge (0.4.4)`, `Arduino_RPClite (0.4.0)`, `MsgPack (0.4.2)`
- transitive libraries required by `MsgPack`/RPClite (listed explicitly because profile builds isolate libraries): `DebugLog (0.8.4)`, `ArxContainer (0.7.0)`, `ArxTypeTraits (0.3.2)`

`Arduino_LED_Matrix` 0.1.3 is **bundled with the `arduino:zephyr` core** and must not be listed as a user library. With a profile-based build, Arduino CLI resolves the profile's platform/libraries in an isolated cache instead of using globally installed ones.

### Compile

Compile using the project profile (recommended; this pins the platform and libraries from `sketch.yaml`):

```bash
arduino-cli compile --profile default \
  Source/implementations/linux/companion/ArduinoVentunoQMeadowBridge
```

`--profile default` can also be omitted because `sketch.yaml` sets `default_profile: default`. Alternatively, compile against the globally installed VENTUNO Q Zephyr core and libraries:

```bash
arduino-cli compile --fqbn arduino:zephyr:ventunoq \
  Source/implementations/linux/companion/ArduinoVentunoQMeadowBridge
```

The `--fqbn` form does not use the profile's pinned library versions; make sure the globally installed libraries match the table above (in particular RPClite >= 0.4.0).

### Deployment

Deploy the sketch in one of two ways:

- **As an Arduino App sketch:** create or open an app and place this sketch as its main sketch (for example `sketch/sketch.ino`), with `sketch/sketch.yaml` using the same profile content as [`sketch.yaml`](sketch.yaml). Deploy/start the app through Arduino App tooling (for example Arduino App Lab or `arduino-app-cli`) or the IDE.
- **Standalone upload:** upload the compiled sketch with the Arduino IDE or `arduino-cli` using the VENTUNO Q board and the appropriate port.

Do not use the Arduino Serial Monitor as an application data channel. Do not flash or restart a running router/service merely to run a compile check.

The sketch must be deployed and running, with `setup()` having completed `Bridge.provide(...)` registration, before the Meadow platform Bridge probe or any RPC call can succeed. Otherwise Arduino Router returns error code `2` (`method ... not available`), which surfaces on the .NET side as `BridgeRpcException.IsMethodNotAvailable`; there is no fallback path. See [Startup order and failure semantics](#startup-order-and-failure-semantics) below.

**Live verification status (2026-12-28 V1; 2026-12-29 V2):** the V1 sketch compiled on a VENTUNO Q with `arduino-cli compile --profile default --build-path <remote-root>/sketch-build`, flashed through OpenOCD using the installed `flash_sketch.cfg` at `0x8100000`, and served live `meadow/ventunoq/v1/info` plus `matrix/begin`, `matrix/frame`, `matrix/clear`, and `matrix/end` RPCs from the LED matrix sample with exit code 0 (logo and corner/orientation frames). The diagnostics sample completed on hardware (`Diagnostics complete.`), and a live V1 parity harness exercised all 16 V1 methods: `info`, `digital/configure|write|read`, `analog/read`, `pwm/write`, `spi/configure|transfer`, `i2c/configure`, `matrix/*`, and error paths passed. The initial V1 live failures were relay I2C calls on Qwiic bus `1` at `0x11` (`i2c/read`, `i2c/write`, `i2c/exchange` all returned `1005`; address scans found zero ACK addresses), but after physically reseating the Qwiic cable on 2026-12-30 the bus `1` scan found `0x11`, firmware register `0x13` returned `1`, register `0x10` writes succeeded, and the relay + matrix sample cycled relays `1`-`4` with observed relay switching and matrix digits `1`-`4`. Live router behavior was also verified: missing method code `2`, malformed call `0xFD` (253), a 300-byte request rejected by the router with code `6` (`message size exceeds the limit`), and `info` succeeding afterward.

The V2 sketch (**26 methods total**: 16 V1 + 10 V2) compiled on the board with `arduino-cli compile --profile default --build-path <remote-root>/sketch-build` (latest 150,900 bytes flash / 14%, 57,368 bytes RAM / 21% after the 7-bit UART parity-mask fix) and flashed cleanly via OpenOCD `flash_sketch.cfg`. A live V2 probe preserved V1 `info`/`analog/read` and verified: DAC valid logical pins `14`/`15` -> `true`, invalid pin `13` -> `1001`, raw `4096`/`-1` -> `1002`, ADC readback tracking the DAC sweep on `A0`/`A1` (raw `0` -> ~`26`, `4095` -> `4055`, reset `0` -> `26`); UART before configure -> `1011`, invalid framing -> `1002`, `115200 8N1` configure -> `true`, empty write -> `0`, `abc` write -> `3`, 65-byte write -> `1002`, `available` -> `0`, short read -> empty, read `65` -> `1002`, `clear`/`close` -> `true`, post-close write -> `1011`, `9600 7E2` configure/close -> `true`; with D0↔D1 jumpered, UART loopback passed 11/11 for `115200 8N1` (34 bytes), 100-byte chunked, and `9600 7E2` (8 bytes) after masking the STM32/Zephyr 7-bit parity bit in bit 7; SPI bus 0 at 1 MHz with D11↔D12 jumpered passed 2/2 loopback checks (4-byte `rx=A55A0180`, 80-byte chunked matched); McLed valid `(0,0,true)`/`(3,2,false)` -> `true`, invalid index/channel -> `1002`; matrix grayscale bits/frame (including a 104-zero clear frame)/end, binary frame/clear, invalid lengths/levels, and pre-begin/post-end `1006` paths. A 2026-12-30 live visual sweep observed all four McLed RGB LEDs cycle red/green/blue one channel at a time then all off, and the matrix showed a uniform blue binary all-on frame, a visible 3-bit grayscale-ramp gradient, and an unlit panel after clear/end. DAC calibrated voltage, matrix orientation direction/intensity linearity, McLed brightness/PWM/boot state, and external relay contact continuity remain hardware-open. The Qwiic relay I2C path, firmware read, relay cycling, and matrix digits `1`-`4` are live-verified after reseating the Qwiic cable on 2026-12-30. MCU flash/reset recovery via OpenOCD `flash_sketch.cfg` was verified with a subsequent `--info` returning `meadow/ventunoq/v1`.

### Startup order and failure semantics

1. `arduino-router` must be running on the Linux MPU before the sketch starts. `/dev/ttySTM0` is owned by `arduino-router`; the sketch and Meadow Bridge communicate through the router/Bridge path, not by opening `/dev/ttySTM0` or using `Serial` for application I/O.
2. The MCU sketch runs `setup()`:
   - sets `analogReadResolution(12)` and `analogWriteResolution(8)`;
   - calls `Bridge.begin()` (which resets the bridge and notifies `$/setMaxMsgSize` with the 256-byte sketch buffer);
   - registers all 26 RPC methods (16 V1 + 10 V2) with `Bridge.provide(...)`;
   - sets the internal ready flag only after all registrations succeed.
3. Only after the router and sketch are running and the methods are registered should the Meadow `.NET` platform initialize its Bridge client and issue RPC calls.
4. `loop()` is intentionally idle (yields); `Arduino_RouterBridge` serves incoming RPCs from its background update thread.

Failure behavior:

- If `Bridge.begin()` returns `false`, setup halts in `haltForever()` before any handler is registered. No handlers are run.
- If any `Bridge.provide(...)` returns `false`, setup halts and leaves handlers inactive. Any reachable handler returns application error `1009` (`Bridge setup did not complete`).
- Missing sketch, stopped/crashed sketch, or a method that was never registered produces **Arduino Router error code `2`** (`method ... not available`); on the .NET side this is `BridgeRpcException.IsMethodNotAvailable`. There is **no silent fallback** to Linux `gpiod`, `/dev/spidev*`, internal I2C, or any local emulation.
- A missing/unavailable router socket produces a transport failure (`BridgeTransportException`); an unresponsive call produces `BridgeTimeoutException`; malformed parameter counts/types produce RPClite `MALFORMED_CALL_ERR` (`0xFD`); malformed MessagePack produces `PARSING_ERR` (`0xFC`).
- Handlers only call MCU core APIs and never call back into `Bridge` (`call`, `notify`, `update`, or `provide` from inside a handler can deadlock the MCU/CPU IPC path). Handlers do not use `Serial` or `Monitor`.

## RPC schema and payload limits

All calls are MessagePack-RPC calls with positional parameters in the order shown. Parameters must have exactly the listed count and MessagePack types; RPCLite checks arity/type before invoking the handler. A successful `RpcResponseWrapper<T>` leaves the error code at `0` (`NO_ERR`) and returns the result value; application failures return a nonzero error code and traceback message via `throw_err(code, message)` (error code `0` is never used for an error).

Sketch-side buffer limit:

- `Bridge.update()` uses `RPCRequest<BRIDGE_RPC_BUFFER_SIZE>`, where `BRIDGE_RPC_BUFFER_SIZE = DEFAULT_RPC_BUFFER_SIZE = RPCLITE_REQUEST_BUFFER_SIZE = 256` bytes (`RPCLITE_DECODER_BUFFER_SIZE` is 1024, divided by 4 for the request buffer), and `Bridge.begin()` notifies `$/setMaxMsgSize` with 256.
- Keep every request/response envelope within 256 bytes. Binary transfer payloads are capped at **64 bytes per call** so envelope overhead remains inside the limit.
- Larger SPI/I2C/UART transfers must be split into multiple calls by the caller (chunking). A payload over 64 bytes is rejected with application error `1002`; the sketch does not allocate large dynamic buffers.
- The binary LED matrix frame is a fixed **13 bytes** (104 bits; upper bits of the fourth 32-bit word are zero). The grayscale matrix frame is a fixed **104 bytes** (one level per pixel; each byte `<= (1 << bits) - 1`), which still fits inside the 256-byte RPC request envelope.
- **Live limit evidence (2026-12-28/29):** a raw 65-byte `spi/transfer` call was rejected by the sketch with error `1002` (`SPI transfer exceeds 64-byte limit; split into chunks`), while the .NET wrapper's chunked 65-byte transfer succeeded. Live V2 probes rejected a 65-byte `uart/write` and `uart/read` length `65` with `1002`, and accepted the 104-byte `matrix/grayscale-frame`. A 300-byte request to `meadow/ventunoq/v1/spi/transfer` was rejected by Arduino Router with code `6` (`message size exceeds the limit`), and a subsequent `info` call still returned `meadow/ventunoq/v1`.

### Method table

| RPC method | Parameters | Success result | Summary |
| --- | --- | --- | --- |
| `meadow/ventunoq/v1/info` | none | string `"meadow/ventunoq/v1"` | Returns the protocol namespace/version string |
| `meadow/ventunoq/v1/digital/configure` | `int pin`, `int mode` | `bool` | Configures a header digital pin; mode `0=INPUT`, `1=OUTPUT`, `2=INPUT_PULLUP`, `3=INPUT_PULLDOWN` using `pinMode` |
| `meadow/ventunoq/v1/digital/write` | `int pin`, `bool state` | `bool` | Writes `HIGH`/`LOW` with `digitalWrite` |
| `meadow/ventunoq/v1/digital/read` | `int pin` | `bool` | Reads pin level with `digitalRead` (`HIGH` -> `true`) |
| `meadow/ventunoq/v1/analog/read` | `int pin` | `int` | Raw 12-bit ADC reading for logical pins `14..19` (`A0..A5`) |
| `meadow/ventunoq/v1/pwm/write` | `int pin`, `int duty` | `bool` | Writes 8-bit PWM duty (`0..255`) on a PWM-capable pin only |
| `meadow/ventunoq/v1/spi/configure` | `int bus`, `int mode`, `int speedHz` | `bool` | Configures bus `0`; mode `0..3`; `speedHz > 0`; calls `SPI.begin()` and remembers mode/speed |
| `meadow/ventunoq/v1/spi/transfer` | `int bus`, `bin tx` | `bin rx` | Full-duplex transfer on configured bus `0`; `tx`/`rx` up to 64 bytes |
| `meadow/ventunoq/v1/i2c/configure` | `int bus`, `int speedHz` | `bool` | Calls `begin()` and `setClock(speedHz)` on supported bus; `speedHz > 0` |
| `meadow/ventunoq/v1/i2c/write` | `int bus`, `int address`, `bin data` | `int` | Writes up to 64 bytes to a 7-bit address `0..127`; returns bytes written |
| `meadow/ventunoq/v1/i2c/read` | `int bus`, `int address`, `int length` | `bin data` | Reads `0..64` bytes from a 7-bit address `0..127` |
| `meadow/ventunoq/v1/i2c/exchange` | `int bus`, `int address`, `bin writeData`, `int readLength` | `bin data` | Writes `writeData` (up to 64 bytes) then reads `readLength` (0..64) bytes |
| `meadow/ventunoq/v1/matrix/begin` | none | `bool` | Calls `matrixBegin()`, tracks the begun state, and resets grayscale bits to `0` |
| `meadow/ventunoq/v1/matrix/frame` | `bin frame` | `bool` | Requires begun matrix and exactly 13 bytes; writes packed frame with `matrixWrite` |
| `meadow/ventunoq/v1/matrix/clear` | none | `bool` | Requires begun matrix; writes an all-zero 13-byte frame with `matrixWrite` |
| `meadow/ventunoq/v1/matrix/end` | none | `bool` | Calls `matrixEnd()`, clears the begun state, and resets grayscale bits to `0` |
| `meadow/ventunoq/v1/matrix/grayscale-bits` | `int bits` | `bool` | Requires begun matrix; validates `1..3` bits and calls `matrixSetGrayscaleBits()` |
| `meadow/ventunoq/v1/matrix/grayscale-frame` | `bin frame` | `bool` | Requires begun matrix + configured grayscale bits and exactly 104 bytes; each byte must be `<= (1 << bits) - 1`; calls `matrixGrayscaleWrite()` |
| `meadow/ventunoq/v1/dac/write` | `int pin`, `int rawValue` | `bool` | Writes a 12-bit raw value (`0..4095`) to `DAC0` (logical pin `14`/`A0`) or `DAC1` (logical pin `15`/`A1`); returns `1010` if DAC support is not enabled |
| `meadow/ventunoq/v1/uart/configure` | `int baudRate`, `int dataBits`, `int parity`, `int stopBits` | `bool` | Configures MCU `Serial1` (`D0`/`D1`); baud `1..4,000,000`, data bits `5..8`, parity `0=None/1=Odd/2=Even`, stop bits `1`/`2`; calls `Serial1.begin(baud, config)` |
| `meadow/ventunoq/v1/uart/write` | `bin data` | `int` | Writes up to 64 bytes to configured `Serial1`, flushes, and returns bytes written; empty payload returns `0` |
| `meadow/ventunoq/v1/uart/read` | `int length` | `bin data` | Reads up to `length` (`0..64`) currently available bytes non-blocking from configured `Serial1`; returns fewer/empty when unavailable |
| `meadow/ventunoq/v1/uart/available` | none | `int` | Returns `Serial1.available()` for a configured UART |
| `meadow/ventunoq/v1/uart/clear` | none | `bool` | Drains currently available `Serial1` RX bytes and returns `true` |
| `meadow/ventunoq/v1/uart/close` | none | `bool` | Calls `Serial1.end()` if configured, clears the configured state, and returns `true` (idempotent) |
| `meadow/ventunoq/v1/mcled/write` | `int ledIndex`, `int channel`, `bool on` | `bool` | Drives one channel (`ledIndex 0..3`, `channel 0=red/1=green/2=blue`) of the four active-low MCU RGB LEDs (`on=true` drives pin LOW) |

### Detailed semantics

#### Digital I/O

- Logical header pins are `0..21` (`D0..D21`), with `A0..A5` mapped to logical pins `14..19`, `D20 = 20`, and `D21 = 21`. Internal LED/matrix GPIO indexes beyond 21 are not exposed over RPC.
- `digital/configure` maps mode values as above; invalid mode returns `1002`; invalid pin returns `1001`.
- `digital/write` and `digital/read` accept the same header pin range. Callers should configure the direction first. Success returns `true`; reads return `true` for `HIGH`.
- Pin function conflicts still apply: for example, SPI uses D10–D13, header I2C uses D20 SCL / D21 SDA, and the third I2C bus (`Wire2` / i2c2) uses PF1 SCL / PF0 SDA.

#### Analog input

- `analog/read` accepts only logical pins `14..19` (`A0..A5`); other pins return `1001`.
- `setup()` calls `analogReadResolution(12)`, so successful raw readings are in the 12-bit range (`0..4095`) as produced by the core's `analogRead`.
- If `analogRead` returns a negative error from the core, the sketch returns application error `1008` (`Analog read error`).

#### PWM

- `setup()` calls `analogWriteResolution(8)`.
- Accepted duty range is `0..255`; out-of-range duty returns `1002`.
- Only these VENTUNO Q header pins are accepted as PWM-capable, matching the verified VENTUNO Q variant overlay: **`D3, D5, D6, D9, D11`**. Every other header pin returns application error `1003` (`not PWM-capable`). The sketch validates this list before calling `analogWrite`, so it never falls back to plain `digitalWrite` on a non-PWM pin.
- The VENTUNO Q device tree defines these PWM channels at a fixed **500 Hz** period; the RPC does not change frequency. `D6` (`pwm8 ch4`) is complementary to `PB2`, and `D11` shares `PB15`/MOSI. The official VENTUNO Q pin table also mentions `D10`, but the installed overlay has no `D10` PWM channel and instead lists `PC6`/`PG2` (which overlap MCU LED pins); `D10` is rejected explicitly until that discrepancy is reconciled on hardware.

#### DAC

- `dac/write(pin, rawValue)` accepts only logical pins `14` (`DAC0`/`A0`) and `15` (`DAC1`/`A1`); other pins return `1001`. Raw values must be `0..4095` (12-bit) or the sketch returns `1002`.
- When `CONFIG_DAC` is enabled, the handler temporarily selects `analogWriteResolution(12)`, calls `analogWrite(dacPins(pin - 14), rawValue)`, and restores `analogWriteResolution(8)` for PWM; it returns `true`. If the core build does not enable DAC, it returns `1010` (`DAC hardware is not enabled in this VENTUNO Q core build`).
- Live probe: pins 14/15 true, pin 13 `1001`, raw 4096/-1 `1002`, and ADC readback on `A0`/`A1` tracked the sweep (`0` -> ~`26`, `4095` -> `4055`, reset -> `26`). Calibrated output voltage/DMM tolerance is unverified; the .NET wrapper's nominal reference is 3.3 V (`DacRawToVoltage`/`DacVoltageToRaw`, 12-bit full scale, finite positive reference validation, rounding `AwayFromZero`).

#### MCU UART (`Serial1` on `D0`/`D1`)

- `uart/configure(baudRate, dataBits, parity, stopBits)` validates baud `1..4,000,000`, data bits `5..8`, stop bits `1`/`2`, and parity `0=None`, `1=Odd`, `2=Even` (other parity values return `1002`; Zephyr would otherwise map unknown parity to none). It calls `Serial1.begin(baud, config)`, stores a data-width mask (`(1 << dataBits) - 1`), and marks the UART configured.
- All other `uart/*` methods require the UART to have been configured; otherwise they return `1011` (`MCU UART Serial1 is not configured; call uart/configure first`). `uart/write(data)` accepts up to 64 bytes (`1002` over limit), returns `0` for an empty payload without writing, otherwise calls `Serial1.write`, verifies all bytes were written (`1011` on short write), calls `Serial1.flush()`, and returns the byte count. `uart/read(length)` validates `0..64`, allocates `length`, reads while bytes are available via non-blocking `Serial1.read()` (stopping on `-1`), masks each byte to the configured data width (STM32/Zephyr can expose the parity bit in bit 7 for 7-bit frames with parity enabled), and returns the shortened byte array. `uart/available()` returns `Serial1.available()`. `uart/clear()` drains available bytes and returns `true`. `uart/close()` calls `Serial1.end()` if configured, clears the configured flag, and returns `true` (idempotent). The .NET wrapper chunks writes/reads at 64 bytes, sends one write call for an empty payload (expecting `0`), sends one read call for length `0` (expecting empty), and rejects mismatched/malformed counts with `BridgeProtocolException`/validation errors.
- Live probe: unconfigured -> `1011`, invalid framing -> `1002`, `115200 8N1` configure -> `true`, empty write -> `0`, `abc` -> `3`, 65-byte write -> `1002`, `available` -> `0`, short read -> empty, read 65 -> `1002`, `clear`/`close` -> `true`, post-close write -> `1011`, `9600 7E2` configure/close -> `true`. With D0↔D1 jumpered (2026-12-30), loopback passed 11/11 for `115200 8N1` (34-byte payload), a 100-byte chunked payload, and `9600 7E2` (8-byte payload); the initial `7E2` run returned parity in bit 7 (`0x37`→`0xB7`, `0x45`→`0xC5`, `0x32`→`0xB2`), and masking to the configured data width fixed it. No `/dev/tty*` fallback exists.

#### MCU RGB LEDs (`mcled/write`)

- `mcled/write(ledIndex, channel, on)` validates `ledIndex` `0..3` and `channel` `0=red`, `1=green`, `2=blue` (`1002` otherwise). It maps to the variant's `LED1_R`..`LED4_B` pins, sets `pinMode(pin, OUTPUT)`, and drives active-low: `digitalWrite(pin, on ? LOW : HIGH)`, returning `true`. If the mapping is unavailable it returns `1012`.
- Live probe: `(0,0,true)` and `(3,2,false)` returned `true`; invalid index/channel returned `1002`. A 2026-12-30 slow visual sweep (one channel at a time, 2.5 s hold) observed all four RGB LEDs cycle red, green, and blue individually then all off, confirming illumination, color/group ordering, and active-low on/off behavior. Brightness/PWM capability and boot state remain unverified. Never falls back to Linux LED sysfs/gpiod.

#### SPI

- Only bus `0` is supported: the header SPI instance `SPI` (`spi2`) with `D13` SCK (`PB13`), `D11` MOSI (`PB15`), `D12` MISO (`PB14`), and `D10` SS (`PB12`). The VENTUNO Q device tree also has `SPI1` (`spi3`: SCK `PC10`, MISO `PF14`, MOSI `PC12`, NSS `PA15`), but it is not exposed in the parity protocol.
- `spi/configure(bus, mode, speedHz)` validates `bus == 0` (else `1007`), `mode` in `0..3` and `speedHz > 0` (else `1002`), calls `SPI.begin()`, and remembers the mode and speed for later transfers.
- `spi/transfer(bus, tx)` validates bus (`1007`), size `<= 64` (`1002`), and that bus `0` was configured (`1004`). It calls:
  ```cpp
  SPI.beginTransaction(SPISettings(gSpiSpeedHz, MSBFIRST, gSpiMode));
  SPI.transfer(tx.data(), tx.size());
  SPI.endTransaction();
  ```
  The buffer is transferred full-duplex in place and returned as the received bytes. An empty `tx` still validates bus, size, and configured state and returns an empty binary result without starting a transaction. The .NET wrapper also sends this empty `spi/transfer` call so sketch-side bus/configuration errors are surfaced instead of bypassed locally.
- Zephyr core caveats: `SPISettings`/`beginTransaction` clamps the effective clock to at least `SPI_MIN_CLOCK_FREQUENCY` (1 MHz on this core) and the core's `transfer(void*, size_t)` discards the return value of `spi_transceive`. Therefore a transfer returning bytes does **not** report hardware/SPI errors; validate with loopback or external protocol checks.

#### I2C

- Bus mapping:
  - bus `0` = `Wire` — header I2C (`i2c4`), `D20` SCL (`PH11`) / `D21` SDA (`PH12`);
  - bus `1` = `Wire1` — Qwiic I2C (`i2c3`), `PA8` SCL / `PC9` SDA;
  - bus `2` = `Wire2` — third controller (`i2c2`), `PF1` SCL / `PF0` SDA. The VENTUNO Q overlay has three I2C controllers, so `WIRE_HOWMANY == 3` and `Wire2` compiles; if built for a variant with fewer controllers, bus `2` returns `1007`.
- `i2c/configure(bus, speedHz)` validates a supported bus (`1007`) and `speedHz > 0` (`1002`), then calls `begin()` and `setClock(speedHz)`. The Zephyr `Wire` core recognizes 100000, 400000, and 1000000 Hz; other positive values fall back to standard-mode (100 kHz) in `setClock`.
- `i2c/write`, `i2c/read`, and `i2c/exchange` require the target bus to have been configured first; otherwise they return `1005` (`I2C error`).
- Addresses are 7-bit values `0..127`; out-of-range addresses return `1002`.
- `i2c/write(bus, address, data)` accepts `0..64` data bytes. It calls `beginTransmission(address)`, `write(...)`, and `endTransmission(true)`; a short internal buffer write or non-zero `endTransmission` result returns `1005`. It returns the number of bytes written as `int`. The .NET wrapper validates that this count equals the transmitted payload length (or `0` for an empty payload) and raises `BridgeProtocolException` with method, offset, expected, and actual values otherwise.
- `i2c/read(bus, address, length)` accepts `length` `0..64`. It calls `requestFrom(address, length, true)` and returns the received bytes; if the returned count differs from `length` (or the RX buffer cannot be read), it returns `1005`.
- `i2c/exchange(bus, address, writeData, readLength)` accepts `writeData` up to `64` bytes and `readLength` `0..64`. It writes with `endTransmission(false)`, then calls `requestFrom(address, readLength, true)` and returns the received bytes; write failure or read-count mismatch returns `1005`. Note that the Zephyr `Wire` implementation ignores the `stopBit` boolean in `endTransmission`/`requestFrom`, so `false` does not guarantee a distinct repeated-start condition on this core; both paths use the underlying `i2c_write`/`i2c_read` calls. The .NET wrapper uses a single `i2c/exchange` call only when both `writeData` and `readLength` are at most 64 bytes; otherwise it splits into validated 64-byte `i2c/write` chunks followed by 64-byte `i2c/read` chunks. If the split path has `readLength == 0`, it sends only the write chunks and skips `i2c/read`.
- **Live I2C evidence:** on 2026-12-28 `i2c/configure` succeeded for buses `0`, `1`, and `2` and rejected bus `3` with `1007`; writing to unconfigured bus `0` returned `1005`. On Qwiic bus `1` at `0x11`, `i2c/read`, `i2c/write`, and `i2c/exchange` all returned `1005`, and a 1..127 scan found zero ACK addresses. After physically reseating the Qwiic cable on 2026-12-30, a bus `1` scan found `0x11`, firmware register `0x13` returned `1`, register `0x10` writes succeeded, and the relay + matrix sample cycled relays `1`-`4` with observed relay switching and matrix digits `1`-`4` (buses `0`/`2` scans had no ACK addresses). External relay contact continuity remains open.
- Do not open `/dev/ttySTM0` (a udev symlink to `/dev/ttyACM0`) directly; it belongs to `arduino-router` for the MCU Bridge serial link. Use the router RPC socket only.

#### LED matrix

- The VENTUNO Q has an on-board **8 rows × 13 columns** = 104-LED matrix driven by the core's `Arduino_LED_Matrix` support. Some `Arduino_LED_Matrix` APIs/examples describe their canvas as `13x8`; for the Meadow protocol the logical geometry is consistently documented as 8 rows by 13 columns (13 columns per row, row-major), backed by the same 13-byte / 104-bit framebuffer.
- `matrix/begin` calls the extern-C `matrixBegin()` and marks the matrix begun. `matrix/end` calls `matrixEnd()` and clears the begun flag. `matrix/frame` and `matrix/clear` require the matrix to have been begun, otherwise they return `1006`.
- The .NET `ArduinoVentunoQCompanion` wrapper also validates the 13-byte length and tracks the begun state locally: `MatrixFrameAsync` / `MatrixClearAsync` throw `InvalidOperationException` without sending an RPC when `MatrixBeginAsync` has not completed on that wrapper instance, while sketch-side `1002`/`1006` errors still propagate as `BridgeRpcException`. A successful `MatrixEndAsync` or a sketch-side `1006` resets the wrapper's local begun flag and grayscale bits (`_grayscaleBits = 0`); begin/end also reset grayscale bits.
- **Grayscale (V2):** `matrix/grayscale-bits(bits)` accepts `1..3` bits (2/4/8 gray levels; 3 bits = 8 levels) and requires a begun matrix (`1006` otherwise); it calls `matrixSetGrayscaleBits()` and stores the configured depth. `matrix/grayscale-frame(frame)` requires a begun matrix and configured grayscale depth (`1006` otherwise), exactly **104 bytes** (`1002` otherwise), and each pixel byte `<= (1 << bits) - 1` (`1002` otherwise); it calls `matrixGrayscaleWrite(frame.data())`. The sketch's `gMatrixGrayscaleBits` resets to `0` in `matrix/begin` and `matrix/end`. The .NET wrapper mirrors this: `MatrixGrayscaleConfigureAsync` validates `1..3` and begun state, `MatrixGrayscaleFrameAsync` validates 104 bytes, begun state, configured bits, and max level locally, and `MatrixGrayscaleClearAsync` sends 104 zero bytes through `matrix/grayscale-frame`. There is no separate grayscale-clear RPC method.
- **Grayscale unsupported paths:** bit depths outside `1..3`, grayscale frame lengths other than 104, pixel levels above `(1 << bits) - 1`, and frame/clear/configure attempts on a non-begun matrix or without configured grayscale depth fail with explicit sketch `1002`/`1006` errors or local wrapper exceptions (`ArgumentOutOfRangeException` for bits, `ArgumentException` for frame/level, `InvalidOperationException` for not begun/unconfigured); no silent binary fallback is performed. A 2026-12-30 live visual sweep observed a uniform blue binary all-on frame, a visible 3-bit grayscale-ramp gradient, and an unlit panel after clear/end; exact orientation direction and per-level intensity linearity remain visual hardware checks.
- `matrix/frame` requires exactly 13 bytes, otherwise `1002`. Packing is:
  - LED index `i` is in `0..103`;
  - `led(i) = ((frame[i / 8] >> (i % 8)) & 1) != 0` — LSB-first within each byte;
  - the Arduino_LED_Matrix canvas orientation is 8 rows × 13 columns in row-major order, so `row = i / 13`, `column = i % 13` (row 0/column 0 is the canvas origin; physical rotation on a mounted board may differ).
- The sketch writes the frame directly and correctly:
  ```cpp
  uint32_t words[4] = {0, 0, 0, 0};
  memcpy(words, frameBytes, 13);
  matrixWrite(words);
  ```
  `matrix/clear` uses the same path with 13 zero bytes. The upper 24 bits of `words[3]` stay zero, and STM32 little-endian byte order places byte `n` at bits `8n..8n+7`.
- The Arduino_LED_Matrix class helpers `loadPixels()` / `loadFrame()` are **not** used because the bundled library has a known 104-pixel out-of-bounds/cross-word packing bug. Calling `matrixWrite()` directly avoids that bug.

### Application sketch error codes

The error payload's first element is the integer code and the second is the traceback string (RPCLite `RpcError` serialization).

| Code | Name | Meaning |
| --- | --- | --- |
| `1001` | Invalid pin | Pin is outside the valid header logical pin range for the operation (`0..21` digital, `14..19` analog, DAC `14`/`15` only) |
| `1002` | Invalid parameter | Invalid mode, PWM duty, SPI mode/speed, I2C address/length, payload size over 64 bytes, DAC raw value outside `0..4095`, UART baud/data bits/parity/stop bits or chunk length invalid, McLed index/channel invalid, matrix binary frame length not 13, or grayscale frame length not 104 / pixel above configured bit depth / bits outside `1..3` |
| `1003` | Not PWM-capable | Pin is a valid header pin but not in the VENTUNO Q PWM-capable set |
| `1004` | SPI error | SPI bus `0` not configured before transfer (Zephyr transfer itself does not report hardware errors) |
| `1005` | I2C error | I2C bus not configured, write/`endTransmission` failure, short write buffer, or read-count mismatch |
| `1006` | Matrix error | Matrix frame/clear/grayscale configure/frame attempted before `matrix/begin`, or grayscale frame before `matrix/grayscale-bits` |
| `1007` | Unsupported bus | SPI bus not `0`; I2C bus not supported by the compiled `Wire` instances |
| `1008` | Analog read error | MCU `analogRead` returned a negative error after pin validation |
| `1009` | Bridge/handler not ready | Setup did not complete; handlers are inactive |
| `1010` | DAC error | DAC hardware is not enabled in this VENTUNO Q core build (`CONFIG_DAC` absent); DAC pin/raw validation uses `1001`/`1002` |
| `1011` | UART error | MCU `Serial1` is not configured/closed, write failed or wrote fewer bytes than requested; framing/limit validation uses `1002` |
| `1012` | McLed error | MCU RGB LED pin mapping is not available; index/channel validation uses `1002` |

Built-in RPCLite codes are also possible: `0xFB` timeout, `0xFC` parsing error, `0xFD` malformed call (wrong parameter count/type), `0xFE` function/method not found in RPCLite dispatcher, `0xFF` generic error. Arduino Router itself uses codes `1..6`; code `2` is the router's "method not available" error for a missing/stopped sketch or unregistered method. Code `0` is reserved for success and is never returned as an error.

## Wiring and smoke-test notes

- **Digital loopback (D13 → D12):** jumper D13 to D12. Configure D13 as `OUTPUT` (mode `1`) and D12 as `INPUT` (mode `0`), then write `true`/`false` to D13 and verify `digital/read(12)` follows. Any unused header output/input pair works; D13/D12 are also SPI SCK/MISO, so do not combine with active SPI bus 0.
- **Analog source:** connect a board-safe analog voltage to A0 (logical pin `14`), for example a potentiometer between 3.3 V and GND with the wiper on A0. `analog/read(14)` should return a raw 12-bit value that changes with the wiper. A1–A5 are logical pins `15..19`.
- **PWM:** wire an LED/resistor or scope to a supported PWM pin, using duty `0..255` at the fixed 500 Hz period. Non-PWM pins are rejected with `1003` instead of silently becoming digital outputs.
- **SPI loopback (bus 0):** header pins are D13 SCK, D11 MOSI, D12 MISO, D10 SS. For a simple full-duplex loopback test, jumper MOSI D11 to MISO D12, configure bus `0` (for example mode `0`, speed `1000000`), and call `spi/transfer`; received bytes should match transmitted bytes. Live 2026-12-30 loopback at 1 MHz passed 2/2 (4-byte `rx=A55A0180` and an 80-byte chunked transfer matched). Remember Zephyr's `transfer` does not expose hardware error status.
- **I2C:** bus 0 uses D20 SCL / D21 SDA (`Wire`/i2c4) with external pull-ups/device; bus 1 is the Qwiic `Wire1`/i2c3 bus (PA8 SCL / PC9 SDA); bus 2 is `Wire2`/i2c2 (PF1 SCL / PF0 SDA). Use an appropriate 7-bit address and provide bus pull-ups as required by the attached device.
- **LED matrix:** call `matrix/begin`, send a 13-byte frame (for example, LED 0 on: `frame[0] = 0x01`, all other bytes `0`, corresponding to row 0 column 0), verify orientation with a known pattern, call `matrix/clear` as needed, and finish with `matrix/end`. For grayscale, after `matrix/begin` call `matrix/grayscale-bits` (`1..3`), send a 104-byte frame with one level byte per pixel (`<= (1 << bits) - 1`), clear by sending 104 zero bytes through `matrix/grayscale-frame` (or the wrapper's `MatrixGrayscaleClear`), and finish with `matrix/end`. A 2026-12-30 visual sweep verified uniform blue all-on, a visible grayscale gradient, and clear/off; verify exact orientation direction and per-level brightness linearity with known patterns.
- **DAC:** connect a DMM/oscilloscope (and common ground) to `A0` (DAC0, logical pin 14) or `A1` (DAC1, logical pin 15) only within board-safe voltage limits. Call `dac/write(14, raw)` with raw `0..4095` or use the .NET `DacWriteVoltage` wrapper with the nominal 3.3 V reference; measure actual full-scale voltage and tolerance, and note that an active analog input port cannot share the same pin. ADC readback on A0/A1 tracks writes (~26 at raw 0, ~4055 at 4095) but is not a calibrated voltage measurement.
- **MCU UART loopback (D0/D1):** jumper D0 to D1 (not connected by default). Configure `Serial1`/`D0`/`D1` (for example `115200 8N1` via `uart/configure`), write bytes with `uart/write` (up to 64 per call), then confirm `uart/available` and `uart/read` return the looped-back bytes; repeat with `7E2` or other valid framing. Live loopback verified `115200 8N1` (34 bytes), 100-byte chunked, and `9600 7E2` (8 bytes); received bytes are masked to the configured data width to strip the STM32/Zephyr 7-bit parity bit. Without the jumper, writes return byte counts but `available`/`read` return `0`/empty. Use `uart/clear`/`uart/close` to reset. No `/dev/tty*` node is used.
- **MCU RGB LEDs:** `mcled/write(ledIndex, channel, on)` drives one active-low channel (`ledIndex 0..3`, `channel 0=red/1=green/2=blue`); `on=true` drives the pin low. A 2026-12-30 slow sweep observed all four RGB LEDs cycle red, green, and blue one channel at a time then all off, verifying group/color ordering, illumination, and active-low on/off; boot state and brightness/PWM capability remain unverified. Brightness/PWM control is not exposed; unsupported attempts fail explicitly.
- **Serial/router ownership:** the sketch never uses `Serial`/`Monitor` for application I/O; the router owns `/dev/ttySTM0` (udev symlink to `/dev/ttyACM0`) on Linux. Meadow Bridge clients must use the router RPC socket (`/var/run/arduino-router.sock`) only and must not treat `/dev/ttySTM0`, `/dev/spidev*`, or Linux I2C devices as fallback paths.
