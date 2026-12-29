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

**Live verification status (2026-12-28):** this sketch compiled on a VENTUNO Q with `arduino-cli compile --profile default --build-path <remote-root>/sketch-build`, flashed through OpenOCD using the installed `flash_sketch.cfg` at `0x8100000`, and served live `meadow/ventunoq/v1/info` plus `matrix/begin`, `matrix/frame`, `matrix/clear`, and `matrix/end` RPCs from the LED matrix sample with exit code 0 (logo and corner/orientation frames). The diagnostics sample completed on hardware (`Diagnostics complete.`), and a live parity harness exercised all 16 methods: `info`, `digital/configure|write|read`, `analog/read`, `pwm/write`, `spi/configure|transfer`, `i2c/configure`, `matrix/*`, and error paths passed. The only live failures were relay I2C calls on Qwiic bus `1` at `0x11` (`i2c/read`, `i2c/write`, `i2c/exchange` all returned `1005`); a 1..127 address scan on buses `1`/`0`/`2` configured each bus but found zero ACK addresses, and the relay sample failed initializing the relay at `0x11` with `i2c/write` `1005`. Live router behavior was also verified: missing method code `2`, malformed call `0xFD` (253), a 300-byte request rejected by the router with code `6` (`message size exceeds the limit`), and `info` succeeding afterward. The relay path remains hardware-open pending physical relay/connection/power/cable/address/pull-up verification. MCU flash/reset recovery via OpenOCD `flash_sketch.cfg` was verified with a subsequent `--info` returning `meadow/ventunoq/v1`.

### Startup order and failure semantics

1. `arduino-router` must be running on the Linux MPU before the sketch starts. `/dev/ttySTM0` is owned by `arduino-router`; the sketch and Meadow Bridge communicate through the router/Bridge path, not by opening `/dev/ttySTM0` or using `Serial` for application I/O.
2. The MCU sketch runs `setup()`:
   - sets `analogReadResolution(12)` and `analogWriteResolution(8)`;
   - calls `Bridge.begin()` (which resets the bridge and notifies `$/setMaxMsgSize` with the 256-byte sketch buffer);
   - registers all 16 RPC methods with `Bridge.provide(...)`;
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
- Larger SPI/I2C transfers must be split into multiple calls by the caller (chunking). A payload over 64 bytes is rejected with application error `1002`; the sketch does not allocate large dynamic buffers.
- The LED matrix frame is a fixed **13 bytes** (104 bits; upper bits of the fourth 32-bit word are zero).
- **Live limit evidence (2026-12-28):** a raw 65-byte `spi/transfer` call was rejected by the sketch with error `1002` (`SPI transfer exceeds 64-byte limit; split into chunks`), while the .NET wrapper's chunked 65-byte transfer succeeded. A 300-byte request to `meadow/ventunoq/v1/spi/transfer` was rejected by Arduino Router with code `6` (`message size exceeds the limit`), and a subsequent `info` call still returned `meadow/ventunoq/v1`.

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
| `meadow/ventunoq/v1/matrix/begin` | none | `bool` | Calls `matrixBegin()` and tracks the begun state |
| `meadow/ventunoq/v1/matrix/frame` | `bin frame` | `bool` | Requires begun matrix and exactly 13 bytes; writes packed frame with `matrixWrite` |
| `meadow/ventunoq/v1/matrix/clear` | none | `bool` | Requires begun matrix; writes an all-zero 13-byte frame with `matrixWrite` |
| `meadow/ventunoq/v1/matrix/end` | none | `bool` | Calls `matrixEnd()` and clears the begun state |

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
- **Live I2C evidence (2026-12-28):** `i2c/configure` succeeded for buses `0`, `1`, and `2` and rejected bus `3` with `1007`; writing to unconfigured bus `0` returned `1005`. On Qwiic bus `1` at `0x11`, `i2c/read`, `i2c/write`, and `i2c/exchange` all returned `1005` (`I2C read failed or returned fewer bytes than requested`, `I2C write failed`, `I2C exchange write failed`). A 1..127 address scan on buses `1`, `0`, and `2` configured each bus but found zero ACK addresses, and the relay sample failed at `i2c/write` `1005`. Verify the physical relay board connection/power/cable/address, Qwiic connector, and pull-ups before treating the relay/I2C device path as verified.
- Do not open `/dev/ttySTM0` (a udev symlink to `/dev/ttyACM0`) directly; it belongs to `arduino-router` for the MCU Bridge serial link. Use the router RPC socket only.

#### LED matrix

