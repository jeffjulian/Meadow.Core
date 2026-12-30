# Arduino VENTUNO Q Support — TODO and Implementation Plan

- **Scope:** Add initial Arduino VENTUNO Q support with Arduino UNO Q feature parity, then extend coverage to the majority of VENTUNO Q device features.
- **Target projects:** `Source/implementations/linux/Meadow.Linux` and `Source/Meadow.Core`
- **Protocol:** separate `meadow/ventunoq/v1` companion protocol
- **Status:** V1 + V2 (`VENT-101`..`VENT-109`) implementation complete and mock-tested (2026-12-29: `Meadow.Linux` builds with `-warnaserror`, 0 warnings / 0 errors; Linux unit suite **466 passed / 0 failed / 0 skipped**; V2 companion sketch compiled with `arduino-cli compile --profile default` at 150,784 bytes flash / 14% and 57,324 bytes RAM / 21% and flashed cleanly via OpenOCD `flash_sketch.cfg`). Live hardware evidence: V1 LED matrix sample full deployment (companion `--profile default`, OpenOCD `flash_sketch.cfg` flash, Bridge probe, matrix `begin`/`frame`/`clear`/`end` for logo and corner frames with exit 0); diagnostics sample completed (`Diagnostics complete.`, 40 pins, Bridge Available, 12 LED toggles/readbacks, unsupported/Bridge guard checks PASS); V1 parity harness exercised all 16 V1 methods and live router/application error paths (router code `2`, malformed call `0xFD`, 300-byte request rejected code `6`, `info` succeeded afterward); MCU flash/reset recovery verified. Live V2 companion probe verified DAC pin/raw validation and ADC readback tracking on `A0`/`A1` (`0` -> ~`26`, `4095` -> `4055`, reset -> `26`; calibrated voltage/DMM tolerance open); UART framing/write/read/available/clear/close and `1002`/`1011` errors (D0/D1 not jumpered, so loopback/framing physical transfer open); McLed valid `(0,0,true)`/`(3,2,false)` and invalid `1002` (physical visuals open); matrix grayscale-bits/frame/clear/end, binary frame/clear, invalid lengths/levels, and state `1006` errors (visuals open); live topology probe of Wi-Fi `wlp3s0` (connected, `ath11k_pci`), Ethernet `end0` (2.5 GbE hardware, no carrier), Bluetooth `hci0` (UP RUNNING, HCI/LMP 5.3), and CAN `can0`/`can1`/`can2` (`gs_usb`/AF_CAN, DOWN/STOPPED); `gpiochip2` line 79 is `Home Key` active-low used by kernel `gpio-keys` and line 69 is `Sleep Button` active-high used by `gpio-keys` (both busy to gpioget; physical button press/release open). V1 relay/Qwiic failures remain: relay `0x11` on bus `1` returned `1005` for `i2c/read`/`write`/`exchange`, a 1..127 scan on buses `1`/`0`/`2` found zero ACK addresses, and the relay sample failed at `i2c/write` `1005` (not a successful relay run). Remaining open: relay/Qwiic physical/I2C device path, SPI loopback/electrical checks, ADC/PWM electrical calibration, calibrated DAC voltage/scope verification, UART loopback/framing, timeout/disconnect/`1008`/`1009` live paths, App Lab/IDE-managed deployment, physical Linux user-button press/release/edge/debounce, complete 40-pin HAT mapping, CAN bring-up/loopback/two-node traffic, and physical matrix/grayscale/McLed/relay observations. See `Source/implementations/linux/arduino-ventuno-q.md` and section 2.5.7.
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

## 2. Official VENTUNO Q facts and verified discovery baseline

The tables in 2.1–2.4 are the official hardware/feature starting points gathered from Arduino VENTUNO Q documentation. Section 2.5 records the sanitized facts verified on an actual VENTUNO Q during VENT-001 discovery; use 2.5 when it conflicts with an expected value below.

### 2.1 Board and processor architecture

| Item | Official/expected fact | Verification note |
| --- | --- | --- |
| Board model | Arduino VENTUNO Q | Verified: see 2.5.1 (`arduino,monza`, model `Qualcomm Technologies, Inc. Monaco Monza addons`) |
| MPU | Qualcomm Dragonwing IQ8 (QCS8275), Octa-core Arm Cortex-A | Verified device-tree tokens include `qcom,monaco-monza` and `qcom,qcs8300`; see 2.5.1 |
| MPU OS | Ubuntu Linux per current official docs (Debian support stated as coming soon) | Verified: Ubuntu 24.04.5 LTS, kernel 6.8.0-1080-qcom aarch64; do not assume UNO Q's Debian release, user, groups, package set, or device nodes |
| MCU | STM32H5F5, Arm Cortex-M33 at 250 MHz, 4 MB flash, 1.5 MB RAM | Verified FQBN/core/variant: `arduino:zephyr:ventunoq`, core `arduino:zephyr` 1.1.0, variant `arduino_ventuno_q_stm32h5f5xx`, Zephyr target `arduino_ventuno_q`; see 2.5.2 |
| OS integration | Linux + MCU via Arduino App Lab, Arduino Router, and Bridge RPC | Verified router service/socket/serial and App Lab container conventions; see 2.5.3 and 2.5.6 |
| Networking | Wi-Fi 6 (2.4/5/6 GHz), Bluetooth 5.3, 2.5Gb Ethernet | Verified OS interfaces (`wlp3s0` Wi-Fi, `end0` Ethernet, `hci0` Bluetooth) and tools (`nmcli`, `bluetoothctl`, `ethtool`); see 2.5.7 |
| Other MPU interfaces | USB-C host/device, 2× USB 3.0 Type A, HDMI muxed with MIPI DSI, M.2 NVMe Gen.4, camera/media headers | Document as OS-managed features; validate before exposing APIs |
| Expansion | UNO Shield headers, Qwiic connector, 40-pin HAT header, JMEDIA/JMISC/JOMEGA carrier headers | MCU overlay exposes UNO header pins, JMISC `D25`–`D49`, JSPI, and JOMEGA pins; Linux 40-pin HAT mapping still unverified (see 2.5.5) |

### 2.2 MCU-owned resources (Bridge/companion path only)

| Resource | Official/expected VENTUNO Q fact | Verification note |
| --- | --- | --- |
| UNO headers | `D0`–`D21`, `A0`–`A5` | Verified variant/overlay pin map; see 2.5.4. JMISC/JSPI/JOMEGA carrier pins are also mapped in the MCU overlay. |
| ADC | 12-bit ADC on `A0`–`A5` | Verified 12-bit internal-reference channels: `adc1` channels 18/19 on `PA4`/`PA5` (`A0`/`A1`), `adc3` channels 6–9 on `PE12`–`PE15` (`A2`–`A5`); see 2.5.4. Do not reuse UNO Q's 14-bit assumption. |
| DAC | `DAC0` and `DAC1` on `A0` and `A1` | Verified overlay `dac1` channels 1/2, 12-bit on `PA4`/`PA5` (logical pins 14/15). V2 `dac/write` validates pins/raw `0..4095` and uses `analogWrite(dacPins(...), raw)` with temporary 12-bit `analogWriteResolution`; live probe confirmed valid pins/raw and that writes change shared ADC readback on `A0`/`A1` (`0` -> ~`26`, `4095` -> `4055`, reset -> `26`). Calibrated output voltage/DMM tolerance and absolute reference remain unverified; wrapper nominal reference is 3.3 V. Active DAC/analog-input conflict is tracked. |
| PWM | `D3`, `D5`, `D6`, `D9`, `D10`, `D11` | Overlay exposes 500 Hz PWM channels on `D3`, `D5`, `D6`, `D9`, `D11` plus `PC6` and `PG2` lanes; `D10` has no overlay PWM entry and `PC6`/`PG2` overlap MCU LED pins. Reconcile the official pin set before implementation. See 2.5.4. |
| Header I2C (`Wire`) | `D20`/`D21` | Verified `Wire` = `i2c4` (`SCL` `PH11`/`D20`, `SDA` `PH12`/`D21`); bus index `0`; see 2.5.4. |
| Qwiic I2C (`Wire1` / `I2C3`) | Qwiic connector | Verified `Wire1` = `i2c3` (`SCL` `PA8`, `SDA` `PC9`); bus index `1`; relay parity expects bus `1` at address `0x11`. `Wire2` = `i2c2` (`SCL` `PF1`, `SDA` `PF0`) is bus index `2`. |
| SPI | `D10`–`D13` | Verified `SPI` = `spi2` (`SCK` `PB13`/`D13`, `MISO` `PB14`/`D12`, `MOSI` `PB15`/`D11`, `NSS` `PB12`/`D10`); bus index `0`. `SPI1` = `spi3` (`SCK` `PC10`, `MISO` `PF14`, `MOSI` `PC12`, `NSS` `PA15`); see 2.5.4. |
| MCU UART (`Serial1`) | `D0`/`D1` | Verified overlay `serials = <&usart3>` at 115200 on `PB10`/`PB11` (`D1`/`D0`); `Serial`/Monitor is the router CDC ACM serial (`board_cdc_acm_uart`). V2 `BridgeUartSerialPort` supports `Serial1`/`D0`/`D1` framing (baud `1..4,000,000`, data bits `5..8`, parity None/Odd/Even, stop 1/2), 64-byte RPC chunks, `uart/configure|write|read|available|clear|close` and D0/D1 GPIO/session conflicts; live RPC probe verified framing/write/read/available/clear/close and `1002`/`1011` errors, but D0/D1 are not jumpered so physical loopback/framing remains unverified. No `/dev/tty*` fallback. |
| MCU RGB LEDs | 4 active-low MCU RGB LEDs | Verified 12 active-low `builtin-led-gpios` (`GPIOG6`, `GPIOK2`, `GPIOG3`, `GPIOD10`, `GPIOK1`, `GPIOG4`, `GPIOG5`, `GPIOK0`, `GPIOD11`, `GPIOG8`/`TIM16_CH1N`, `GPIOC6`/`TIM3_CH1`, `GPIOG2`/`TIM4_CH3`). V2 exposes `McLedPin` (`McLed1Red`..`McLed4Blue`, `LedIndex` 0..3, `Channel` 0/1/2, `ActiveLow => true`, `Color` Red/Green/Blue) and `McLedOutputPort` only through `mcled/write` (logical `State = true` drives active-low on; no sysfs/gpiod fallback). Live RPC probe verified valid `(0,0,true)`/`(3,2,false)` -> `true` and invalid index/channel -> `1002`; physical illumination/color ordering/brightness/PWM/boot state remain unverified. See 2.5.4. |
| LED matrix | 8×13 MCU LED matrix | Verified geometry `canvasWidth=13`, `canvasHeight=8`; pins `PH2`–`PH15`, `PG13`, `PI8` with `timers17` counter; core-bundled `Arduino_LED_Matrix` 0.1.3 offers `matrixBegin`/`matrixEnd`/`matrixPlay`/`matrixSetGrayscaleBits`/`matrixGrayscaleWrite`/`matrixWrite` (grayscale bits up to 3, i.e. 8 levels). V2 adds binary 13-byte frames plus grayscale `matrix/grayscale-bits` (`1..3`) and `matrix/grayscale-frame` (exact 104 bytes, pixel `<= (1 << bits) - 1`) with wrapper `MatrixGrayscaleConfigure`/`MatrixGrayscaleFrame`/`MatrixGrayscaleClear` (104 zero bytes) and explicit `1002`/`1006` errors; live RPC paths verified. Physical orientation/brightness/grayscale/clear visuals remain open. |

### 2.3 Linux-owned resources (MPU path only)

| Resource | Official/expected VENTUNO Q fact | Verification note |
| --- | --- | --- |
| Linux user button | GPIO 79 on `gpiochip2` | Verified device-tree/gpioinfo state: `gpiochip2` is `f100000.pinctrl` (134 lines). Line 79 is `"Home Key"`, input, **active-low**, `[used]` by kernel `gpio-keys` (`/gpio-keys/vertical-button`: `linux,code 0x66`, pin 79, active-low flag, 60 ms debounce, wakeup). Line 69 is `"Sleep Button"`, input, active-high, `[used]` by `gpio-keys` (`/gpio-keys/sleep-button`: `linux,code 0x8e`, pin 69, wakeup). `/proc/bus/input/devices` shows `gpio-keys` keyboard/event0; `gpioget` on lines 79/69 fails `Device or resource busy`. V2 exposes `Pins.UserButton` on line 79 as a Linux gpiod input with active-low logical `State = !raw`, explicit busy/unavailable errors, and unsupported interrupt/edge/debounce/bi-directional guards; physical press/release, edge/debounce, and live gpiod access remain hardware-open. |
| Linux onboard RGB LEDs | 4 Linux RGB LED groups | Verified 12 kernel LED channels from `pca963x` on `i2c-13` at `0x22` (`pca963x:{red,green,blue}` and `_1`..`_3`), each `max_brightness=255`, brightness `root:gpiod 0664`; `/dev/leds/builtin/led{1..4}_{r,g,b}` symlink to the corresponding channel. Also `mmc0::` LED. This is separate from the 4 MCU RGB LEDs. |
| 40-pin HAT header | Standard Raspberry Pi-compatible HAT header | Unverified. No verified HAT GPIO/I2C/SPI/UART device mapping yet; `/dev/i2c-12` (`Geni-I2C`), `/dev/i2c-13` (`cci1_i2c1_gpio`, PCA9635), and `/dev/i2c-14` (`dpu_dp_aux`) are `root:root 0600`; there is no host `/dev/spidev*`. V2 `HatHeader` reports `PinCount = 40`, `MappingVerified == false`, always returns `false`/throws explicit unsupported errors (no guessed offsets/bus nodes), and rejects HAT-style `HAT*` aliases through `ValidateFunction`. |
| HAT pin conflicts | Bluetooth UART conflicts on header pins 8, 10, 11, and 36 | `HatHeader.BluetoothUartConflictPins` is `{8, 10, 11, 36}`; `IsBluetoothConflictPin` validates `1..40` and `ValidateFunction` throws explicit Bluetooth-conflict `PlatformNotSupportedException` for these pins (and unverified-mapping errors for all others). Never expose conflicting functions simultaneously. |
| CAN-FD | Accessible through Linux SocketCAN | Verified `can0`, `can1`, `can2` all `gs_usb` SocketCAN interfaces (`type 280`/AF_CAN, USB `3-1:1.0`, CAN-FD timing parameters, clock 240 MHz, MTU 16, flags `0x40080`), currently `DOWN`/`STOPPED`; `ip -details link show can0` reports DOWN/STOPPED; `nmcli` reports CAN unmanaged; no `can-utils` installed. `/dev/ttyACM0` is the CDC ACM interface of the same composite USB device (aliased `/dev/ttySTM0`). SocketCAN `AF_CAN` socket create/bind succeeds. V2 `LinuxSocketCanTransport` discovers interfaces from sysfs `type == 280` (sorted by ifindex/name), requires up/MTU (`CanFdMtu = 72` for CAN-FD, `ClassicCanMtu = 16`), enables error reporting, and maps errno to explicit exceptions; `SocketCanBus` supports standard/extended data/RTR, classic 0..8 bytes, CAN-FD up to 64 bytes when `Can_FD`/FD-enabled, 32 software filters, 1024-frame queue, `BusError`, idempotent dispose, and `ObjectDisposedException` after dispose with no MCU GPIO bit-bang fallback. Bitrate/data-bitrate/sample-point bring-up, transceiver loopback, and two-node traffic remain open. |
| Networking/OS | Wi-Fi, Bluetooth, Ethernet, USB, display, NVMe, audio/media | Verified OS topology (2026-12-30 UTC): Wi-Fi `wlp3s0` type 1 up/carrier 1, PCI `0x17cb:0x1103`, driver `ath11k_pci`, NetworkManager connected/associated (`5.18 GHz`, `432.4 Mb/s`, link quality `69/70`; SSID/MAC/address omitted); Ethernet `end0` type 1 down/carrier 0, supports `10/100/1000/2500baseT`; Bluetooth `hci0` Type Primary Bus UART, UP RUNNING, HCI/LMP 5.3, Qualcomm; `nmcli` reports `wlp3s0:wifi:connected`, `end0:ethernet:unavailable`, CAN unmanaged. `Device.Capabilities` reports only `Analog(false)`, `Network(hasWifi: true, hasEthernet: true)`, `Storage(true)`; Bluetooth is documented separately and not advertised. Keep USB/HDMI/MIPI/camera/audio/NVMe/services OS-managed; do not pretend they are Meadow MCU features. |