- The VENTUNO Q has an on-board **8 rows × 13 columns** = 104-LED matrix driven by the core's `Arduino_LED_Matrix` support. Some `Arduino_LED_Matrix` APIs/examples describe their canvas as `13x8`; for the Meadow protocol the logical geometry is consistently documented as 8 rows by 13 columns (13 columns per row, row-major), backed by the same 13-byte / 104-bit framebuffer.
- `matrix/begin` calls the extern-C `matrixBegin()` and marks the matrix begun. `matrix/end` calls `matrixEnd()` and clears the begun flag. `matrix/frame` and `matrix/clear` require the matrix to have been begun, otherwise they return `1006`.
- The .NET `ArduinoVentunoQCompanion` wrapper also validates the 13-byte length and tracks the begun state locally: `MatrixFrameAsync` / `MatrixClearAsync` throw `InvalidOperationException` without sending an RPC when `MatrixBeginAsync` has not completed on that wrapper instance, while sketch-side `1002`/`1006` errors still propagate as `BridgeRpcException`. A successful `MatrixEndAsync` or a sketch-side `1006` resets the wrapper's local begun flag.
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
| `1001` | Invalid pin | Pin is outside the valid header logical pin range for the operation (`0..21` digital, `14..19` analog) |
| `1002` | Invalid parameter | Invalid mode, PWM duty, SPI mode/speed, I2C address/length, payload size over 64 bytes, or matrix frame length not 13 |
| `1003` | Not PWM-capable | Pin is a valid header pin but not in the VENTUNO Q PWM-capable set |
| `1004` | SPI error | SPI bus `0` not configured before transfer (Zephyr transfer itself does not report hardware errors) |
| `1005` | I2C error | I2C bus not configured, write/`endTransmission` failure, short write buffer, or read-count mismatch |
| `1006` | Matrix error | Matrix frame/clear attempted before `matrix/begin` |
| `1007` | Unsupported bus | SPI bus not `0`; I2C bus not supported by the compiled `Wire` instances |
| `1008` | Analog read error | MCU `analogRead` returned a negative error after pin validation |
| `1009` | Bridge/handler not ready | Setup did not complete; handlers are inactive |

Built-in RPCLite codes are also possible: `0xFB` timeout, `0xFC` parsing error, `0xFD` malformed call (wrong parameter count/type), `0xFE` function/method not found in RPCLite dispatcher, `0xFF` generic error. Arduino Router itself uses codes `1..6`; code `2` is the router's "method not available" error for a missing/stopped sketch or unregistered method. Code `0` is reserved for success and is never returned as an error.

## Wiring and smoke-test notes

- **Digital loopback (D13 → D12):** jumper D13 to D12. Configure D13 as `OUTPUT` (mode `1`) and D12 as `INPUT` (mode `0`), then write `true`/`false` to D13 and verify `digital/read(12)` follows. Any unused header output/input pair works; D13/D12 are also SPI SCK/MISO, so do not combine with active SPI bus 0.
- **Analog source:** connect a board-safe analog voltage to A0 (logical pin `14`), for example a potentiometer between 3.3 V and GND with the wiper on A0. `analog/read(14)` should return a raw 12-bit value that changes with the wiper. A1–A5 are logical pins `15..19`.
- **PWM:** wire an LED/resistor or scope to a supported PWM pin, using duty `0..255` at the fixed 500 Hz period. Non-PWM pins are rejected with `1003` instead of silently becoming digital outputs.
- **SPI loopback (bus 0):** header pins are D13 SCK, D11 MOSI, D12 MISO, D10 SS. For a simple full-duplex loopback test, jumper MOSI D11 to MISO D12, configure bus `0` (for example mode `0`, speed `1000000`), and call `spi/transfer`; received bytes should match transmitted bytes. Remember Zephyr's `transfer` does not expose hardware error status.
- **I2C:** bus 0 uses D20 SCL / D21 SDA (`Wire`/i2c4) with external pull-ups/device; bus 1 is the Qwiic `Wire1`/i2c3 bus (PA8 SCL / PC9 SDA); bus 2 is `Wire2`/i2c2 (PF1 SCL / PF0 SDA). Use an appropriate 7-bit address and provide bus pull-ups as required by the attached device.
- **LED matrix:** call `matrix/begin`, send a 13-byte frame (for example, LED 0 on: `frame[0] = 0x01`, all other bytes `0`, corresponding to row 0 column 0), verify orientation with a known pattern, call `matrix/clear` as needed, and finish with `matrix/end`.
- **Serial/router ownership:** the sketch never uses `Serial`/`Monitor` for application I/O; the router owns `/dev/ttySTM0` (udev symlink to `/dev/ttyACM0`) on Linux. Meadow Bridge clients must use the router RPC socket (`/var/run/arduino-router.sock`) only and must not treat `/dev/ttySTM0`, `/dev/spidev*`, or Linux I2C devices as fallback paths.