### 2.4 Arduino Router/Bridge baseline

- **Socket and service (verified):** `arduino-router.service` is enabled/active; `/usr/lib/systemd/system/arduino-router.service` plus generated drop-in `/run/systemd/generator/arduino-router.service.d/10-monza.conf` runs `/usr/bin/arduino-router --unix-port /var/run/arduino-router.sock --serial-port /dev/ttySTM0 --serial-baudrate 115200`. The drop-in toggles `gpioset 2 47=0` before start and `gpioset 2 95=1` after start (with `gpioset 2 78` pulses on stop). Socket is `root:arduino-router` mode `0660`; `/run/arduino-router.sock` and `/var/run/arduino-router.sock` are the same Unix socket.
- **Access method (verified):** the board's default user is not a member of the `arduino-router` group (group `127`), so a direct host socket connect fails with `PermissionError(13)`. The App Lab app container adds group `127` via `group_add` and can connect to `/var/run/arduino-router.sock`. Deployment scripts run `docker run --rm --user 0:0` with `/var/run/arduino-router.sock` bind-mounted and staged app/devicetree mounts, preserving socket mode rather than weakening it; no `--privileged` flag is used.
- **Router serial node (verified):** `/dev/ttySTM0` is a udev symlink (`99-stm-tty.rules`, VID `1209` PID `ca01`) to `/dev/ttyACM0` (`root:dialout 0660`). The MCU `Serial`/Monitor is the CDC ACM `board_cdc_acm_uart`; do not open `/dev/ttySTM0` or `/dev/ttyACM0` directly for application I/O. `arduino-router-serial.service` proxies `/dev/ttyGS0` via `socat` to `tcp:127.0.0.1:7500`.
- **Router protocol (verified live 2026-12-28):** same MessagePack-RPC request/response/notification framing as UNO Q. Live calls verified router code `2` for a missing method, RPClite `0xFD` (253) for a malformed call, and router code `6` (`message size exceeds the limit`) for a 300-byte request; a following `info` call still succeeded. Router logs the request-limit error against `meadow/ventunoq/v1/spi/transfer`.
- **Bridge request-size limit (verified live 2026-12-28):** sketch-side 256-byte request buffer and 64-byte SPI/I2C chunk caps confirmed. A raw 65-byte `spi/transfer` is rejected by the sketch with application error `1002`; the .NET wrapper's chunked 65-byte transfer succeeds. A 300-byte request is rejected before the sketch with router code `6`.
- **Companion dependencies (verified installed):** `Arduino_RouterBridge 0.4.4`, `Arduino_RPClite 0.3.1` (0.4.0 available; the VENTUNO Q companion requires `>= 0.4.0`, and `sketch.yaml` pins 0.4.0), `MsgPack 0.4.2`, `Arduino_LED_Matrix 0.1.3` bundled in the core, plus transitive `ArxContainer 0.7.0`, `ArxTypeTraits 0.3.2`, `DebugLog 0.8.4`. The VENTUNO Q core has `routerbridge_provides_serial.h`, so `Serial` is provided by RouterBridge.
- **Flashing/OpenOCD (verified):** VENTUNO Q core variant has `flash_sketch.cfg` and `flash_bootloader.cfg`; `flash_sketch.cfg` verifies/writes `${filename0}` and `${filename1}` at `0x8100000 bin`, resets/resumes, sleeps 100 ms, then writes `0x40036400 = 0xCAFFEEEE` and `0xE000EDF0 = 0xA05F0000`. `openocd_gpiod.cfg` uses `linuxgpiod` adapter with `srst`/`trst` line 78, `swclk` 71, `swdio` 70 on chip 2, and `target/stm32h5x.cfg`; OpenOCD is at `/opt/openocd/bin/openocd`. Bootloader service uses `arduino-cli burn-bootloader -b arduino:zephyr:ventunoq -P jlink`.
- **boards.txt discrepancy (verified, unresolved):** the installed `boards.txt` contains duplicate `ventunoq.upload.address` entries (`0x80F0000` and `0x08100000`), duplicate `maximum_size`/`maximum_data_size` entries (`1966080`/`523624` then `1048576`/`262144`), and adds `ventunoq.bootloader.maximum_size=0x000f0000` later. The effective upload address/limit and whether `remoteocd` or `flash_sketch.cfg` selects `0x8100000` must be verified before hardcoding deployment assumptions.

### 2.5 Verified VENT-001 hardware facts (sanitized)

#### 2.5.1 Board identity and OS

- `/proc/device-tree/model` reports `Qualcomm Technologies, Inc. Monaco Monza addons` (NUL-terminated).
- `/proc/device-tree/compatible` NUL-separated tokens: `arduino,monza`, `qcom,monaco-monza`, `qcom,qcs8300`. The `arduino,monza` token identifies VENTUNO Q; UNO Q's `arduino,imola` token does not match.
- OS: Ubuntu 24.04.5 LTS (Noble), kernel `6.8.0-1080-qcom`, `aarch64`.
- Host user model: uid/gid `arduino` (1000); groups include `dialout` (20), `audio` (29), `video` (44), `bluetooth` (108), `netdev` (111), `docker` (126), `gpiod` (985), `render` (993), `input` (996), but **not** `arduino-router` (127). `sudo -n` requires a password.
- No .NET runtime/SDK is installed on the host; the App Lab Python base image also has no .NET. Deployment of .NET/Meadow descendants currently requires a custom container runtime or another approved runtime plan (open blocker).
- Docker `29.1.3` is installed; the stock App Lab container image is `ghcr.io/arduino/app-bricks/python-apps-base:0.14.1` (Debian 13 trixie base, no .NET).

#### 2.5.2 Arduino core, FQBN, and variant

- `arduino-cli 1.6.0`; installed core `arduino:zephyr 1.1.0`; board FQBN `arduino:zephyr:ventunoq`, board name `Arduino Ventuno Q`, board version 1.1.0.
- USB IDs: `0x2341:0x007a` and `0x1209:0xca01`; upload tool `remoteocd`; upload target `stm32h5f5xx`; Zephyr target `arduino_ventuno_q`; variant `arduino_ventuno_q_stm32h5f5xx`; MCU `cortex-m33`; bootloader file `zephyr-{build.variant}.elf`; `openocd_cfg=flash_sketch.cfg`.
- Core variant files live under the installed core's `variants/arduino_ventuno_q_stm32h5f5xx/` (`variant.h`, `.overlay`, `flash_sketch.cfg`, `flash_bootloader.cfg`, `analogReference.cpp`, linker/flags files). `variant.h` defines primary pins `MOSI D11/PB15`, `MISO D12/PB14`, `SCK D13/PB13`, `SS D10/PB12`, `SDA D21/PH12`, `SCL D20/PH11` and `ARDUINO_ROUTERBRIDGE_PROVIDES_SERIAL`.
- `boards.txt` duplicate upload address/size entries and `remoteocd` effective behavior remain unresolved (see 2.4).

#### 2.5.3 Router and App Lab

- Router socket path `/var/run/arduino-router.sock` (mode 0660, `root:arduino-router`), serial `/dev/ttySTM0` -> `/dev/ttyACM0` at 115200. The default board user cannot connect directly due to group 127; the App Lab container receives group 127 and succeeds.
- App Lab app layout: `app.yaml` (name/icon/description/bricks), `python/main.py` (required entry point ending in `App.run()`), optional `python/requirements.txt`, optional `sketch/sketch.ino` + `sketch/sketch.yaml`, optional `assets/`, and build output `.cache/` (never edit; gitignore it). Only one app runs at a time; `app start` implicitly stops the running app. `arduino-app-cli app build --target unoq|ventunoq` builds a release archive; `app details`, `app ps`, `app stop`, `app restart`, `app logs`, `app export`, `app import`, `app install`, and `app new` (optional sketch) are available. An example app compiles its sketch to `.cache/sketch/sketch.ino.elf-zsk.bin`, `.bin`, and `.hex`.
- Stock App Lab compose settings for a running app: `user: 1000:1000`; `group_add` includes `44,29,993,20,127,125,989,985,1000`; bind mounts include the app directory, `/dev`, app runtime dir, `/run/udev` ro, `/run/user/1000/pipewire-0`, `/sys/firmware/devicetree/base/model` ro, `/usr/share/qcom` -> `/run/host-qcom` ro, all 12 `/dev/leds/builtin/led{1..4}_{r,g,b}` symlinks, router sockets, and cloud connector sockets; `device_cgroup_rules` are present; `security_opt` is `apparmor=arduino-docker-profile`; no `Devices` entries.
- `arduino-app-cli.service` runs the CLI daemon as uid/gid 1000 after `network-online.target`, `docker.service`, and `arduino-router.service`.

#### 2.5.4 MCU pins, buses, ADC/DAC, PWM, LEDs, matrix

- **Digital/analog header map:** `D0 PB11`, `D1 PB10`, `D2 PB0`, `D3 PB1`, `D4 PB6`, `D5 PB5`, `D6 PB2`, `D7 PB3`, `D8 PB4`, `D9 PB7`, `D10 PB12`, `D11 PB15`, `D12 PB14`, `D13 PB13`, `A0 PA4`, `A1 PA5`, `A2 PE12`, `A3 PE13`, `A4 PE14`, `A5 PE15`, `D20 PH11`, `D21 PH12`. JMISC carrier pins map `D25`–`D49` to listed STM32 GPIOs; JSPI maps `PC10`/`PF14`/`PC12`; JOMEGA maps `PC0`–`PC3`, `PD12`–`PD15`, `PI2`.
- **Wire/I2C:** `i2cs = <&i2c4>, <&i2c3>, <&i2c2>` -> bus `0` = `Wire`/`i2c4` (`D20`/`D21`), bus `1` = `Wire1`/`i2c3` (Qwiic, `PA8`/`PC9`), bus `2` = `Wire2`/`i2c2` (`PF1`/`PF0`). All three are `zephyr,deferred-init` in the overlay.
- **SPI:** `spis = <&spi2>, <&spi3>` -> bus `0` = `SPI`/`spi2` (`D10`–`D13` as above), `SPI1` = `spi3` (`PC10`, `PF14`, `PC12`, `PA15`). Both are `zephyr,deferred-init`.
- **ADC/DAC:** `adc1` channels 18/19 (`PA4`/`PA5`) and `adc3` channels 6–9 (`PE12`–`PE15`), each 12-bit, gain 1, internal reference, max acquisition time; `dac1` channels 1/2 (12-bit) on `PA4`/`PA5`; `analog-switch-gpios = <&gpioi 8 GPIO_ACTIVE_HIGH>`.
- **UART:** `serials = <&usart3>` at 115200 on `PB10`/`PB11` (`D1`/`D0`); `Serial` is `board_cdc_acm_uart` (router/Monitor). Note `PB10`/`PB11` are separate pins from `D20`/`D21` on VENTUNO Q (unlike UNO Q's shared `usart3`/`i2c2` pins).
- **PWM:** overlay defines 500 Hz channels `pwm3 ch4 pb1` (`D3`), `pwm3 ch2 pb5` (`D5`), `pwm8 ch4 pb2` complementary (`D6`), `pwm4 ch2 pb7` (`D9`), `pwm12 ch2 pb15` (`D11`), `pwm3 ch1 pc6`, `pwm4 ch3 pg2`; `pwm-pin-gpios` order matches those seven. `D10` has no PWM channel in the overlay. `PC6` and `PG2` are also MCU LED pins. The V1 implementation accepts the verified overlay header set `D3, D5, D6, D9, D11` at 500 Hz; `D10` is rejected with error `1003` until the official pin-table/overlay/LED-pinmux discrepancy is reconciled on hardware.
- **MCU RGB LEDs:** `builtin-led-gpios` contains 12 active-low entries in order `GPIOG6`, `GPIOK2`, `GPIOG3`, `GPIOD10`, `GPIOK1`, `GPIOG4`, `GPIOG5`, `GPIOK0`, `GPIOD11`, `GPIOG8` (`TIM16_CH1N`), `GPIOC6` (`TIM3_CH1`), `GPIOG2` (`TIM4_CH3`). V2 exposes 12 `McLedPin`s (`McLed1Red`..`McLed4Blue`; `LedIndex` 0..3, `Channel` 0/1/2, `ActiveLow => true`, `Color`) through `mcled/write`; companion maps to variant `LED1_R`..`LED4_B`, sets `OUTPUT`, and drives `on ? LOW : HIGH`. Live RPC probe: valid `(0,0,true)`/`(3,2,false)` true, invalid index/channel `1002`; physical color/group order, illumination, brightness/PWM capability, and boot state remain hardware/visual verification items.
- **LED matrix:** geometry 8 rows × 13 columns (`canvasWidth=13`, `canvasHeight=8`), driven via `timers17`/`counter_matrix` label `LED_MATRIX_COUNTER`; pins include `PH2`–`PH15`, `PG13` (internal SPI RDY), `PI8` (analog switch for VREF). Core library `Arduino_LED_Matrix 0.1.3` exposes `matrixBegin`, `matrixEnd`, `matrixPlay`, `matrixSetGrayscaleBits` (up to 3 bits / 8 levels), `matrixGrayscaleWrite`, `matrixWrite`; `loadFrame` accepts `uint32_t[4]` with a bit-reversing path, and `loadPixelsToBuffer` has known packing/OOB/partial-line concerns. V2 adds binary 13-byte `matrix/frame`/`matrix/clear` plus grayscale `matrix/grayscale-bits` (`1..3`) and `matrix/grayscale-frame` (104 bytes, each pixel `<= (1 << bits) - 1`); grayscale bits reset to 0 on begin/end/`1006`, wrapper `MatrixGrayscaleClear` sends 104 zero bytes through `grayscale-frame`; invalid lengths/levels/bits return `1002`/`1006` and no silent fallback exists. Live RPC probe verified binary/grayscale frame paths and state errors; orientation, grayscale/brightness response, and clear visuals still require hardware/visual confirmation.
- **CAN controllers in MCU overlay:** `fdcan1`/`fdcan2`/`fdcan3` are enabled with `cannectivity` channels 0–2 (state LED placeholder `red_led_3`), and `CONFIG_USBD_GS_USB_MAX_CHANNELS=3` with `CONFIG_CAN_FD_MODE=y`. The MCU CAN library exposes Classic/FD frames (`CanFDMsg` up to 64 bytes, `beginFD`, `writeFD`, `readFD`, filters); host access is via Linux `gs_usb` SocketCAN as above.

#### 2.5.5 Linux GPIO, LEDs, I2C/SPI, and button

- GPIO: `/dev/gpiochip0` (`c440000.spmi:pmic@0:gpio@8800`, 12 lines), `/dev/gpiochip1` (PMIC 2, 12 lines), `/dev/gpiochip2` (`f100000.pinctrl`, 134 lines), `/dev/gpiochip3` (`3440000.pinctrl`, 23 lines); all `root:gpiod 0660`; the default user is in `gpiod` (985).
- `gpiochip2` line 47 is used by the router service around MCU readiness; line 95 signals end of boot animation; line 78 is toggled on router stop and is also OpenOCD `srst`/`trst`; lines 47/70/71/78/95 are output/unused active-high. Line 79 is `"Home Key"`, input, **active-low**, `[used]` by kernel `gpio-keys`; the device-tree `/gpio-keys/vertical-button` node has label `Home Key`, `linux,code 0x66`, gpios pin `0x4f` (79), flags `1` (active-low), 60 ms debounce, wakeup. Line 69 is `"Sleep Button"`, input, active-high, `[used]` by `gpio-keys`; `/gpio-keys/sleep-button` has label `Sleep Button`, `linux,code 0x8e`, pin `0x45` (69), flags `0`, wakeup. `/proc/bus/input/devices` shows the `gpio-keys` keyboard (`event0`). Both `gpioget` attempts fail with `Device or resource busy`. V2 exposes `Pins.UserButton` on line 79 as a Linux gpiod input (`State = !_line.GetValue()`, so raw low = logical pressed/`true`); physical press/release, edge/debounce behavior, and live gpiod access remain hardware-open because the kernel driver owns the lines.
- Linux LEDs: 12 channels `pca963x:{red,green,blue}` and `_1.._3` on `i2c-13` at address `0x22` (`nxp,pca9635`), `max_brightness=255`, brightness `root:gpiod 0664`; `/dev/leds/builtin/led{1..4}_{r,g,b}` symlinks map to them in order (`led1` = unsuffixed group, `_1` = group 2, `_2` = group 3, `_3` = group 4). The App Lab container mounts all 12 and can read/write brightness through `/dev/leds/builtin/led1_r/brightness`. `mmc0::` is also present.
- Linux I2C/SPI: `/dev/i2c-12` (`Geni-I2C`), `/dev/i2c-13` (`cci1_i2c1_gpio`), `/dev/i2c-14` (`dpu_dp_aux`), all `root:root 0600`; no host `/dev/spidev*`; MCU header buses are not exposed as Linux spidev/i2c nodes.
- HAT/40-pin mapping: not yet discovered; do not infer offsets or bus nodes from UNO Q.

#### 2.5.6 Network, USB, CAN, storage, media

- Network (re-probed 2026-12-30 UTC): Wi-Fi `wlp3s0` type 1 up/carrier 1, PCI `0x17cb:0x1103`, driver `ath11k_pci`, NetworkManager connected/associated (`5.18 GHz`, `432.4 Mb/s`, link quality `69/70`); Ethernet `end0` type 1 down/carrier 0, supports `10/100/1000/2500baseT`; Bluetooth `hci0` Type Primary Bus UART, UP RUNNING, HCI/LMP 5.3, Qualcomm; `nmcli` reports `wlp3s0:wifi:connected`, `end0:ethernet:unavailable`, CAN unmanaged; `nmcli`, `bluetoothctl`, `ethtool`, `/usr/sbin/ip`, and `tc` are present. (Sanitized: SSID/address/MAC omitted.)
- CAN-FD: `can0`, `can1`, `can2` are `gs_usb` SocketCAN netdevs with sysfs `type 280` (AF_CAN), USB `3-1:1.0`, CAN-FD timing parameters, clock 240 MHz, MTU 16, flags `0x40080`, currently `DOWN`/`STOPPED`; `ip -details link show can0` reports DOWN/STOPPED; `gs_usb` and `can_dev` modules are loaded; `socket(AF_CAN)` create/bind succeeds from Python; no `can-utils` installed. `/dev/ttyACM0` is the CDC ACM interface of the same composite USB device and is aliased `/dev/ttySTM0`.
- Storage/media: available block devices include eMMC (`mmcblk0`) and loop devices; `/dev/video32` and `/dev/video33` exist (`root:video 0660`). Do not treat these as Meadow MCU features.

#### 2.5.7 Remaining verification blockers

Live-verified on 2026-12-28 (V1) and 2026-12-29/30 (V2): board identity via `MEADOW_DEVICETREE_PATH` container override; companion sketch compile (`arduino-cli compile --profile default`) and OpenOCD `flash_sketch.cfg` flash (V1 and V2 sketches; V2 150,784 bytes flash / 14%, 57,324 bytes RAM / 21%); Bridge probe `meadow/ventunoq/v1/info` (state Available, protocol `meadow/ventunoq/v1`, companion available); LED matrix `begin`/`frame`/`clear`/`end` RPCs for logo and corner/orientation frames with `LED_MATRIX_EXIT=0`; root-container runtime path with a runtime-only .NET 8 container image and router/device-tree mounts; diagnostics sample completion (`Diagnostics complete.`, model/OS/capabilities, 40 pins, Bridge Available, 12 Linux LED toggles/readbacks, all unsupported-path and Bridge guard checks PASS); live V1 parity harness exercising all 16 V1 companion methods plus live error paths (application codes `1001`-`1007`, router missing method `2`, RPClite malformed `0xFD`, 300-byte request router code `6`, `info` succeeding afterward); OpenOCD `flash_sketch.cfg` MCU flash/reset recovery with a subsequent `--info` returning `meadow/ventunoq/v1`; live V2 companion probe verifying V1 `info`/`analog/read` preserved, DAC valid pins 14/15 true / invalid pin 13 `1001` / raw 4096/-1 `1002` / ADC readback tracking on `A0`/`A1` (`0` -> ~`26`, `4095` -> `4055`, reset -> `26`); UART unconfigured `1011`, invalid framing `1002`, `115200 8N1` configure true, empty write `0`, `abc` write `3`, 65-byte write `1002`, `available` `0`, short read empty, read 65 `1002`, `clear`/`close` true, post-close write `1011`, `9600 7E2` configure/close true; McLed `(0,0,true)`/`(3,2,false)` true and invalid index/channel `1002`; matrix grayscale bits/frame/clear/end, binary frame/clear, invalid lengths/levels, and pre-begin/post-end `1006`; live topology probe (`wlp3s0` connected via `ath11k_pci`, `end0` 2.5 GbE hardware down/no carrier, `hci0` UP RUNNING HCI/LMP 5.3, `can0`/`can1`/`can2` AF_CAN `gs_usb` DOWN/STOPPED); and `gpiochip2` line 79 `Home Key` active-low / line 69 `Sleep Button` active-high both `[used]` by `gpio-keys` and busy to `gpioget`. Local verification: `Meadow.Linux` builds with `-warnaserror` (0 warnings / 0 errors) and Linux unit suite passes 466 / 0 failed / 0 skipped.

The relay/I2C device path is **blocked/open**: on Qwiic bus `1` at relay address `0x11`, live `i2c/read`, `i2c/write`, and `i2c/exchange` all returned application error `1005`; a 1..127 address scan on buses `1`, `0`, and `2` configured each bus but found zero ACK addresses; the relay sample reached Bridge `Available` and loaded all four digit frames, then failed at `i2c/write` `1005` when initializing the relay at `0x11` (not a successful relay cycling run). Verify physical relay connection/power/cable/address, Qwiic connector, and pull-ups before claiming relay parity.

The following remain unverified and must be resolved (or explicitly marked unsupported) before claiming full support: successful I2C device transfer and relay cycling; SPI loopback/external protocol checks; ADC/PWM electrical calibration; calibrated DAC voltage/DMM/scope tolerance on `A0`/`A1` (ADC readback tracking is verified; nominal 3.3 V reference is uncalibrated); UART physical transmit/receive/loopback framing on D0/D1 (not jumpered; RPC path is verified); physical MCU RGB LED illumination/color ordering/brightness/boot state; LED matrix physical orientation/brightness/grayscale/clear visuals; physical Linux user-button press/release/edge/debounce and live gpiod access (kernel `gpio-keys` owns lines 79/69; implementation treats line 79 as active-low per device tree); live timeout/disconnect/`1008`/`1009` error paths; effective `remoteocd` flash address and duplicate `boards.txt` resolution; App Lab/IDE-managed deployment flow and .NET/Meadow descendant behavior outside the verified container path (host/stock App Lab `.NET` availability unresolved); VENTUNO Q PWM header pin set and LED-pin conflicts; complete 40-pin HAT pin/controller map and Bluetooth UART conflict mapping (`HatHeader` is explicit unsupported/conflict guards only); CAN-FD bitrate/data-bitrate/sample-point bring-up, transceiver loopback, and two-node traffic (`can0`/`can1`/`can2` are DOWN/STOPPED; no hardware CAN frames exchanged); and physical checks (matrix orientation/brightness/grayscale, relay contacts/indicators, MCU RGB LED visuals).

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
| Linux user button | gpiochip label/number, line 79 confirmation, active polarity, edge/debounce behavior, ownership | VENT-105 | Verified device-tree/`gpioinfo`: line 79 `Home Key` active-low (60 ms debounce, wakeup) and line 69 `Sleep Button` active-high, both owned by kernel `gpio-keys`, busy to `gpioget`; physical press/release/edge/debounce and live gpiod input verification still required |
| 40-pin HAT | Full pin map, gpiochip(s), I2C/SPI/UART controllers, device nodes, Bluetooth UART conflicts on pins 8/10/11/36 | VENT-106 | Sanitized topology/pinout mapping and conflict tests; currently unverified (`HatHeader.MappingVerified == false`, conflict pins `{8,10,11,36}` enforced as explicit guards) |
| CAN-FD | Interface name, kernel module/overlay, bitrate/data bitrate, sample point, FD frame support, permissions | VENT-107 | Probed topology: `can0`/`can1`/`can2` `gs_usb` AF_CAN (`type 280`), USB `3-1:1.0`, CAN-FD timing/clock 240 MHz, MTU 16, DOWN/STOPPED, unmanaged by NetworkManager, no `can-utils`; `AF_CAN` create/bind succeeds; bitrate/data-bitrate/sample-point bring-up and loopback/two-node tests still required |
| Network/OS capabilities | Wi-Fi, Bluetooth, Ethernet, storage, display/USB/NVMe support actually exposed by the OS | VENT-108, VENT-109 | Probed OS topology: `wlp3s0` Wi-Fi connected via `ath11k_pci` (PCI `0x17cb:0x1103`), `end0` 2.5 GbE hardware down/no carrier, `hci0` Bluetooth UP RUNNING HCI/LMP 5.3 (Qualcomm); `Device.Capabilities` reports only Analog/Network(WiFi/Ethernet)/Storage and Bluetooth is documented separately |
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

The VENTUNO Q companion sketch and `ArduinoVentunoQCompanion` wrapper are implemented and mock-tested. On 2026-12-28/29, companion compile/flash, live `info`, `matrix/*`, diagnostics, a live V1 harness exercising all 16 V1 methods plus router/application error paths, and a V2 probe of DAC/UART/McLed/matrix-grayscale methods were verified on hardware; request-size limits (256-byte request/64-byte chunk) and live router codes `2`, `0xFD`, and `6` were verified, and MCU flash/reset recovery was verified. The V2 sketch registers **26 methods total** (16 V1 + 10 V2) under `meadow/ventunoq/v1`. Successful I2C device transfer remains open: relay `0x11` on Qwiic bus `1` returned `1005` and the address scan found zero ACK addresses. They provide parity with the UNO Q method set plus V2 extensions under the separate `meadow/ventunoq/v1` namespace:

| Method | Purpose | VENTUNO Q validation notes |
| --- | --- | --- |
| `meadow/ventunoq/v1/info` | Return protocol version string | Must return exactly `meadow/ventunoq/v1` |
| `meadow/ventunoq/v1/digital/configure` | Configure header pin direction/pull mode | Validate VENTUNO Q header pins/modes |
| `meadow/ventunoq/v1/digital/write` | Write header digital output | Reject invalid pins and conflicts as documented |
| `meadow/ventunoq/v1/digital/read` | Read header digital input | Return boolean state |
| `meadow/ventunoq/v1/analog/read` | Read 12-bit ADC channel on `A0`–`A5` | Validate raw range `0..4095`; scale in .NET using board-specific resolution/reference |
| `meadow/ventunoq/v1/pwm/write` | Write PWM duty | Implemented duty range `0..255` on verified overlay header pins `D3`, `D5`, `D6`, `D9`, `D11`; `D10` rejected (`1003`) pending the `PC6`/`PG2` official-set discrepancy |
| `meadow/ventunoq/v1/spi/configure` | Configure header SPI bus | Validate bus `0`/mode/speed for `SPI` (`spi2`); `SPI1` is not exposed in V1 |
| `meadow/ventunoq/v1/spi/transfer` | Full-duplex SPI transfer | Enforce request/payload limits; chunk in .NET wrapper |
| `meadow/ventunoq/v1/i2c/configure` | Configure header or Qwiic I2C bus | Validate buses `0` (`Wire`/header), `1` (`Wire1`/Qwiic), `2` (`Wire2`) and speed |
| `meadow/ventunoq/v1/i2c/write` | I2C write | Validate 7-bit address, bus configured, payload limits |
| `meadow/ventunoq/v1/i2c/read` | I2C read | Validate bus configured, address, length, returned count |
| `meadow/ventunoq/v1/i2c/exchange` | I2C write-then-read | Handle write/read limits and repeated-start caveats documented for the core |
| `meadow/ventunoq/v1/matrix/begin` | Initialize MCU LED matrix | Verify VENTUNO Q matrix API |
| `meadow/ventunoq/v1/matrix/frame` | Write packed matrix frame | Validate exact 13-byte row-major LSB-first frame length and begun state; physical orientation/grayscale remains a hardware check |
| `meadow/ventunoq/v1/matrix/clear` | Clear matrix | Validate begun state; sends 13 zero bytes via `matrixWrite` |
| `meadow/ventunoq/v1/matrix/end` | End matrix session | Reset local begun state and grayscale bits |
| `meadow/ventunoq/v1/matrix/grayscale-bits` | Configure matrix grayscale depth | Validate `1..3` bits and begun state; resets on begin/end |
| `meadow/ventunoq/v1/matrix/grayscale-frame` | Write 104-byte grayscale frame | Validate exactly 104 bytes, begun state, configured bits, and each pixel `<= (1 << bits) - 1` |
| `meadow/ventunoq/v1/dac/write` | Write 12-bit DAC raw value | Validate logical pin `14`/`15` (`A0`/DAC0, `A1`/DAC1) and raw `0..4095`; returns `1010` if DAC not enabled; ADC readback verified, calibrated voltage open |
| `meadow/ventunoq/v1/uart/configure` | Configure MCU `Serial1` on `D0`/`D1` | Validate baud `1..4,000,000`, data bits `5..8`, parity None/Odd/Even, stop bits 1/2; calls `Serial1.begin(baud, config)` |
| `meadow/ventunoq/v1/uart/write` | Write up to 64 UART bytes | Require configured UART; chunk in .NET wrapper; return bytes written (0 for empty payload); `1011` on failure/unconfigured |
| `meadow/ventunoq/v1/uart/read` | Non-blocking read up to 64 UART bytes | Require configured UART; validate length `0..64`; return available bytes (possibly empty) |
| `meadow/ventunoq/v1/uart/available` | Query available UART bytes | Require configured UART; return `Serial1.available()` |
| `meadow/ventunoq/v1/uart/clear` | Drain UART RX buffer | Require configured UART; drain available bytes and return `true` |
| `meadow/ventunoq/v1/uart/close` | Close MCU UART | Call `Serial1.end()` if configured, clear configured state, return `true`; post-close operations return `1011` |
| `meadow/ventunoq/v1/mcled/write` | Write active-low MCU RGB LED channel | Validate led index `0..3` and channel `0=red/1=green/2=blue`; `on=true` drives pin LOW; `1012` if mapping unavailable |

Companion constraints:

- Use `Bridge.provide(...)` / `provide_safe(...)` registration; keep handlers short and never call back into Bridge or `Monitor`/`Serial` inside a handler.
- Keep the 256-byte request limit and 64-byte SPI/I2C chunk limits until VENTUNO Q firmware proves different values. Document any difference discovered in VENT-001.
- Expose application error codes consistently with UNO Q where semantics match (invalid pin/parameter, unsupported bus, not configured, matrix state, analog error, setup incomplete), and document VENTUNO Q-specific differences.
- Do not modify or broaden `meadow/unoq/v1`; the VENTUNO Q companion is a separate sketch with VENTUNO-specific validation and board documentation.

### 4.4 Samples and relay parity

- Separate VENTUNO Q diagnostics, LED matrix, and relay+matrix sample projects and deploy scripts are implemented and build with warnings as errors. The LED matrix sample full deploy (companion compile/flash + run) and app-only logo/corner runs were live-verified on 2026-12-28 with exit 0; diagnostics completed live (`Diagnostics complete.`). The relay sample's live run reached Bridge `Available` and loaded all four digit frames, then failed initializing relay `0x11` with `i2c/write` `1005` (not a successful relay cycle); relay I2C device transfers and physical relay/matrix observations remain open. Sample docs distinguish implemented/mock-tested/live-verified behavior from hardware-open items.
- Relay sample parity, if ported to VENTUNO Q:
  - Qwiic I2C bus `1`, relay address `0x11`, default hold `5` seconds per channel;
  - local `Meadow.*` `1.0.0.0` assemblies paired with `4-ChannelSpdtRelay.dll` `2.5.0.0`;
  - explicit relay address configuration and startup firmware-version logging;
  - verify the VENTUNO Q Qwiic bus mapping and relay controller firmware on hardware before claiming parity.
- Physical relay contact/indicator behavior and physical LED matrix orientation/brightness/clear behavior require visual observation on hardware; RPC/register success alone is not physical verification.

### 4.5 Deployment and documentation conventions

- Deploy scripts must require or derive target settings; do not hardcode a device, SSH user, key path, remote staging path, container image, OpenOCD path/config, or GPIO chip path.
- Required target parameters: `-Device`, `-RemoteRoot` (non-root absolute path), and `-ContainerImage` (an image on the board providing the .NET 8 runtime; host and stock App Lab `.NET` availability is unresolved).
- Optional container/runtime parameters: `-ContainerDotnet` (container entrypoint, default `dotnet`, validated with `Assert-SingleQuoteSafe`) and `-Dotnet` (local publish executable, default `dotnet`).
- Optional SSH parameters: `-User` (omit to use the SSH target without an explicit user) and `-IdentityFile` (omit to use the SSH agent/config; do not pass `-i` or `IdentitiesOnly`).
- Sketch deployment parameters (for example `-OpenOcd`, `-OpenOcdDir`, `-OpenOcdConfig`, `-GpioChipPath`, or VENTUNO Q equivalents discovered in VENT-001) are required unless `-SkipSketchDeploy` is used.
- Reject single quotes and line breaks in shell-interpolated paths/names with an `Assert-SingleQuoteSafe` style check before constructing remote shell commands.
- Use generic placeholders in docs and illustrative logs; replace captured personal paths, hostnames, timestamps, and device-specific verification claims with generic examples and explicit expectations.
- Do not assume UNO Q's OpenOCD flash offsets, loader filenames, `/dev/gpiochip1`, container image, or App Lab layout on VENTUNO Q. The VENTUNO Q scripts use the verified FQBN/variant and `flash_sketch.cfg`, and run `docker run --rm --user 0:0` with the host `/sys/firmware/devicetree/base` mounted at `/run/meadow/device-tree` (ro) plus `MEADOW_DEVICETREE_PATH=/run/meadow/device-tree`, router socket, staged app `/app` (ro), and environment variables; no `--privileged` flag or host runtime mounts. Docker masks `/sys/firmware` inside the container, so the alternate device-tree mount path and environment override are required for board detection.

---

## 5. Phase V1 — Initial VENTUNO Q support (UNO Q parity)

**Goal:** Deliver a working initial VENTUNO Q platform with board identity/detection, platform selection, Linux MPU platform, Bridge/companion verification, UNO headers/ADC/PWM/SPI/I2C/Qwiic/matrix parity, diagnostics, deployment documentation, samples if verified, and mock-transport tests.

### VENT-001 — Hardware discovery and sanitized baseline

- [ ] Verify every item in section 3 on an actual VENTUNO Q board.
- [x] Record sanitized facts in `Source/implementations/linux/arduino-ventuno-q.md` (mirroring `arduino-uno-q.md`): exact device-tree tokens, OS, core/FQBN, router service/socket/serial node, bus/controller mapping, ADC/DAC/PWM/SPI/UART details, matrix/RGB LED APIs, Linux user button/HAT/CAN-FD topology, and deployment/flashing flow. (Sanitized baseline recorded; unresolved items are explicitly marked.)
- [ ] Resolve blocking unknowns or explicitly mark features as unsupported until resolved. Do not guess pin maps, bus numbers, permissions, or offsets.
- [x] Verify that no UNO Q-specific compatible/model tokens match VENTUNO Q. (Board and platform-selection tests reject `arduino,imola` and UNO Q model fallback while selecting `ArduinoVentunoQ` only for `arduino,monza`/VENTUNO Q model.)

**Acceptance:** Sanitized baseline document contains concrete, reproducible discoveries and no personal device names, local paths, SSH keys, or captured local-only details.

### VENT-002 — Platform identity, detection, selection, and Linux MPU platform

- [x] Add `ArduinoVentunoQBoard` identity validation using verified device-tree compatible/model tokens. Reject mismatches early with `PlatformNotSupportedException` naming detected values.
- [x] Add `ArduinoVentunoQDeviceInfo` / platform OS reporting the verified model name.
- [x] Add a distinct `Meadow.ArduinoVentunoQ` platform-selection case in `MeadowOS` under `EmbeddedLinux`; add selection tests that prove UNO Q selects `Meadow.ArduinoUnoQ` and VENTUNO Q selects `Meadow.ArduinoVentunoQ` independently.
- [x] Implement `ArduinoVentunoQ : Linux` exposing only verified Linux MPU-owned resources for the initial scope; if no Linux-controlled pin/bus is verified for V1, keep the Linux path identity/capability/guard-only until V2 tasks add the user button/HAT/CAN-FD. (V1 exposes the verified 12 PCA9635 Linux LED channels and guards unsupported Linux GPIO/buses.)
- [x] Report `DeviceCapabilities` from verified Linux MPU facts only. Keep MCU capabilities (ADC/PWM/GPIO/buses/matrix) out of `Device.Capabilities` and report Bridge availability through `BridgeStatus`.
- [x] Guard local Linux I2C/SPI creation for MCU-owned header buses and analog/PWM creation for MCU-owned channels with clear `PlatformNotSupportedException` messages. Guard direct access to the verified router-owned serial node(s) and exclude them from generic serial enumeration.
- [x] Add board-validation, capabilities, platform-selection, and serial/guard unit tests.
- [x] Update public XML documentation for the new platform.

**Acceptance:** Wrong-board detection, platform selection, capability reporting, and unsupported-path guards are covered by unit tests with no physical hardware; `Meadow.Core` and `Meadow.Linux` build with warnings as errors.

### VENT-003 — Reuse/extend Bridge transport and lifecycle test infrastructure

- [x] Reuse `ArduinoRouterClient`, `IBridgeTransport`, Bridge exception types, and the atomic bridge-status/probe lifecycle pattern for VENTUNO Q without copying UNO Q-specific protocol constants into shared transport code.
- [x] Add VENTUNO Q Bridge probe status (`ArduinoVentunoQBridgeStatus` or shared generic status type if extraction is clean) with `NotInitialized`, `Unavailable`, and `Available` states, socket path, protocol version, and actionable unavailable reason.
- [x] Implement `TryInitializeBridge()` probing `meadow/ventunoq/v1/info` with a bounded probe timeout, disposing failed probes, and never falling back or throwing for expected unavailable conditions.
- [x] Ensure `Pins` exposes Bridge-backed header pins only when Bridge support is available; `GetPin` for header pins while unavailable throws a clear reason.
- [x] Extend mock transport tests for success, timeout, cancellation, disconnect/reconnect, missing method, protocol mismatch, socket permission failure (via injected transport), and concurrent callers.

**Acceptance:** Mock-transport Bridge tests cover lifecycle, reconnect, errors, and concurrency; no direct serial access occurs; UNO Q Bridge tests remain unchanged and passing.

### VENT-004 — VENTUNO Q companion sketch and `meadow/ventunoq/v1` protocol

- [x] Add the separate companion sketch (`Source/implementations/linux/companion/ArduinoVentunoQMeadowBridge/`) targeting the verified VENTUNO Q FQBN/core with a pinned `sketch.yaml` profile. (Files exist and are mock-wrapper-tested; on 2026-12-28 the V1 sketch compiled with `arduino-cli compile --profile default` and flashed via OpenOCD `flash_sketch.cfg`, with live `meadow/ventunoq/v1/info`, `matrix/begin|frame|clear|end`, diagnostics, and a parity harness over all 16 V1 methods plus router/application error paths verified on hardware; on 2026-12-29 the V2 sketch (26 methods total: 16 V1 + 10 V2) compiled/flashed cleanly and live V2 DAC/UART/McLed/matrix-grayscale probes verified. Successful I2C device transfer/relay path remains hardware-open at bus 1 address `0x11` with `1005` and zero ACK scan addresses.)
- [x] Implement the 16 parity RPC methods from section 4.3 plus the V2 extension methods (`dac/write`, `uart/configure|write|read|available|clear|close`, `mcled/write`, `matrix/grayscale-bits`, `matrix/grayscale-frame`) with `Bridge.provide(...)` / `provide_safe(...)`, short handlers, and no Bridge/Monitor/Serial calls inside handlers.
- [x] Apply VENTUNO Q-specific validation: verified header pin map, 12-bit ADC range for `A0`–`A5`, verified PWM-capable pin set, verified SPI/I2C controller/bus mapping, DAC pins `14`/`15` raw `0..4095`, UART framing/chunk limits, McLed index/channel, matrix 13-byte binary / 104-byte grayscale frame/state validation.
- [x] Document complete method table, payload limits, startup order, failure semantics, application/router/RPClite error codes (`1001`–`1012`), wiring/loopback notes, grayscale framing, and deployment/flashing flow.
- [x] Add `.NET` companion wrapper `ArduinoVentunoQCompanion` with method constants under `meadow/ventunoq/v1`, local argument validation, chunking (SPI/I2C/UART), DAC conversions, McLed/matrix grayscale validation, and explicit exception propagation.
- [x] Mock tests cover every method success and local validation errors, sketch error propagation, router missing-method `2`, timeout, disconnect, and protocol-version mismatch.

**Acceptance:** Companion compiles for the verified VENTUNO Q target; wrapper tests cover all methods and failures with mock transport; protocol namespace is isolated from `meadow/unoq/v1`.

### VENT-005 — Bridge-backed logical pins, ports, and buses (parity)

- [x] Model VENTUNO Q header logical pins (`D0`–`D21`, `A0`–`A5`) as Bridge-backed pins only, never `LinuxFlexiPin`/gpiod pins.
- [x] Implement Bridge-backed digital output/input, analog input/array, PWM, SPI, and I2C wrappers/buses with VENTUNO Q pin metadata and explicit latency/error semantics.
- [x] ADC scaling uses VENTUNO Q's verified resolution (12-bit official; raw range `0..4095` implemented; live `analog/read` returned in-range raw values on `A0`–`A5`; electrical calibration remains in section 9) rather than UNO Q's 14-bit constant.
- [x] PWM metadata and validation use the verified VENTUNO Q overlay header set (`D3`, `D5`, `D6`, `D9`, `D11`, fixed 500 Hz) and reject non-PWM pins including `D10` before RPC (pending hardware resolution of `D10`/`PC6`/`PG2`).
- [x] SPI/I2C metadata and bus validation use verified VENTUNO Q controller/bus mapping (SPI bus 0; I2C buses 0–2); preserve payload limits and chunking.
- [x] Bridge failure never triggers local gpiod/spidev/i2c fallback.
- [x] Add mock tests for every port/bus operation, unsupported overloads, invalid pins/modes, analog scaling boundaries, PWM validation, SPI/I2C chunking and protocol validation, and disconnect/timeout behavior.

**Acceptance:** Mock-transport tests cover pinout exposure (with/without Bridge), all supported operations, unsupported paths, and failure propagation; no local fallback path exists.

### VENT-006 — MCU 8×13 LED matrix parity

- [x] Confirm VENTUNO Q core's `Arduino_LED_Matrix` API/version and frame format during VENT-001; confirm whether UNO Q's 13-byte packing and any library helper bugs apply. (Core 0.1.3 exposes `matrixWrite`/grayscale helpers; companion uses direct `matrixWrite` with 13-byte `uint32_t[4]` frame to avoid helper OOB concerns.)
- [x] Implement matrix methods in `meadow/ventunoq/v1`: `matrix/begin`, `matrix/frame`, `matrix/clear`, `matrix/end`, with begun-state and exact frame-length validation in both sketch and .NET wrapper.
- [x] Document logical geometry/orientation, frame packing, bounds/state errors, and physical mounting caveat.
- [x] Add mock tests for begin/frame/clear/end success, invalid frame length, frame/clear before begin, sketch error propagation, local begun-state reset after end/error, missing method, timeout, and disconnect.
- [ ] Hardware verification: send known logo/orientation frames through the companion, confirm RPC success, and perform visual orientation/brightness/clear checks on a physically observed board. (2026-12-28: RPC success for logo and corner/orientation frames verified live with `LED_MATRIX_EXIT=0`, and harness `begin`/`frame`/`clear`/`end` plus frame-before-begin `1006` verified; visual orientation/brightness/clear observation remains open.)

**Acceptance:** Mock tests cover all matrix paths; hardware verification records both RPC outcomes and any visual/physical limitations explicitly. Physical orientation/brightness remains open until visually confirmed.

### VENT-007 — Diagnostics and test coverage

- [x] Add a VENTUNO Q diagnostics sample under `Source/implementations/linux/samples/` (separate project) that prints model, platform, capabilities, Bridge status, exposed pins/ports, and exercises supported Bridge/Linux paths while confirming unsupported calls fail cleanly. (`samples/ArduinoVentunoQDiagnostics`; build passes with `-warnaserror`; live run completed on 2026-12-28 with `Diagnostics complete.`, 40 pins, Bridge Available, 12 LED toggles/readbacks, and all unsupported/Bridge checks PASS.)
- [x] Add/extend unit tests for board detection, platform selection, capabilities, guards, Bridge probe/lifecycle, companion methods, Bridge-backed ports/buses, matrix behavior, and deployment-script validation.
- [x] Run builds with warnings as errors and the full Linux unit test suite. (2026-12-29: `Meadow.Linux` builds with `-warnaserror` (0 warnings / 0 errors); Linux unit suite **466 passed / 0 failed / 0 skipped**; VENTUNO Q sample projects build with `-warnaserror`.)
- [x] Record sanitized local build/test results and sanitized on-hardware diagnostics output. (Local build/test results are recorded here: 466 passed / 0 failed / 0 skipped and `-warnaserror` builds passed. On 2026-12-28 the diagnostics sample ran on hardware and reported board identity/OS/capabilities, 40 pins, Bridge `Available` with companion available, 12 Linux LED toggles/readbacks, all unsupported-path and Bridge guard checks PASS, and `Diagnostics complete.`; sanitized summary is recorded in `Source/implementations/linux/arduino-ventuno-q.md`.)

**Acceptance:** Diagnostics runs with evidence on an actual VENTUNO Q; unit tests do not require hardware; unsupported API checks produce clear errors with no device-node side effects.

### VENT-008 — Samples, deployment scripts, and documentation parity

- [x] Add separate VENTUNO Q sample projects (diagnostics, LED matrix, and relay+matrix) with separate deploy scripts and generic parameter validation. (Builds pass with `-warnaserror`; LED matrix full deploy live-verified on 2026-12-28; diagnostics live run completed with `Diagnostics complete.`; relay-sample live run reached Bridge `Available`/frame loading then failed relay init with `i2c/write` `1005`, not a successful relay cycle.)
- [x] If relay+matrix sample is included, preserve relay behavior parity: Qwiic bus `1`, address `0x11`, hold `5` seconds, local `Meadow.*` `1.0.0.0` + `4-ChannelSpdtRelay.dll` `2.5.0.0`, explicit address configuration, firmware logging, and cleanup.
- [x] Deploy scripts require `-Device`, `-RemoteRoot`, and `-ContainerImage`; optionally accept `-User`/`-IdentityFile` and `-ContainerDotnet`/`-Dotnet`; require sketch deployment parameters unless `-SkipSketchDeploy`; validate shell-interpolated paths/names against single quotes/line breaks.
- [x] No default device names, personal key paths, remote paths, container image tags, OpenOCD paths/configs, or GPIO chip paths in scripts/docs. Use `<device>`, `<board-user>`, `<identity-file>`, `<remote-root>`, `<container-image>`, `<openocd>`, `<openocd-dir>`, `<openocd-config>`, `<gpio-chip-path>`, and VENTUNO-specific placeholders discovered in VENT-001.
- [x] Documentation covers capability matrix (Linux MPU vs MCU/Bridge), unsupported/reserved paths, permissions/socket access, companion build/deploy/startup-order/failure behavior, sample usage, and troubleshooting using generic illustrative output.
- [x] Validate static how-to pages/links/anchors if HTML docs are included. (Validated after the VENTUNO Q documentation cleanup.)

**Acceptance:** Scripts fail early on missing required parameters or unsafe path quoting; docs contain no personal/local setup values; sample/deploy behavior is documented and verified on hardware where applicable.

**V1 exit criteria:**

- [x] `Meadow.Core`, `Meadow.Linux`, diagnostics, samples, and tests build with 0 warnings/0 errors under the repository's warnings-as-errors settings. (2026-12-28 evidence recorded above; `Meadow.Linux` and all three VENTUNO Q samples built with `-warnaserror`.)
- [x] All mock-transport unit tests pass; no test requires hardware. (2026-12-29: 466 passed / 0 failed / 0 skipped.)
- [x] Board detection rejects non-VENTUNO Q hardware and UNO Q detection/protocol behavior is unchanged. (Unit/mock tests cover rejection and independent selection; live container board detection also verified via `MEADOW_DEVICETREE_PATH`.)
- [ ] Bridge probe, all 16 parity RPC methods, header ports/buses, ADC/PWM/SPI/I2C/Qwiic/matrix, and unsupported-path guards are verified on hardware and documented with sanitized evidence. (2026-12-28 partial: live Bridge probe, diagnostics, LED matrix, and parity harness verified `info`, digital D13/D2, analog A0-A5 raw, PWM D3 and `1003` rejects, SPI RPC/chunking, I2C configure/error paths, matrix, router codes `2`/`0xFD`/`6`, and unsupported guards. Still open: successful I2C device transfer/relay path — Qwiic bus 1 address `0x11` returned `1005` and a 1..127 scan on buses 1/0/2 found zero ACK addresses; SPI loopback/electrical checks; ADC/PWM electrical calibration; timeout/disconnect/`1008`/`1009` live paths.)
- [x] No MCU-owned resource can fall back to local Linux GPIO/I2C/SPI/sysfs. (Implementation guards and mock tests verify no fallback path.)
- [ ] Physical-only checks (matrix orientation/brightness/clear, relay contact/indicator behavior) are either performed and recorded or explicitly documented as open limitations. (Explicitly documented as open limitations; not yet physically observed. The live relay sample did not reach relay cycling because `0x11` failed with `1005`; physical relay/I2C connection/power/cable/address/Qwiic connector/pull-ups still need verification.)

---

## 6. Phase V2 — Majority VENTUNO Q device-feature coverage roadmap

These features extend the initial parity deliverable. Each task requires mock tests, hardware verification, and sanitized documentation. If an API abstraction does not exist in `Meadow.Core`/`Meadow.Linux`, implement or extend the abstraction as part of the task or an explicitly reviewed prerequisite.

### VENT-101 — MCU DAC (`DAC0`/`DAC1` on `A0`/`A1`)

- [x] Verify DAC APIs/resolution/reference and `A0`/`A1` sharing with ADC in the installed VENTUNO Q core. (Live probe: `dac/write` accepts logical pins 14/15 and raw `0..4095`; invalid pin 13 -> `1001`, raw 4096/-1 -> `1002`; ADC readback on `A0`/`A1` tracked writes `0` -> ~`26`, `4095` -> `4055`, reset -> `26`. Calibrated reference/voltage tolerance remains open.)
- [x] Add a Meadow.Core DAC abstraction if none exists (currently Meadow.Core has no DAC abstraction), or extend an approved existing contract. (Reused sibling `Meadow.Contracts` `IAnalogOutputController`, `IAnalogOutputPort`, `AnalogPortBase`, and `AnalogChannelInfo` without editing the contracts repository.)
- [x] Add `meadow/ventunoq/v1/dac/*` RPC method(s) with explicit pin/channel validation, raw/voltage conversion, and error codes. (`dac/write(pin, rawValue)`; `DacErrorCode = 1010`, pin/raw validation `1001`/`1002`; wrapper `DacRawToVoltage`/`DacVoltageToRaw` use 12-bit `0..4095`, nominal 3.3 V, finite positive reference validation, and `AwayFromZero` rounding.)
- [x] Add `ArduinoVentunoQ` Bridge-backed DAC port creation; reject non-DAC pins and (if required) conflict with analog input. (`CreateAnalogOutputPort` accepts only `A0`/DAC0 logical pin 14 and `A1`/DAC1 logical pin 15; non-DAC pins rejected; DAC pins are reserved against duplicate DAC ports and active analog input ports, and analog input creation rejects DAC-reserved pins; no Linux IIO/GPIO fallback.)
- [ ] Document resolution/reference and conflict behavior; add mock tests and hardware voltage/scope verification. (Docs, conflict behavior, mock tests (13 DAC/LED tests plus companion conversion/validation tests), and live ADC readback tracking are complete; calibrated voltage/DMM/oscilloscope tolerance on hardware remains open.)

**Acceptance:** Mock tests cover conversion boundaries, invalid pins/values, RPC/state errors, and disconnect/timeout; hardware output matches expected voltage within documented tolerance. (Mock coverage passes; live RPC/ADC readback tracking verified; calibrated hardware voltage tolerance remains **hardware-open**.)

### VENT-102 — MCU UART on `D0`/`D1` (`Serial1`)

- [ ] Verify `Serial1` behavior on `D0`/`D1`, framing options, buffer limits, and pin conflicts. (Live RPC probe verified framing validation/limits: baud `1..4,000,000`, data bits `5..8`, parity None/Odd/Even, stop 1/2; `115200 8N1` and `9600 7E2` configure/close; 65-byte write/read `1002`; unconfigured/closed `1011`; no `/dev/tty*` fallback. D0/D1 are not jumpered, so physical transmit/receive/loopback framing remains open.)
- [x] Decide the public .NET contract: reuse `ISerialPort`/`SerialPortBase` through a Bridge-backed port, or add an approved MCU UART contract without pretending it is a Linux serial device. (`BridgeUartSerialPort : ISerialPort`/`SerialPortBase` for `Serial1`/`D0`/`D1`; non-MCU names delegate to base `Linux.CreateSerialPort`, `/dev/ttySTM0` stays reserved; no local serial-node fallback.)
- [x] Add companion RPC methods for UART configure/write/read or session-based streaming with request-size limits, non-blocking/timeout behavior, and explicit error codes. (`uart/configure|write|read|available|clear|close`; 64-byte chunks; `UartErrorCode = 1011`; `uart/read` non-blocking; empty write -> `0`; read length `0` requires empty; malformed/oversized results rejected.)
- [x] Ensure the Bridge-backed UART never conflicts silently with digital GPIO on `D0`/`D1`; document and test conflicts. (D0/D1 are logical pins `0`/`1`; one UART session at a time; GPIO use on D0/D1 while UART open or opening UART while D0/D1 GPIO active throws explicit `PlatformNotSupportedException`/`InvalidOperationException` messages with no `/dev/tty*` fallback; covered by mock tests and docs.)
- [ ] Add mock tests for configuration, data transfer, framing, buffer limits, missing companion, timeout, and disconnect; verify hardware loopback. (Mock tests complete: 14 UART tests plus companion/protocol coverage; live RPC paths and `1002`/`1011` errors verified; hardware D0/D1 loopback and physical framing remain open because D0/D1 are not jumpered.)

**Acceptance:** Mock tests cover all UART operations/errors; hardware loopback confirms byte transfer and framing; no local serial-node or `/dev/tty*` fallback is used for the MCU UART. (Mock tests/no-fallback verified and live RPC path verified; hardware loopback/framing remains **hardware-open**.)

### VENT-103 — Four MCU RGB LEDs (active-low)

- [x] Verify exact pins, active-low drive, core API, brightness/PWM capability, and boot state in VENT-001/VENT-101 discovery. (Overlay lists 12 active-low `builtin-led-gpios` in order `GPIOG6`, `GPIOK2`, `GPIOG3`, `GPIOD10`, `GPIOK1`, `GPIOG4`, `GPIOG5`, `GPIOK0`, `GPIOD11`, `GPIOG8`, `GPIOC6`, `GPIOG2`; companion maps `LED1_R`..`LED4_B` with `pinMode(OUTPUT)` and active-low `digitalWrite(pin, on ? LOW : HIGH)`. Physical illumination/color ordering/brightness/PWM/boot state remain hardware-open; brightness/PWM output is not exposed and unsupported APIs throw explicit errors.)
- [x] Add VENTUNO Q-compatible companion RPC methods for the 4 MCU RGB LEDs (state and brightness/color as supported) under `meadow/ventunoq/v1`. (`mcled/write(ledIndex, channel, on)` validates index `0..3`, channel `0=red/1=green/2=blue`, returns `1012` when mapping unavailable and `1002` for invalid index/channel; no brightness/PWM claim.)
- [x] Model LEDs as MCU-owned Bridge resources only (never Linux sysfs/gpiod fallback); expose pin/port APIs consistent with Meadow conventions and document active-low behavior. (`McLedPin` exposes `LedIndex`, `Channel`, `ActiveLow => true`, `Color`; `Pins.McLed1Red`..`McLed4Blue`; `CreateDigitalOutputPort` routes to `McLedOutputPort`; logical `State=true` drives active-low on; construction sends initial state; unsupported input/PWM/brightness/analog uses rejected with explicit errors.)
- [ ] Add mock tests for each LED/channel, active-low state mapping, invalid indices/values, companion errors, timeout, and disconnect; verify physically on hardware. (Mock tests complete: 13 DAC/LED tests plus companion tests; live RPC probe verified `(0,0,true)`/`(3,2,false)` -> `true` and invalid index/channel -> `1002`; physical illumination, color/group ordering, active-low visual behavior, brightness, and boot state remain **hardware-open**.)

**Acceptance:** Mock tests cover all LED operations/errors; hardware observation confirms each LED and channel (or explicitly records visual limitations). (Mock tests pass and RPC paths verified; physical/visual observation is explicitly recorded as **hardware-open**.)

### VENT-104 — LED matrix brightness/grayscale verification and expansion

- [x] Verify whether the VENTUNO Q core's `Arduino_LED_Matrix` supports per-pixel brightness/grayscale, global brightness, or only binary on/off frames. (Core-bundled `Arduino_LED_Matrix 0.1.3` exposes `matrixSetGrayscaleBits` up to 3 bits / 8 gray levels and `matrixGrayscaleWrite`; per-pixel grayscale is supported through these APIs. No global-brightness API is exposed.')
- [x] If supported, add explicit companion RPC/API for brightness/grayscale with validation, frame-format documentation, and fallback-free error behavior; if unsupported, document the limitation and throw clear unsupported errors. (`matrix/grayscale-bits` `1..3`, `matrix/grayscale-frame` exact 104 bytes with each pixel `<= (1 << bits) - 1`; `matrix/grayscale-bits` and `MatrixGrayscaleConfigure` require begun matrix, `grayscale-frame` requires begun + configured bits; `1002`/`1006` and local wrapper exceptions; wrapper `MatrixGrayscaleClear` sends 104 zero bytes through `grayscale-frame`; no separate clear method or silent binary fallback; grayscale bits reset to `0` on begin/end/`1006`. Docs cover frame format/limits.')
- [ ] Verify physical brightness/grayscale response and clear behavior on hardware; update orientation/packing tests. (Orientation/packing tests and grayscale wrapper/sketch state tests are complete. Live RPC paths verified grayscale bits/frame/clear/end, binary frame/clear, invalid lengths/levels, and pre-begin/post-end `1006`; physical brightness/grayscale response and clear appearance remain **hardware-open**.)
- [x] Add mock tests for supported brightness/grayscale paths and unsupported requests. (Companion tests cover grayscale configure/frame/clear semantics, exact 104-byte length, per-pixel max level, invalid bits/levels, not-begun/unconfigured `1006` state resets, and binary frame compatibility.)

**Acceptance:** Supported behavior is implemented, mock-tested, and hardware-verified; unsupported behavior produces explicit errors and documentation. (Implementation/tests/docs complete and live RPC paths verified; physical grayscale/brightness/clear response remains **hardware-open**.)

### VENT-105 — Linux user button (`GPIO 79` on `gpiochip2`)

- [x] Verify gpiochip label/number, line 79, active polarity, debounce/edge behavior, and ownership in VENT-001. (Verified `gpiochip2` = `f100000.pinctrl` (134 lines); line 79 is `"Home Key"`, input, active-low, `[used]` by kernel `gpio-keys`; device-tree `/gpio-keys/vertical-button`: `linux,code 0x66`, pin 79, active-low flag, 60 ms debounce, wakeup; line 69 is `"Sleep Button"` active-high, `linux,code 0x8e`, also owned by `gpio-keys`; `/proc/bus/input/devices` shows `gpio-keys` event0; `gpioget` on both lines fails `Device or resource busy`. Physical press/release/edge/debounce behavior remains hardware-open.)
- [x] Expose the button as a Linux-owned `IPin`/digital input using existing Linux gpiod/sysfs infrastructure only after verifying the chip/line mapping; never borrow UNO Q `gpiochip1` assumptions. (`Pins.UserButton` = `UserButtonPin : GpiodPin` on `gpiochip2` line 79; `UserButtonInputPort` lazily requests only line 79 through injected/lazily created libgpiod and does not initialize general `Linux._gpiod` fields; missing libgpiod/null factory wraps to `PlatformNotSupportedException`; no UNO Q `gpiochip1` assumptions.)
- [x] Decide interrupt/edge support based on hardware verification; reject unsupported interrupt modes clearly. (Kernel `gpio-keys` owns lines 79/69 and is busy to direct requests; interrupt/edge/debounce/bi-directional modes are explicitly rejected with `PlatformNotSupportedException` messages referencing `gpio-keys`/`Home Key` and poll guidance.)
- [ ] Add mock/injected tests for identity, pin lookup, input state, active polarity, unsupported modes, and missing/inaccessible chip errors; verify button press/release on hardware. (Mock tests complete: 8 user-button tests assert identity, active-low press/release mapping (`State = !raw`, raw low = `true`), inverse-logic metadata, unsupported modes, missing/inaccessible chip errors, resistor-mode validation, and busy/`gpio-keys` messages. Live physical press/release, edge/debounce, and live gpiod access remain **hardware-open**.)

**Acceptance:** Mock tests cover Linux button behavior/errors; hardware input verification confirms active level and edge behavior. (Mock tests and device-tree/gpioinfo polarity/ownership evidence complete; physical press/release/edge verification remains **hardware-open**.)

### VENT-106 — 40-pin HAT header (Linux GPIO/I2C/SPI/UART)

- [ ] Document the complete 40-pin header pin map, Linux controller/gpiochip mapping, and device-node permissions from VENT-001. (No complete verified 40-pin HAT pin/controller map exists yet; only `/dev/i2c-12/13/14` (`root:root 0600`), no host `/dev/spidev*`, and Bluetooth UART conflict pins `8`/`10`/`11`/`36` are documented.)
- [ ] Implement Linux gpiod pin definitions for verified HAT GPIO pins using the existing Linux GPIO infrastructure; no guessed offsets and no overlap with MCU-owned UNO headers. (`HatHeader` is an explicit unsupported/conflict API now: `PinCount = 40`, `MappingVerified == false`, `TryGetPin` always `false` for `1..40`, `ValidateFunction` throws explicit no-guessed-offsets/unverified-mapping or Bluetooth-conflict `PlatformNotSupportedException`; no verified HAT GPIO pin is exposed until mapping is verified.)
- [ ] Expose verified Linux HAT I2C/SPI/UART buses through existing Linux `I2cBus`/`SpiBus`/serial abstractions with board-specific bus/pin metadata and permission/error messages. (No verified HAT bus mapping; no guessed Linux bus nodes are exposed.)
- [x] Enforce/validate pin-function conflicts, including Bluetooth UART conflicts on header pins 8, 10, 11, and 36; reject conflicting simultaneous configurations. (`HatHeader.BluetoothUartConflictPins = {8, 10, 11, 36}`; `IsBluetoothConflictPin` validates `1..40`; `ValidateFunction` rejects conflict pins with explicit Bluetooth-conflict errors and all valid pins with unverified-mapping errors; `HAT8`/`HAT_8`/`HAT-36`/`HAT 8` aliases route through `ValidateFunction` and fail explicitly.)
- [ ] Add mock/injected tests for pin lookup, bus creation validation, unsupported/conflicting pins, and capability metadata; verify GPIO/loopback/I2C/SPI/UART on hardware as applicable. (Mock tests complete: 12 HAT tests cover pin count, `MappingVerified == false`, Bluetooth conflict pins/range, `TryGetPin` outside-range exceptions, `ValidateFunction` undefined-enum/out-of-range/conflict/unverified errors, conflict detection, and HAT alias parsing/lookup rejection. Hardware HAT mapping/loopback/I2C/SPI/UART verification remains **hardware-open**.)

**Acceptance:** HAT resources are Linux-owned, conflict-aware, documented, mock-tested, and hardware-verified without exposing conflicting Bluetooth UART pins unintentionally. (Conflict-aware guards/docs/tests complete; complete HAT mapping and hardware verification remain **hardware-open**; no conflicting pins are exposed.)

### VENT-107 — CAN-FD via Linux SocketCAN

- [ ] Verify the SocketCAN interface name, CAN-FD kernel support/overlay, bitrate/data bitrate/sample-point behavior, transceiver, and permissions in VENT-001. (Live topology probe: `can0`/`can1`/`can2` are `gs_usb` SocketCAN netdevs with sysfs `type 280` (`AF_CAN`), USB `3-1:1.0`, CAN-FD timing parameters, clock 240 MHz, MTU 16, flags `0x40080`, currently `DOWN`/`STOPPED`; `nmcli` reports CAN unmanaged; no `can-utils`; `socket(AF_CAN)` create/bind succeeds. Bitrate/data-bitrate/sample-point bring-up, transceiver loopback, two-node traffic, and firmware/overlay verification remain **hardware-open**.)
- [x] Add a Meadow.Core CAN/CAN-FD abstraction prerequisite if none exists (currently Meadow.Core has no CAN abstraction), or extend an approved contract. (Reused sibling `Meadow.Contracts` `ICanController`, `ICanBus`, CAN frames/filters without editing the contracts repository; `ArduinoVentunoQ` explicitly implements `ICanController`.)
- [x] Implement Linux SocketCAN transport for `ArduinoVentunoQ` (raw CAN and CAN-FD frames, filters, error/state reporting, close/dispose semantics) using verified interface discovery rather than hardcoded interface assumptions. (`LinuxSocketCanTransport`/`LinuxSocketCanSocket` with injectable `ISocketCanTransport`/`ISocketCanSocket` seams; sysfs discovery scans `/sys/class/net` for `type == 280`, sorts by ifindex/name, requires up/MTU (`CanFdMtu = 72`, `ClassicCanMtu = 16`), enables error reporting; `SocketCanBus` supports standard/extended data/RTR, classic `0..8` bytes, CAN-FD up to `64` bytes only when `CanBitrate.Can_FD` and FD-enabled, 32 software acceptance filters, 1024-frame receive queue, `BusError` events with swallowed handler exceptions, idempotent dispose, and post-dispose `ObjectDisposedException`.)
- [x] Clear error behavior when the interface is missing, CAN-FD is unsupported, permissions are insufficient, or the link is down. Never fall back to MCU GPIO bit-banging. (`LinuxSocketCanTransport.MapNativeError` maps errno to `UnauthorizedAccessException`/`PlatformNotSupportedException`/`IOException` with no-fallback messages; down/malformed/missing interfaces rejected; `CreateCanBus` wraps unexpected errors as `PlatformNotSupportedException` except `PlatformNotSupportedException`/`UnauthorizedAccessException`; no MCU GPIO bit-bang fallback exists or is called.)
- [ ] Add tests using injected SocketCAN transport or mock socket layer; hardware verification with two CAN-FD nodes or loopback where possible. (Mock tests complete: 16 SocketCAN tests plus `FakeSocketCanSocket`/`FakeSocketCanTransport` cover discovery/errors, frame send/receive, classic/FD limits, filters, `BusError`, lifecycle/dispose, and failure paths. Hardware CAN bring-up/loopback/two-node frames remain **hardware-open**; topology only was recorded.)

**Acceptance:** CAN/CAN-FD abstraction and Linux transport compile, mock tests cover frame send/receive/filters/errors/lifecycle, and hardware verification records interface topologies and results. (Abstraction/transport compile and mock tests pass; hardware topology recorded (`can0`/`can1`/`can2` DOWN/STOPPED, `gs_usb` AF_CAN); live bring-up/loopback/two-node results remain **hardware-open**.)

### VENT-108 — Network capability validation

- [x] Probe actual Wi-Fi 6, Bluetooth 5.3, and 2.5Gb Ethernet hardware/OS support and interface naming in VENT-001. (Live OS topology probe 2026-12-30 UTC: Wi-Fi `wlp3s0` type 1 up/carrier 1, PCI `0x17cb:0x1103`, driver `ath11k_pci`, NetworkManager connected/associated (`5.18 GHz`, `432.4 Mb/s`, link quality `69/70`; SSID/MAC/address omitted); Ethernet `end0` type 1 down/carrier 0, advertises `10/100/1000/2500baseT`; Bluetooth `hci0` Type Primary Bus UART, UP RUNNING, HCI/LMP 5.3, Qualcomm; `nmcli` reports `wlp3s0:wifi:connected`, `end0:ethernet:unavailable`, CAN unmanaged. Wi-Fi 6 compliance is inferred from the `ath11k_pci` interface/association; no separate protocol-generation measurement was recorded.)
- [x] Map verified capabilities into `NetworkCapabilities` (and document Bluetooth separately if the current capability model does not represent it or needs an approved extension). (`NetworkCapabilities(hasWifi: true, hasEthernet: true)`; `NetworkCapabilities` has only `HasEthernet`/`HasWiFi` and no Bluetooth field, so Bluetooth `hci0`/HCI-LMP 5.3 is documented separately in `arduino-ventuno-q.md` and not advertised through `Device.Capabilities`.)
- [x] Ensure `Device.Capabilities` reflects only verified Linux MPU networking and never claims MCU/wireless functions that the OS does not expose. (`Device.Capabilities` contains exactly `AnalogCapabilities(false, null)`, `NetworkCapabilities(hasWifi: true, hasEthernet: true)`, `StorageCapabilities(true)`; no Bluetooth/Mcu/Can/Dac/Pwm capability property exists; Ethernet capability reflects verified 2.5 GbE hardware while the current no-carrier link state is documented separately.)
- [x] Add tests for capability composition and board-specific reporting; document OS/network management expectations and permissions. (Reflection/capability tests assert exact `DeviceCapabilities` properties (`Analog`, `Network`, `Storage`) and `NetworkCapabilities` properties (`HasEthernet`, `HasWiFi`), absence of Bluetooth/Mcu/Can/Dac/Pwm property names, and board-specific values; docs cover OS-managed networking/Bluetooth/permissions.)

**Acceptance:** Capability values match verified hardware/OS behavior and are covered by unit tests and sanitized documentation. (Verified topology/capability values, reflection/unit tests, and sanitized docs complete.)

### VENT-109 — OS-managed features documentation and final support matrix

- [x] Document OS-managed VENTUNO Q features that are outside Meadow's hardware API but relevant to users: networking, Bluetooth, USB host/device, HDMI/MIPI DSI, camera/media headers, audio, NVMe storage, and Linux system services/permissions. (`arduino-ventuno-q.md` documents OS-managed Wi-Fi/Ethernet/Bluetooth/USB/display/media/audio/storage/services and `README.md` platform summary; no unsupported Meadow API is advertised.)
- [x] Finalize `Source/implementations/linux/arduino-ventuno-q.md` capability matrix distinguishing Linux MPU-owned, MCU/Bridge-owned, reserved, unsupported, and OS-managed features. (V1+V2 support matrix has explicit owner/state columns and status key for mock-tested/live-verified/hardware-open/reserved/unsupported/OS-managed; sections separate platform identity/Linux MPU, Bridge availability/pinout, MCU Bridge-backed surface, internal/reserved buses, and OS-managed networking/Bluetooth/storage/media.)
- [x] Document known limitations, conflicts, permission/group requirements, and deployment/App Lab assumptions without personal or local setup details. (`arduino-ventuno-q.md`, companion README, `README.md`, and VENTUNO Q sample docs cover conflicts (DAC/ADC, UART/GPIO, HAT/Bluetooth, PWM/D10), socket group `127`/`root:arduino-router 0660`, container mounts/`--user 0:0`, generic placeholders, and open hardware checks; local device/setup identifiers removed.)
- [x] Review all VENTUNO Q XML docs, READMEs, sample docs, and deployment docs for accuracy and generic placeholders. (Reviewed VENTUNO companion README, platform docs, Linux README, sample READMEs/how-to pages/scripts, and XML docs; scan found no VENTUNO Q local device/setup values; build with `-warnaserror` verified XML doc crefs resolve.)

**Acceptance:** Documentation matches implemented behavior and verified facts; capability matrix is complete and honest; no unsupported features are advertised. (Docs updated for V1+V2 evidence/limitations; unsupported/hardware-open items are explicitly marked.)

---

## 7. Feature matrix (initial vs. majority coverage)

Entries marked **Included** (V1) or **Implemented** (V2) are covered by mock-transport/unit tests and warnings-as-errors builds; live/hardware evidence is called out explicitly in the Notes and section 9, and any remaining physical/electrical/visual checks are marked open.

| Capability | Owner | V1 initial parity | V2 majority target | Notes |
| --- | --- | --- | --- | --- |
| Board identity/detection + platform selection | MPU/platform | Included | — | Separate from UNO Q detection; `Meadow.ArduinoVentunoQ`; `arduino,monza` required when compatible present, `arduino,imola` rejected |
| Linux MPU platform identity/capabilities/guards | MPU/platform | Included | Refined by VENT-108 | `Device.Capabilities` reports Wi-Fi true, Ethernet true, analog false, storage true; `MeadowPlatform.EmbeddedLinux`; model `Arduino Ventuno Q` |
| Linux onboard RGB LEDs (PCA9635) | MPU Linux | Included | — | 12 channels `pca963x:{red,green,blue}` + `_1.._3`, `max_brightness=255`; boolean output maps `true`→255 / `false`→0; active-trigger guard |
| Bridge transport + probe/status/lifecycle | MPU↔MCU | Included | — | Shared transport; VENTUNO-specific companion/protocol `meadow/ventunoq/v1`; `/var/run/arduino-router.sock` |
| Header digital GPIO `D0`–`D21` | STM32 MCU | Included (Bridge) | Conflict refinements as features are added | 22 pins; no Linux fallback; interrupts/bi-directional/counters not claimed |
| ADC `A0`–`A5` | STM32 MCU | Included (Bridge) | — | 12-bit raw `0..4095`, logical pins `14..19`; live `analog/read` returned in-range raw values for all six channels; electrical calibration open |
| PWM `D3`/`D5`/`D6`/`D9`/`D11` | STM32 MCU | Included (Bridge) | Resolve `D10` discrepancy | Fixed 500 Hz, 8-bit duty; live `pwm/write` accepted `D3` duties 128/255/0 and rejected `D4`/`D10` with `1003`; electrical frequency/duty calibration open; `D10`/`PC6`/`PG2` pinmux reconciliation open |
| Header SPI `D10`–`D13` | STM32 MCU | Included (Bridge) | — | Bus 0 only (`spi2`); `SPI1`/`spi3` not exposed in V1; 64-byte chunking; configure/chunked transfer RPCs live-verified, loopback/external check open |
| Header I2C `D20`/`D21` (`Wire`) | STM32 MCU | Included (Bridge) | — | Bus 0 (`i2c4`); 7-bit addressing; 64-byte chunking; configure RPC live-verified, device transfer scan found zero ACK addresses |
| Qwiic I2C (`Wire1`/`i2c3`) | STM32 MCU | Included (Bridge) | — | Verified bus `1`; relay parity expects address `0x11`; live relay transfers returned `1005` and scan found zero ACK addresses |
| Third I2C (`Wire2`/`i2c2`) | STM32 MCU | Included (Bridge) | — | Bus `2`; only exposed as a bus-number creation overload; configure RPC live-verified, scan found zero ACK addresses |
| MCU LED matrix 8×13 | STM32 MCU | Included (Bridge) | **Implemented (VENT-104)** | Binary 13-byte row-major LSB-first frame + V2 grayscale: `matrix/grayscale-bits` (`1..3`), `matrix/grayscale-frame` (exact 104 bytes, pixel `<= (1 << bits) - 1`), wrapper `MatrixGrayscaleClear` (104 zero bytes via `grayscale-frame`); grayscale resets on begin/end/`1006`; invalid lengths/levels/bits explicit errors; live RPC paths verified, physical orientation/brightness/grayscale/clear visuals open |
| MCU DAC `DAC0`/`DAC1` on `A0`/`A1` | STM32 MCU | — | **Implemented (VENT-101)** | Reuses sibling `IAnalogOutputController`/`IAnalogOutputPort`/`AnalogPortBase`; `BridgeAnalogOutputPort`; `dac/write` 12-bit `0..4095`, pins 14/15 only, nominal 3.3 V conversion; mock tests pass; live RPC + ADC readback tracking verified, calibrated voltage/DMM tolerance open |
| MCU UART `D0`/`D1` (`Serial1`) | STM32 MCU | — | **Implemented (VENT-102)** | `BridgeUartSerialPort : ISerialPort` for `Serial1`/`D0`/`D1`; `uart/configure|write|read|available|clear|close`; framing baud `1..4,000,000`/data `5..8`/parity None-Odd-Even/stop 1-2; 64-byte chunks; D0/D1 GPIO and session conflicts explicit; mock tests pass; live RPC path + `1002`/`1011` verified, D0/D1 loopback/framing open |
| 4 MCU RGB LEDs (active-low) | STM32 MCU | — | **Implemented (VENT-103)** | 12 `McLedPin`s `McLed1Red`..`McLed4Blue` (`LedIndex` 0..3, `Channel` 0..2, `ActiveLow => true`, `Color`), `McLedOutputPort` via `mcled/write` only, active-low `State=true` drives on; unsupported PWM/brightness explicitly rejected; no Linux sysfs/gpiod fallback; mock tests pass; live RPC valid/invalid verified, physical visuals/brightness/boot state open |
| Linux user button `GPIO 79` / `gpiochip2` | MPU Linux | — | **Implemented (VENT-105)** | `Pins.UserButton`/`UserButtonInputPort` on `gpiochip2` line 79 (`Home Key`, active-low per DT, `State = !raw`); lazy libgpiod only; explicit unsupported interrupt/edge/debounce/bi-directional and missing/busy errors; kernel `gpio-keys` owns lines 79/69 (busy); mock tests pass, physical press/release/edge open |
| 40-pin HAT GPIO/I2C/SPI/UART | MPU Linux | — | **Guarded (VENT-106); mapping open** | `HatHeader`: `PinCount = 40`, `MappingVerified == false`, `BluetoothUartConflictPins = {8,10,11,36}`, `TryGetPin` always false/throwing outside `1..40`, `ValidateFunction` explicit Bluetooth-conflict or unverified-mapping/no-guessed-offsets `PlatformNotSupportedException`; HAT aliases routed through validation; mock tests pass; full HAT map/hardware verification open |
| CAN-FD via SocketCAN | MPU Linux | — | **Implemented (VENT-107); bring-up open** | Reuses sibling `ICanController`/`ICanBus`; `ArduinoVentunoQ.SocketCanBus` + `LinuxSocketCanTransport` sysfs discovery (`type == 280`), MTU/up/FD checks, errno mapping, classic/FD/RTR frames, 32 software filters, 1024-frame queue, `BusError`, idempotent dispose, post-dispose `ObjectDisposedException`; no MCU GPIO bit-bang fallback; 16 mock tests pass; `can0`/`can1`/`can2` probed DOWN/STOPPED, bitrate/loopback/two-node tests open |
| Network capability validation | MPU Linux | Baseline flags reported | **Implemented (VENT-108)** | Exact `Device.Capabilities` = `Analog(false)`, `Network(hasWifi: true, hasEthernet: true)`, `Storage(true)`; `NetworkCapabilities` only `HasEthernet`/`HasWiFi`; no Bluetooth/Mcu/Can/Dac/Pwm property; probed `wlp3s0` connected (`ath11k_pci`), `end0` 2.5 GbE hardware down/no carrier, `hci0` HCI/LMP 5.3 documented separately; reflection/capability tests pass |
| OS-managed features/API documentation | MPU Linux/OS | — | **Implemented (VENT-109)** | OS-managed Wi-Fi/Ethernet/Bluetooth/USB/display/media/audio/storage/services documented outside Meadow API; capability matrix distinguishes Linux MPU/MCU Bridge/reserved/unsupported/OS-managed; no unsupported features advertised; generic placeholders; local device/setup references removed |
| Diagnostics/samples/deploy scripts/docs | Mixed | Included | **Updated for V1+V2** | Diagnostics + LED matrix + relay matrix samples; generic placeholders; `-ContainerImage`/`-ContainerDotnet`; LED matrix full deploy live-verified (device-tree mount override, runtime-only .NET 8 container image); diagnostics live run completed; V2 companion sketch compiled/flashed and DAC/UART/McLed/matrix-grayscale RPC probe verified; relay live run still fails at `i2c/write` `1005` (Qwiic bus 1 `0x11`, zero ACK scan), so relay/I2C device path and visual verification remain open |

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

- [x] Confirm exact board model/compatible tokens and that UNO Q detection does not match. (2026-12-28: live container board detection passed using the mounted device tree and `MEADOW_DEVICETREE_PATH=/run/meadow/device-tree`; reported model `Arduino Ventuno Q`.)
- [x] Confirm router service/socket path/ownership/mode, approved socket access, and active router serial node; verify no code opens the serial node directly. (2026-12-28: root container opened `/var/run/arduino-router.sock` and the Bridge probe reported Available; `/dev/ttySTM0` remains router-owned and is not exposed by Meadow serial discovery.)
- [ ] Confirm companion FQBN/core version, build output, flashing/App Lab deployment flow, and startup order. (2026-12-28/29: `arduino-cli compile --profile default`, OpenOCD `flash_sketch.cfg` flash, startup, and Bridge reachability verified for V1 and V2 sketches; App Lab/IDE-managed flow remains open.)
- [ ] Confirm Bridge probe returns `meadow/ventunoq/v1` and header pins are exposed only when available. (2026-12-28: live Bridge probe returned protocol `meadow/ventunoq/v1` and companion available; header pin exposure live check remains open.)
- [ ] Confirm header digital output/input, ADC 12-bit reading/scaling, PWM output, SPI loopback, header I2C and Qwiic behavior, full 64-byte/chunked transfers, and clear errors for invalid pins/buses/missing companion. (Live partial: digital D13 output/readback and D2 pull modes; `analog/read` raw values on `A0`–`A5`; PWM `D3` duties 128/255/0 and `D4`/`D10` `1003`; SPI configure/bus errors/chunked transfers; I2C configure/bus errors; error codes `1001`–`1007`, router `2`/`0xFD`/`6`. Still open: successful I2C device transfer/relay `0x11` on Qwiic bus 1 (`1005`, zero ACK scan), SPI loopback/external check, ADC/PWM electrical calibration, timeout/disconnect/`1008`/`1009` live paths.)
- [ ] Confirm matrix begin/frame/clear/end through the companion and record physical orientation/brightness/clear observations (or explicitly note lack of visual verification). (2026-12-28/29: binary `begin`/`frame`/`clear`/`end` and V2 grayscale bits/frame/clear/end RPCs verified live with `LED_MATRIX_EXIT=0` for logo/corner frames plus invalid-length/level/state `1002`/`1006` paths; physical orientation/brightness/grayscale/clear observation remains open.)
- [x] Confirm unsupported local Linux I2C/SPI/analog/PWM paths throw before opening `/dev` nodes. (Diagnostics live run reported all unsupported-path checks PASS; unit tests assert guards run before any `/dev` access.)
- [ ] Confirm V2 live hardware surfaces: DAC calibrated voltage/DMM tolerance, UART D0/D1 loopback/framing, MCU RGB LED illumination/color/active-low/boot state, Linux user-button physical press/release/edge/debounce and live gpiod access, complete 40-pin HAT mapping/loopback, and CAN-FD bitrate/sample-point bring-up, loopback, or two-node frames. (Live V2 RPC probes verified DAC pin/raw + ADC readback tracking, UART configure/write/read/available/clear/close + `1002`/`1011`, McLed valid/invalid, matrix grayscale paths; topology probe verified Wi-Fi/Ethernet/Bluetooth/CAN; `gpiochip2` line 79 `Home Key` active-low / line 69 `Sleep Button` active-high both `[used]` by `gpio-keys` and busy to `gpioget`; `can0`/`can1`/`can2` are DOWN/STOPPED; physical/electrical/visual items remain open.)
- [x] Restore any modified board state after testing (outputs low/default, PWM stopped, matrix cleared/ended, companion/routers left in their expected state). (2026-12-28/29: the sample's `finally` path called `matrix/clear` and `matrix/end` successfully in both logo and corner runs; V2 probes reset DAC to 0, closed UART, cleared/ended matrix, and did not change CAN links.)

---

## 10. Risks, caveats, and open decisions

- **Verified and unverified hardware assumptions:** VENT-001 verified board identity, OS, core/FQBN/variant, router service/socket/serial, Wire/SPI controller mapping, ADC/DAC overlay channels, PWM overlay channels, matrix geometry/library version, Linux LEDs/gpiochips, CAN-FD `gs_usb` netdevs, and App Lab container conventions (see `Source/implementations/linux/arduino-ventuno-q.md`). On 2026-12-28 the live LED matrix deployment additionally verified companion `--profile default` compile, OpenOCD `flash_sketch.cfg` flash, Bridge probe, live `info` plus matrix `begin`/`frame`/`clear`/`end` RPCs, the root-container runtime path with a runtime-only .NET 8 container image, and container device-tree detection via `/run/meadow/device-tree` + `MEADOW_DEVICETREE_PATH`. Live diagnostics completed (`Diagnostics complete.`), a V1 parity harness exercised all 16 V1 companion methods plus live error paths (router codes `2`, `0xFD`, `6`; application `1001`-`1007`), the 256-byte/64-byte limits were exercised, and OpenOCD reset/recovery was verified. On 2026-12-29/30 the V2 sketch (26 methods total: 16 V1 + 10 V2) compiled (150,784 bytes flash/14%, 57,324 bytes RAM/21%) and flashed cleanly; a live V2 probe verified DAC pin/raw validation and ADC readback tracking on `A0`/`A1`, UART framing/write/read/available/clear/close and `1002`/`1011` errors, McLed valid/invalid indices, and matrix grayscale/binary frame/clear/end and `1002`/`1006` state errors. Live topology recorded `wlp3s0` Wi-Fi connected (`ath11k_pci`), `end0` 2.5 GbE hardware down/no carrier, `hci0` Bluetooth UP RUNNING HCI/LMP 5.3 (Qualcomm), `can0`/`can1`/`can2` `gs_usb` AF_CAN DOWN/STOPPED, and `gpiochip2` line 79 `Home Key` active-low / line 69 `Sleep Button` active-high both owned by kernel `gpio-keys` and busy to `gpioget`. Still unverified/open: effective `remoteocd` flash address vs duplicate `boards.txt`, successful I2C device transfer and relay cycling (relay `0x11` on Qwiic bus 1 returned `1005`; 1..127 scan on buses 1/0/2 found zero ACK addresses; relay sample failed at `i2c/write` `1005`), SPI loopback/electrical checks, ADC/PWM electrical calibration, calibrated DAC voltage/DMM/scope tolerance (ADC readback tracking only), UART D0/D1 physical loopback/framing (not jumpered), live timeout/disconnect/`1008`/`1009` paths, PWM official pin set vs overlay LED-pin conflicts, MCU RGB LED physical visuals/color ordering/brightness/boot state, Linux button physical press/release/edge/debounce and live gpiod access, complete 40-pin HAT map, CAN-FD bitrate/data-bitrate/sample-point bring-up/loopback/two-node traffic, App Lab/IDE-managed .NET path and host `.NET` availability, and physical visual/electrical checks.
- **OS differences from UNO Q:** verified VENTUNO Q host OS is Ubuntu 24.04.5 LTS (Noble), while UNO Q is Debian-based; do not assume UNO Q user/group/package/service paths. The stock App Lab Python container is Debian 13 trixie but has no .NET runtime.
- **Protocol isolation:** keep `meadow/ventunoq/v1` separate from `meadow/unoq/v1`; do not broaden UNO Q protocol or detection. Shared transport code must remain board-agnostic.
- **API decisions (resolved):** V2 reused sibling `Meadow.Contracts` contracts without editing them: `IAnalogOutputController`/`IAnalogOutputPort`/`AnalogPortBase` for MCU DAC (implemented by `ArduinoVentunoQ` + `BridgeAnalogOutputPort`), `ISerialPort`/`SerialPortBase` for Bridge-backed MCU UART (`BridgeUartSerialPort`), existing GPIO input/output contracts for Linux `UserButtonInputPort` and `McLedOutputPort`, and `ICanController`/`ICanBus` for SocketCAN (`ArduinoVentunoQ.SocketCanBus`). Matrix grayscale stays on `ArduinoVentunoQCompanion`; no unsupported global brightness/RGB PWM APIs are exposed.
- **Shared-code refactoring risk:** extracting generic Bridge/Linux infrastructure must not regress UNO Q or Raspberry Pi behavior; run the full existing test suite after each extraction.
- **Deployment assumptions:** do not copy UNO Q OpenOCD paths/offsets/loader names or App Lab assumptions to VENTUNO Q. Verified VENTUNO Q facts: FQBN `arduino:zephyr:ventunoq`, variant `flash_sketch.cfg` writing image1 at `0x8100000`, `/opt/openocd/bin/openocd` with `openocd_gpiod.cfg` (`linuxgpiod` chip 2 lines 70/71/78), and `arduino-app-cli app build --target ventunoq`. VENTUNO Q deploy scripts require `-Device`, `-RemoteRoot`, `-ContainerImage`, and sketch parameters unless `-SkipSketchDeploy`, accept `-ContainerDotnet`/`-Dotnet`, and run `docker run --rm --user 0:0` with the host `/sys/firmware/devicetree/base` mounted at `/run/meadow/device-tree` (ro) plus `MEADOW_DEVICETREE_PATH=/run/meadow/device-tree`, router socket, staged app `/app` ro, and env vars only (no `--privileged` and no host .NET/ip/hostlib mounts). Docker masks `/sys/firmware`, so the override mount is required inside the container. Minimal runtime containers also need the `LinuxDeviceInfo` fallbacks for missing/empty machine-id, hostname, os-release, and cpuinfo, and tolerate missing `nmcli`/`ip` with a warning and empty adapter collection. Live LED matrix deployment verified the direct `flash_sketch.cfg` flow and a runtime-only .NET 8 container image in this root-container setup. Remaining blockers: duplicate `boards.txt` upload-address/size entries, App Lab/IDE-managed deployment flow, host/stock App Lab `.NET` availability, and the relay/Qwiic live device path (bus 1 `0x11` returns `1005`; scan on buses 1/0/2 finds zero ACK addresses).
- **Physical verification limits:** RPC/register success does not prove physical relay contacts, LED matrix orientation/brightness/clear appearance, RGB LED visuals, DAC voltage, or CAN-FD bus behavior. Record visual/physical limitations explicitly until observed.
- **Conflicts and permissions:** enforce HAT/Bluetooth UART conflicts, SPI/PWM pin sharing on `D10`–`D13`, ADC/DAC sharing on `A0`/`A1`, socket/group permissions, and CAN-FD interface setup. Never work around permissions with insecure changes (for example `chmod 666` or world-writable sockets).
- **Open decisions:** the UART/DAC/CAN API contracts and remaining V2 scope decisions in section 6. V1 names and deployment placeholder parameters (`-Device`, `-RemoteRoot`, `-ContainerImage`, `-ContainerDotnet`, `-OpenOcd`, `-OpenOcdDir`, `-OpenOcdConfig`, `-GpioChipPath`, `-User`, `-IdentityFile`) are implemented.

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

### Implemented VENTUNO Q additions (V1 + V2, mock-tested and documented)

- `Source/implementations/linux/Meadow.Linux/Hardware/Platforms/Arduino Ventuno Q/` — VENTUNO Q platform, pinout, board detection, Bridge status, Bridge-backed ports/buses, PCA9635 Linux LED support, and V2 files: `ArduinoVentunoQ.HatHeader.cs`, `ArduinoVentunoQ.UserButton.cs`, `ArduinoVentunoQ.Conflicts.cs`, `ArduinoVentunoQ.SocketCan.cs`, `ArduinoVentunoQ.SocketCanTransport.cs`, plus `BridgeAnalogOutputPort`, `BridgeUartSerialPort`, `McLedOutputPort`/`McLedPin`.
- `Source/implementations/linux/Meadow.Linux/Bridge/ArduinoVentunoQCompanion.cs` — VENTUNO Q companion wrapper (`meadow/ventunoq/v1`) with V1 and V2 method constants, DAC/UART/McLed/grayscale APIs and validation.
- `Source/implementations/linux/Meadow.Linux/LinuxDeviceInfo.cs` — `ArduinoVentunoQDeviceInfo`.
- `Source/Meadow.Core/MeadowOS.cs` — `Meadow.ArduinoVentunoQ` selection case.
- `Source/implementations/linux/companion/ArduinoVentunoQMeadowBridge/` — VENTUNO Q companion sketch (26 RPC methods; error codes `1001`–`1012`), helper header, `sketch.yaml`, README.
- `Source/implementations/linux/samples/ArduinoVentunoQDiagnostics/` — diagnostics app (no docs/deploy script, matching UNO Q diagnostics layout).
- `Source/implementations/linux/samples/ArduinoVentunoQLedMatrix/` — LED matrix sample, `deploy-ventunoq-led-matrix.ps1`, README, and `howto/` HTML guide.
- `Source/implementations/linux/samples/ArduinoVentunoQRelayMatrix/` — relay + LED matrix sample, `deploy-ventunoq-relay-matrix.ps1`, README, and `howto/` HTML guide.
- `Source/implementations/linux/tests/Meadow.Linux.Unit.Tests/ArduinoVentunoQ*.cs` — VENTUNO Q board, pinout, capabilities, Bridge, companion, port/bus, and hardening tests; V2 suites `ArduinoVentunoQV2CompanionTests.cs` (21), `ArduinoVentunoQV2DacAndLedTests.cs` (13), `ArduinoVentunoQV2UartTests.cs` (14), `ArduinoVentunoQV2UserButtonTests.cs` (8), `ArduinoVentunoQV2HatHeaderTests.cs` (12), `ArduinoVentunoQV2SocketCanTests.cs` (16), plus `ArduinoVentunoQV2TestFakes.cs`.
- `Source/implementations/linux/arduino-ventuno-q.md` — sanitized platform facts, V1+V2 implemented capability/support matrix, deployment/usage notes, and open blockers.
- `Source/implementations/linux/README.md` — platform summary and links.

### References

- Arduino VENTUNO Q product documentation: <https://docs.arduino.cc/hardware/ventuno-q/> (verify current datasheet, pinout, user manual, App Lab, and ArduinoCore-zephyr VENTUNO Q variant/overlay pages when checking remaining hardware blockers).
- Arduino UNO Q documentation in this repository: `Source/implementations/linux/arduino-uno-q.md`.
- Arduino Router/Bridge and companion dependency details: `Source/implementations/linux/companion/ArduinoUnoQMeadowBridge/README.md` (use as a pattern, not as VENTUNO Q protocol truth).
