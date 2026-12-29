# Meadow Linux on Arduino VENTUNO Q — Verified Hardware Baseline

## Status

This document is the sanitized VENT-001 hardware baseline for Arduino VENTUNO Q
and the V1 implementation/support state. Facts below are from an actual board.
The V1 platform, `meadow/ventunoq/v1` companion sketch/wrapper, diagnostics, LED
matrix and relay+matrix samples, deploy scripts, and mock-transport tests are
implemented. As of 2026-12-28, `Meadow.Linux` and all three VENTUNO Q sample
projects build with `-warnaserror`, and the Linux unit suite reports 320 passed /
0 failed / 0 skipped.

Live hardware evidence recorded on 2026-12-28:

- The full LED matrix sample deployment flow was verified end-to-end: publishing/
  staging, companion compilation with `--profile default`, OpenOCD flashing via
  `flash_sketch.cfg`, Bridge probe of `meadow/ventunoq/v1/info`, companion
  availability, and matrix `begin`/`frame`/`clear`/`end` RPCs for logo and
  corner/orientation frames, exiting with `LED_MATRIX_EXIT=0`. The root-container
  runtime path was verified with a runtime-only .NET 8 container image and the
  `/run/meadow/device-tree` mount plus `MEADOW_DEVICETREE_PATH` override.
- The diagnostics sample completed on hardware (`Diagnostics complete.`): board
  model/OS/compatible, capabilities, 40 exposed pins, Bridge `Available` with
  protocol `meadow/ventunoq/v1` and companion available, all 12 Linux LED
  toggles/readbacks, all unsupported-path guards as PASS, and the Bridge surface
  metadata/guard checks as PASS.
- A live parity harness exercised all 16 companion methods plus router/protocol
  error paths. The only failures were the three relay I2C calls on Qwiic bus `1`
  at address `0x11` (`i2c/read`, `i2c/write`, `i2c/exchange`), each returning
  application error `1005`. An address scan across buses `1`, `0`, and `2`
  configured each bus but found zero ACK addresses. The relay sample run reached
  Bridge `Available` and loaded all four digit frames, then failed initializing
  the Grove relay at `0x11` with `i2c/write` error `1005`; it is **not** a
  successful relay cycling run.
- Live router/protocol behavior was verified: missing method code `2`, malformed
  RPC call `0xFD` (253), a 300-byte request rejected by the router with code `6`
  (`message size exceeds the limit`), and `meadow/ventunoq/v1/info` still
  succeeding afterward. The sketch-side 256-byte request buffer and 64-byte
  SPI/I2C limits were also exercised.
- MCU flash/reset recovery was verified through OpenOCD `flash_sketch.cfg` with
  the installed loader/sketch image (`shutdown command invoked`), after which
  `--info` returned `protocol=meadow/ventunoq/v1`.

The remaining hardware-verification blockers are the Qwiic/relay I2C device path
(no ACK at `0x11` on bus `1`; verify physical relay connection/power/cable/address
and Qwiic connector/pull-ups), successful I2C device transfers, SPI loopback/
electrical checks, ADC/PWM electrical calibration, timeout/disconnect live
behavior, the Arduino App Lab/IDE-managed deployment flow, physical/visual
matrix/relay/RGB observations, and V2 features. V2 work remains planned in
[`VENTUNO_TODO.md`](../../../VENTUNO_TODO.md) under the separate
`meadow/ventunoq/v1` protocol namespace. Unless explicitly noted, implemented
rows in the support matrix are mock-tested and not yet live-verified beyond the
cited VENT-001 facts and the live evidence above.

## Scope and ownership model

Arduino VENTUNO Q pairs a Qualcomm Dragonwing IQ8 MPU running Ubuntu Linux with
an STM32H5F5 MCU running Arduino Core/Zephyr.

- **MCU-owned resources** (UNO headers, ADC, DAC, PWM, SPI, header I2C, Qwiic,
  MCU UART, 4 MCU RGB LEDs, and the 8×13 MCU LED matrix) must be exposed only
  through the Arduino Router/Bridge and a VENTUNO Q MCU companion sketch under
  `meadow/ventunoq/v1`. There is no Linux `gpiod`, `/dev/spidev*`, `/dev/i2c-*`,
  sysfs, or local-emulation fallback for these resources.
- **Linux MPU-owned resources** (Linux user button, 40-pin HAT GPIO/I2C/SPI/UART,
  CAN-FD via SocketCAN, networking, USB, display/audio/media, NVMe, and other
  OS-managed features) use only verified Linux facilities.
- `/dev/ttySTM0` (a symlink to `/dev/ttyACM0`) is owned by `arduino-router` and
  must never be opened directly for application I/O.

## Verified VENT-001 hardware facts (sanitized)

### 1. Board identity and OS

| Item | Verified value |
| --- | --- |
| Device-tree model | `Qualcomm Technologies, Inc. Monaco Monza addons` (NUL-terminated) |
| Device-tree compatible | `arduino,monza`, `qcom,monaco-monza`, `qcom,qcs8300` |
| Board-identifying token | `arduino,monza` (UNO Q's `arduino,imola` does not match VENTUNO Q) |
| OS | Ubuntu 24.04.5 LTS (Noble Numbat), `aarch64` |
| Kernel | `6.8.0-1080-qcom` |
| Default board user | uid/gid `1000` (`arduino`); groups include `dialout` (20), `audio` (29), `video` (44), `bluetooth` (108), `netdev` (111), `docker` (126), `gpiod` (985), `render` (993), `input` (996); **not** `arduino-router` (127) |
| Elevation | `sudo -n` requires a password |
| .NET availability | Not installed on the host; not installed in the stock App Lab Python base image |
| Docker | `29.1.3` |
| Stock App Lab image | `ghcr.io/arduino/app-bricks/python-apps-base:0.14.1` (Debian 13 trixie base, no .NET) |

**Detection rule:** the VENTUNO Q platform must require the exact case-insensitive
NUL-separated compatible token `arduino,monza` when `compatible` is present and
non-empty, and must reject near-miss or conflicting values. It must never accept
UNO Q's `arduino,imola` token.

### 2. Arduino core, FQBN, and variant

| Item | Verified value |
| --- | --- |
| `arduino-cli` | `1.6.0` |
| Installed core | `arduino:zephyr 1.1.0` |
| Board FQBN | `arduino:zephyr:ventunoq` |
| Board name | Arduino Ventuno Q |
| Upload tool | `remoteocd` |
| Upload target | `stm32h5f5xx` |
| Zephyr target | `arduino_ventuno_q` |
| Variant | `arduino_ventuno_q_stm32h5f5xx` |
| MCU | `cortex-m33` |
| Bootloader file | `zephyr-{build.variant}.elf` |
| Sketch OpenOCD config | `flash_sketch.cfg` |
| USB IDs | `0x2341:0x007a`, `0x1209:0xca01` |

The variant defines primary pins `MOSI D11/PB15`, `MISO D12/PB14`,
`SCK D13/PB13`, `SS D10/PB12`, `SDA D21/PH12`, `SCL D20/PH11`, and defines
`ARDUINO_ROUTERBRIDGE_PROVIDES_SERIAL`, so `Serial` is provided by
`RouterBridge`.

Installed libraries: `Arduino_RouterBridge 0.4.4`, `Arduino_RPClite 0.3.1`
(`0.4.0` available), `MsgPack 0.4.2`, core-bundled `Arduino_LED_Matrix 0.1.3`,
plus transitive `ArxContainer 0.7.0`, `ArxTypeTraits 0.3.2`, and `DebugLog 0.8.4`.
The VENTUNO Q companion requires `Arduino_RPClite >= 0.4.0` (the installed
0.3.1 lacks `RpcResponseWrapper<T>` and will not compile the sketch);
`sketch.yaml` pins `Arduino_RPClite 0.4.0`. On-device companion compilation with
`arduino-cli compile --profile default` and flashing through `flash_sketch.cfg`
via OpenOCD were verified live on 2026-12-28.

### 3. Arduino Router, socket, and serial

- `arduino-router.service` is enabled and active.
- Unit file `/usr/lib/systemd/system/arduino-router.service`, with generated
  drop-in `/run/systemd/generator/arduino-router.service.d/10-monza.conf` running:

  ```text
  /usr/bin/arduino-router --unix-port /var/run/arduino-router.sock --serial-port /dev/ttySTM0 --serial-baudrate 115200
  ```

- Drop-in `ExecStartPre`/`ExecStartPost` use `gpioset 2 47=0` and
  `gpioset 2 95=1`; stop path pulses `gpioset 2 78`.
- Socket `/var/run/arduino-router.sock` (`/run/arduino-router.sock` is the same
  socket) is `root:arduino-router`, mode `0660`.
- The default board user is not in group `127` (`arduino-router`), so a direct
  host socket connection fails with `PermissionError(13)`. The App Lab app
  container receives group `127` via `group_add` and connects successfully.
  Deployment tooling should run in an approved container/root context with the
  socket mounted rather than weakening permissions.
- `/dev/ttySTM0` is a udev symlink (`99-stm-tty.rules`, VID `1209` PID `ca01`)
  to `/dev/ttyACM0` (`root:dialout 0660`). `Serial`/Monitor is the CDC ACM
  `board_cdc_acm_uart`. Do not open these nodes directly.
- `arduino-router-serial.service` proxies `/dev/ttyGS0` via `socat` to
  `tcp:127.0.0.1:7500`.
- Router protocol framing matches UNO Q (MessagePack-RPC request/response/
  notification arrays). Live router behavior was verified on 2026-12-28: an
  unknown method returns router code `2`; a malformed call returns RPClite
  `0xFD` (253); a 300-byte request is rejected by the router with code `6`
  (`message size exceeds the limit`), and a subsequent `info` call still
  succeeds. The sketch's 256-byte request buffer and 64-byte SPI/I2C chunk caps
  were exercised live (a raw 65-byte SPI transfer is rejected with `1002`; the
  .NET wrapper chunks 65 bytes successfully).

### 4. Flashing and OpenOCD

- Variant files include `flash_sketch.cfg` and `flash_bootloader.cfg` under the
  installed core's `variants/arduino_ventuno_q_stm32h5f5xx/`.
- `flash_sketch.cfg` verifies/writes `${filename0}` and `${filename1}` at
  `0x8100000 bin`, resets and resumes, sleeps 100 ms, then writes
  `0x40036400 = 0xCAFFEEEE` and `0xE000EDF0 = 0xA05F0000`.
- OpenOCD is at `/opt/openocd/bin/openocd`; `openocd_gpiod.cfg` uses a
  `linuxgpiod` adapter with `srst`/`trst` line 78, `swclk` 71, `swdio` 70 on
  chip 2 and `target/stm32h5x.cfg`.
- Bootloader service runs
  `arduino-cli burn-bootloader -b arduino:zephyr:ventunoq -P jlink`.
- **Blocker / discrepancy:** installed `boards.txt` contains duplicate
  `ventunoq.upload.address` entries (`0x80F0000` and `0x08100000`), duplicate
  `maximum_size`/`maximum_data_size` entries (`1966080`/`523624` then
  `1048576`/`262144`), and a later `ventunoq.bootloader.maximum_size=0x000f0000`.
  The effective `remoteocd` address/limit and its relationship to
  `flash_sketch.cfg`'s `0x8100000` target must be verified before deployment
  scripts rely on any offset.

### 5. MCU pins, buses, ADC/DAC, PWM, LEDs, matrix

#### 5.1 UNO header pin map

| Arduino pin | STM32 pin | Notes |
| --- | --- | --- |
| `D0` | `PB11` | `Serial1`/`usart3` RX/TX pair (see 5.4) |
| `D1` | `PB10` | `Serial1`/`usart3` RX/TX pair |
| `D2` | `PB0` | |
| `D3` | `PB1` | `timers3` ch4 PWM |
| `D4` | `PB6` | |
| `D5` | `PB5` | `timers3` ch2 PWM |
| `D6` | `PB2` | `timers8` ch4 complementary PWM |
| `D7` | `PB3` | |
| `D8` | `PB4` | |
| `D9` | `PB7` | `timers4` ch2 PWM |
| `D10` | `PB12` | SPI NSS; no PWM channel in the overlay |
| `D11` | `PB15` | SPI MOSI; `timers12` ch2 PWM |
| `D12` | `PB14` | SPI MISO |
| `D13` | `PB13` | SPI SCK |
| `A0` | `PA4` | ADC `adc1` ch18; DAC `dac1` ch1 |
| `A1` | `PA5` | ADC `adc1` ch19; DAC `dac1` ch2 |
| `A2` | `PE12` | ADC `adc3` ch6 |
| `A3` | `PE13` | ADC `adc3` ch7 |
| `A4` | `PE14` | ADC `adc3` ch8 |
| `A5` | `PE15` | ADC `adc3` ch9 |
| `D20` | `PH11` | `Wire` SCL (`i2c4`) |
| `D21` | `PH12` | `Wire` SDA (`i2c4`) |

Carrier headers are also mapped in the MCU overlay: JMISC `D25`–`D49`,
JSPI (`PC10` SCK, `PF14` MISO, `PC12` MOSI), and JOMEGA (`PC0`–`PC3`,
`PD12`–`PD15`, `PI2`). These are MCU-owned when implemented; their public
exposure is not yet designed.

#### 5.2 I2C and SPI controller mapping

| Arduino object | Controller | Pins | Bus index |
| --- | --- | --- | --- |
| `Wire` | `i2c4` | `SCL PH11`/`D20`, `SDA PH12`/`D21` | `0` |
| `Wire1` (Qwiic) | `i2c3` | `SCL PA8`, `SDA PC9` | `1` |
| `Wire2` | `i2c2` | `SCL PF1`, `SDA PF0` | `2` |
| `SPI` | `spi2` | `SCK PB13`/`D13`, `MISO PB14`/`D12`, `MOSI PB15`/`D11`, `NSS PB12`/`D10` | `0` |
| `SPI1` | `spi3` | `SCK PC10`, `MISO PF14`, `MOSI PC12`, `NSS PA15` | `1` |

All are `zephyr,deferred-init` in the overlay. Qwiic relay parity expects bus
`1` at address `0x11`. The previous UNO Q assumption that Qwiic uses `I2C4` does
not apply to VENTUNO Q.

Live I2C behavior on 2026-12-28: `i2c/configure` succeeded for buses `0`, `1`,
and `2` and rejected bus `3` with `1007`; a write to unconfigured bus `0`
returned `1005`. However, every transfer to the relay at `0x11` on Qwiic bus `1`
returned `1005` (`i2c/read`: read failed/returned fewer bytes; `i2c/write`:
write failed; `i2c/exchange`: exchange write failed), and a 1..127 address scan
on buses `1`, `0`, and `2` configured each bus but found **zero ACK addresses**.
The `i2c3` pinctrl entries (`i2c3_scl_pa8`, `i2c3_sda_pc9`) are pull-up
open-drain in the generated device tree. The physical relay connection/power/
cable/address and Qwiic connector/pull-ups remain open; do not treat relay I2C
functionality as verified.

#### 5.3 ADC and DAC

- `adc1` channels 18/19 on `PA4`/`PA5` (`A0`/`A1`), `adc3` channels 6–9 on
  `PE12`–`PE15` (`A2`–`A5`); all are 12-bit, gain 1, internal reference, with
  maximum acquisition time.
- `dac1` channels 1/2 are 12-bit on `PA4`/`PA5`.
- `analog-switch-gpios = <&gpioi 8 GPIO_ACTIVE_HIGH>`.
- VENTUNO Q ADC raw range is expected to be `0..4095`; do not reuse UNO Q's
  14-bit scaling. Live `analog/read` calls on 2026-12-28 returned raw 12-bit
  values in range for `A0`..`A5` (logical pins `14`..`19`). Electrical voltage
  accuracy/reference behavior and ADC/DAC sharing on `A0`/`A1` are still
  **unverified** (VENT-101).

#### 5.4 MCU UART

- `serials = <&usart3>` at 115200 on `PB10`/`PB11` (`D1`/`D0`).
- `Serial`/Monitor is the router CDC ACM `board_cdc_acm_uart`.
- Unlike UNO Q, `usart3` pins are not shared with `D20`/`D21`.
- Framing options, buffer limits, and conflict behavior remain **unverified**
  (VENT-102).

#### 5.5 PWM

The overlay defines 500 Hz PWM channels on `D3` (`pwm3` ch4 `pb1`), `D5`
(`pwm3` ch2 `pb5`), `D6` (`pwm8` ch4 `pb2`, complementary), `D9` (`pwm4` ch2
`pb7`), and `D11` (`pwm12` ch2 `pb15`), plus `pwm3` ch1 `pc6` and `pwm4` ch3
`pg2`. `pwm-pin-gpios` matches those seven entries.

**Blocker / discrepancy:** documentation lists `D3`, `D5`, `D6`, `D9`, `D10`,
and `D11` as PWM-capable, but the overlay has no `D10` PWM channel and instead
maps `PC6`/`PG2`, which also appear among the 4 MCU RGB LED pins. The final
header PWM pin set and LED/PWM pin-mux conflict must be resolved by compiling
and observing behavior before implementation. Keep 8-bit duty as the working
baseline, but verify frequency/duty resolution on hardware. Live on
2026-12-28, `pwm/write` accepted `D3` duties `128`, `255`, and `0`, and rejected
`D4` and `D10` with `1003`; oscilloscope/electrical frequency and duty
observation remains open.

#### 5.6 MCU RGB LEDs

- `builtin-led-gpios` contains 12 active-low entries in order: `GPIOG6`,
  `GPIOK2`, `GPIOG3`, `GPIOD10`, `GPIOK1`, `GPIOG4`, `GPIOG5`, `GPIOK0`,
  `GPIOD11`, `GPIOG8` (`TIM16_CH1N`), `GPIOC6` (`TIM3_CH1`), and `GPIOG2`
  (`TIM4_CH3`).
- Exact RGB group/color ordering, core API, brightness/PWM capability, boot
  state, and companion exposure remain **unverified** (VENT-103). These are MCU
  LEDs and are distinct from the Linux `pca963x` LED channels.

#### 5.7 MCU LED matrix

- Geometry is 8 rows × 13 columns (`canvasWidth=13`, `canvasHeight=8`),
  matching UNO Q's logical geometry.
- Driven through `timers17` / `counter_matrix` (`LED_MATRIX_COUNTER`), with pins
  including `PH2`–`PH15`, `PG13` (internal SPI RDY), and `PI8` (analog switch
  for VREF).
- Core library `Arduino_LED_Matrix 0.1.3` exposes `matrixBegin`, `matrixEnd`,
  `matrixPlay`, `matrixSetGrayscaleBits` (up to 3 bits / 8 gray levels),
  `matrixGrayscaleWrite`, and `matrixWrite`. `loadFrame` accepts `uint32_t[4]`
  with a bit-reversing path; `loadPixelsToBuffer` has known packing/OOB/partial
  line concerns.
- The 13-byte frame length and `begin`/`frame`/`clear`/`end` RPCs were verified
  live for the logo and corner/orientation frames (RPC success and clean
  `clear`/`end`). Physical panel orientation, grayscale response, brightness,
  and clear appearance still require visual verification (VENT-006, VENT-104).

#### 5.8 MCU CAN controllers

- `fdcan1`/`fdcan2`/`fdcan3` are enabled with `cannectivity` channels 0–2
  (state LED placeholder `red_led_3`), `CONFIG_USBD_GS_USB_MAX_CHANNELS=3`, and
  `CONFIG_CAN_FD_MODE=y`.
- MCU CAN library exposes Classic/FD frames (`CanFDMsg` up to 64 bytes,
  `beginFD`, `writeFD`, `readFD`, filters). Host access is through Linux
  `gs_usb` SocketCAN (see 7).

### 6. Linux GPIO, LEDs, I2C/SPI, button, HAT

#### 6.1 GPIO controllers

| Device | Controller | Lines | Permissions |
| --- | --- | --- | --- |
| `/dev/gpiochip0` | `c440000.spmi:pmic@0:gpio@8800` | 12 | `root:gpiod 0660` |
| `/dev/gpiochip1` | PMIC 2 | 12 | `root:gpiod 0660` |
| `/dev/gpiochip2` | `f100000.pinctrl` | 134 | `root:gpiod 0660` |
| `/dev/gpiochip3` | `3440000.pinctrl` | 23 | `root:gpiod 0660` |

The default user is in `gpiod` (985) and can use these devices normally without
permission changes.

- `gpiochip2` line 47 is used by the router service around MCU readiness.
- Line 95 signals end of boot animation.
- Line 78 is toggled on router stop and is also OpenOCD `srst`/`trst`.
- Line 79 is unnamed/unused/input/active-high.
- The `gpio-keys` device-tree node describes a `Sleep Button` (`linux,code
  0x8e`) on gpiochip2 line 69 (`gpios` bytes `00 00 00 40 00 00 00 45 00 00 00
  00`, phandle `0x40`, pin `0x45`, flags `0`), but no sleep input device is
  enrolled and line 69 is not claimed. The only input devices are `pmic_pwrkey`
  and `pmic_resin`.
- **Unverified (VENT-105):** physical Linux user-button mapping and polarity
  (line 79 vs sleep-button line 69), and edge/debounce/ownership semantics.

#### 6.2 Linux onboard RGB LEDs

- 12 kernel LED channels `pca963x:{red,green,blue}` and `_1.._3` on `i2c-13`
  at address `0x22` (`nxp,pca9635`), each `max_brightness=255`.
- Brightness files are `root:gpiod 0664`; `/dev/leds/builtin/led{1..4}_{r,g,b}`
  symlinks map in order (`led1` = unsuffixed group, `_1` = group 2, `_2` =
  group 3, `_3` = group 4). `mmc0::` is also present.
- The App Lab container mounts all 12 symlinks and can read/write
  `/dev/leds/builtin/led1_r/brightness`.
- Unlike UNO Q, these LEDs have `max_brightness=255` (analog/PWM brightness)
  rather than binary `max_brightness=1`. They are separate from the MCU RGB
  LEDs.

#### 6.3 Linux I2C/SPI

- `/dev/i2c-12` (`Geni-I2C`), `/dev/i2c-13` (`cci1_i2c1_gpio`), `/dev/i2c-14`
  (`dpu_dp_aux`), all `root:root 0600`.
- No host `/dev/spidev*`. MCU header buses are not exposed as Linux
  spidev/i2c nodes.

#### 6.4 40-pin HAT header

**Unverified:** no verified HAT GPIO/I2C/SPI/UART device mapping exists yet. Do
not infer offsets, bus numbers, or `/dev` nodes from UNO Q. Bluetooth UART
conflicts on HAT pins 8, 10, 11, and 36 (per official documentation) must be
enforced once mapped (VENT-106).

### 7. Network, USB, CAN-FD, storage, media

- **Network:** Wi-Fi `wlp3s0` connected via NetworkManager, Ethernet `end0` up
  with no carrier, Bluetooth `hci0` up. `nmcli`, `bluetoothctl`, `ethtool`,
  `/usr/sbin/ip`, and `tc` are present. (SSID, address, and MAC omitted.)
- **CAN-FD:** `can0`, `can1`, `can2` are `gs_usb` SocketCAN netdevs (USB
  `3-1:1.0`, CAN-FD timing parameters, clock 240 MHz), currently `DOWN`/
  `STOPPED`; `gs_usb` and `can_dev` modules are loaded; `socket(AF_CAN)`
  create/bind succeeds. `/dev/ttyACM0` is the CDC ACM interface of the same
  composite USB device and is aliased `/dev/ttySTM0`.
  **Unverified (VENT-107):** bitrate/data-bitrate/sample-point bring-up and
  transceiver loopback.
- **Storage/media:** eMMC (`mmcblk0`) and loop devices are present;
  `/dev/video32` and `/dev/video33` exist (`root:video 0660`). Treat these as
  OS-managed, not Meadow MCU features.

### 8. App Lab conventions

- App layout: `app.yaml` (name/icon/description/bricks), `python/main.py`
  (required entry point ending in `App.run()`), optional
  `python/requirements.txt`, optional `sketch/sketch.ino` + `sketch/sketch.yaml`,
  optional `assets/`, and build output `.cache/` (do not edit; gitignore it).
- Only one app runs at a time; `app start` implicitly stops a running app.
- CLI commands include `app new` (optional sketch), `app build --target
  unoq|ventunoq` (builds a release archive), `app details`, `app ps`, `app
  stop`, `app restart`, `app logs`, `app export`, `app import`, `app install`.
- An example app compiles its sketch to
  `.cache/sketch/sketch.ino.elf-zsk.bin`, `.bin`, and `.hex`.
- Stock App Lab compose for a running app: `user: 1000:1000`; `group_add`
  includes `44,29,993,20,127,125,989,985,1000`; bind mounts include the app
  directory, `/dev`, app runtime dir, `/run/udev` ro, `/run/user/1000/pipewire-0`,
  `/sys/firmware/devicetree/base/model` ro, `/usr/share/qcom` ->
  `/run/host-qcom` ro, all 12 `/dev/leds/builtin/led{1..4}_{r,g,b}` symlinks,
  router sockets, and cloud connector sockets; `device_cgroup_rules` are
  present; `security_opt` is `apparmor=arduino-docker-profile`; there are no
  `Devices` entries.
- `arduino-app-cli.service` runs the CLI daemon as uid/gid 1000 after
  `network-online.target`, `docker.service`, and `arduino-router.service`.

## Implemented V1 capability and support matrix

**Status key:** **mock-tested** means implemented, build-verified with
warnings as errors, and covered by unit/mock-transport tests; **live-verified**
means the operation completed end-to-end on an actual board with sanitized
evidence; **hardware-open** means live behavior or physical/electrical
verification on a VENTUNO Q is still pending or incomplete. No V1 item below is
claimed as hardware-verified merely because mock tests pass.

### Platform identity and Linux MPU surface

| Surface | V1 state | Notes |
| --- | --- | --- |
| Board detection | mock-tested; live-verified | `ArduinoVentunoQBoard` requires the exact case-insensitive `arduino,monza` compatible token when `compatible` is present/non-empty; a present compatible string is authoritative and `arduino,imola` is rejected. Only when compatible is absent/empty may model fallback match `Arduino Ventuno Q`, `Ventuno Q`, or `Monaco Monza`. Diagnostics reported `Model: Arduino Ventuno Q` and compatible `arduino,monza qcom,monaco-monza qcom,qcs8300`. |
| Device info / platform selection | mock-tested; live-verified | `ArduinoVentunoQDeviceInfo` reports `MeadowPlatform.EmbeddedLinux` and model `Arduino Ventuno Q`; `MeadowOS` has a distinct `Meadow.ArduinoVentunoQ` case, leaving UNO Q selection unchanged. Diagnostics logged model, OS `24.04.5 LTS (Noble Numbat)`, `Platform: EmbeddedLinux`, capabilities, and pin count. |
| `Device.Capabilities` | mock-tested; live-verified | Reports Linux MPU path only: `AnalogCapabilities(false, null)`, `NetworkCapabilities(hasWifi: true, hasEthernet: true)`, `StorageCapabilities(true)`. Bluetooth and MCU capabilities are not claimed here. Diagnostics reported `Wi-Fi=True, Ethernet=True, Analog=False, Storage=True`. |
| Linux onboard RGB LEDs | mock-tested; live-verified (physical appearance open) | 12 pins `Pins.Led1Red`–`Pins.Led4Blue` mapped to `pca963x:red`, `green`, `blue` and `_1`..`_3`, each `max_brightness=255`. `LedOutputPort.State = true` writes `255`, `false` writes `0`, and writing `false` while a non-`none` kernel trigger is active throws `InvalidOperationException`. Diagnostics logged all 12 channels and toggled true/false with state readback; physical LED appearance is still a visual check. |
| Linux path guards | mock-tested; live-verified | General Linux GPIO, interrupts, bi-directional ports, counters, and signal analyzers are rejected; local Linux I2C/SPI overloads are rejected before opening `/dev`; analog/PWM on LED pins are rejected. Direct serial creation for `/dev/ttySTM0` throws `PlatformNotSupportedException`, and serial discovery filters the resolved reserved node. Diagnostics reported all unsupported-path checks as PASS, including the reserved `/dev/ttySTM0` rejection. |
| Internal Linux buses | reserved | `/dev/i2c-12`, `/dev/i2c-13`, `/dev/i2c-14` are `root:root 0600`; there is no host `/dev/spidev*`; they are not exposed as Arduino headers or Qwiic. No Linux HAT GPIO, user button, or CAN-FD API is implemented in V1 (V2 tasks). |
| Wire vs SPI controller mapping | verified + mock-tested | `Wire` = `i2c4` (D20 SCL/D21 SDA), `Wire1` = `i2c3` Qwiic, `Wire2` = `i2c2`; header `SPI` = `spi2` bus 0 (D10–D13). `SPI1`/`spi3` is not exposed in V1. Live `i2c/configure` accepted buses 0-2 and rejected bus 3 (`1007`); live `spi/configure` accepted bus 0 and rejected bus 1 (`1007`). |

### Bridge availability and pinout

| Surface | V1 state | Notes |
| --- | --- | --- |
| Bridge status/probe | mock-tested; live-verified | `ArduinoVentunoQBridgeStatus` reports `NotInitialized`, `Unavailable`, or `Available`, socket path, protocol version, and unavailable reason. `TryInitializeBridge()` probes `meadow/ventunoq/v1/info` with a 2 s timeout, publishes an atomic snapshot, and never falls back for expected failures. Live diagnostics, LED matrix, relay sample, and harness runs reported `Bridge state: Available`, socket `/var/run/arduino-router.sock`, protocol `meadow/ventunoq/v1`, and companion available. |
| Pin exposure | mock-tested; live-verified | Twelve LED pins are always available. Logical header pins `D0`-`D21` and `A0`-`A5` (aliases of logical pins `14`-`19`) appear only while Bridge is available, giving 40 pins total (`12` LED + `22` digital + `6` analog). Missing header pin lookup throws `KeyNotFoundException` with the Bridge reason. Diagnostics reported 40 pins and PASS for `GetPin` D13/A0/D3/D10 metadata and Bridge pin guard checks; the unavailable-Bridge exposure path is mock-tested. |
| Companion wrapper | mock-tested; all 16 methods exercised live; successful device I2C transfer hardware-open | `BridgeCompanion` exposes `ArduinoVentunoQCompanion` with protocol `meadow/ventunoq/v1`, local validation, chunked SPI/I2C transfers, and bridge exception propagation. Live `info`, `digital/configure|write|read`, `analog/read`, `pwm/write`, `spi/configure|transfer`, `i2c/configure`, `matrix/begin|frame|clear|end`, and I2C validation/error paths succeeded; `i2c/read|write|exchange` to relay `0x11` returned `1005`, so successful I2C device transfer/relay operation remains hardware-open. |

### MCU Bridge-backed surface (`meadow/ventunoq/v1`)

| Surface | V1 state | Notes |
| --- | --- | --- |
| Digital I/O `D0`–`D21` | mock-tested; live-verified | Output is push-pull only; input supports disabled/pull-up/pull-down resistor modes; interrupts, bi-directional ports, counters, and signal analyzers are rejected. Live checks: D13 output HIGH/LOW with readback, D2 pull-up/pull-down reads, invalid pin `1001`, invalid mode `1002`. |
| ADC `A0`–`A5` | mock-tested; raw reads live-verified; electrical calibration open | Logical pins `14`–`19`, 12-bit resolution, raw `0..4095`; live `analog/read` returned raw in-range values for all six channels. Electrical voltage accuracy/reference and DAC sharing await hardware verification. DAC is V2. |
| PWM | mock-tested; RPC live-verified; electrical output open | Verified overlay header set `D3`, `D5`, `D6`, `D9`, `D11` at fixed 500 Hz, 8-bit duty `0..255`. `D10` is rejected explicitly until the official pin-table/overlay (`PC6`/`PG2` LED-pin) discrepancy is reconciled; non-PWM pins are rejected before RPC. Live `D3` duty `128`/`255`/`0` accepted; `D4`/`D10` rejected with `1003`. Oscilloscope-level frequency/duty checks remain open. |
| SPI | mock-tested; RPC path live-verified; loopback/external check open | Bus `0` only (`SPI`/`spi2`; D10 SS, D11 MOSI, D12 MISO, D13 SCK), modes `0..3`, positive speed, 64-byte chunking; `SPI1` is not exposed. Live: unconfigured transfer `1004`, bus `1` configure `1007`, bus `0` configure, empty/4-byte/65-byte chunked transfers, raw 65-byte transfer rejected `1002`. Loopback/external protocol verification remains open. |
| I2C | mock-tested; configure/validation live-verified; device transfer hardware-open | Buses `0` (`Wire`/header), `1` (`Wire1`/Qwiic), `2` (`Wire2`); 7-bit addresses, Standard/Fast/FastPlus validation, 64-byte chunked write/read/exchange. Live: bus 3 configure `1007`, unconfigured bus 0 write `1005`, bus 1 configure at 100 kHz; relay `0x11` read/write/exchange returned `1005` and a 1..127 scan on buses 1/0/2 found zero ACK addresses. |
| LED matrix 8×13 | mock-tested; RPC path live-verified; physical visual check open | 13-byte row-major LSB-first frame (`i = row * 13 + col`), direct `matrixWrite`, begun-state validation in sketch and wrapper for begin/frame/clear/end. Live `begin`/`frame`/`clear`/`end` succeeded for the logo and corner/orientation frames and the sample exited 0; frame-before-begin returned `1006`. Core grayscale helpers are not exposed in V1; physical orientation/brightness/grayscale/clear appearance remain visual checks (VENT-104). |
| Failure behavior | mock-tested; live router/app error paths verified; timeout/disconnect live open | Router missing-method code `2`, timeout, disconnect, protocol mismatch, and application errors `1001`–`1009` propagate as bridge exceptions; no local gpiod/spidev/I2C fallback. Live observed: invalid pin `1001`, invalid mode/address/oversized raw transfer `1002`, non-PWM `1003`, unconfigured SPI `1004`, I2C errors `1005`, matrix state `1006`, unsupported bus `1007`, RPClite malformed call `0xFD` (253), and 300-byte request rejected by router code `6` (`message size exceeds the limit`) with `info` succeeding afterward. Live timeout/disconnect, `1008`, and `1009` paths remain open. |
| Reserved router serial | verified + mock-tested | `/dev/ttySTM0` (udev symlink to `/dev/ttyACM0`) is owned by `arduino-router`; it is excluded from generic serial discovery and rejected on direct open. Diagnostics reported the reserved `ttySTM0` rejection as PASS. |

### Companion, samples, and deployment

- **Companion sketch:** [`companion/ArduinoVentunoQMeadowBridge/`](companion/ArduinoVentunoQMeadowBridge/README.md)
  contains `ArduinoVentunoQMeadowBridge.ino`, `MeadowBridgeSupport.h`,
  `sketch.yaml` (FQBN `arduino:zephyr:ventunoq`, core 1.1.0, RPClite 0.4.0), and
  protocol/error documentation. It registers 16 methods under
  `meadow/ventunoq/v1`. On-device compile with `--profile default`, flash with
  `flash_sketch.cfg`, `info`, `digital/*`, `analog/read`, `pwm/write`, `spi/*`,
  `i2c/configure`, `matrix/*`, and live router/application error paths were
  verified on hardware on 2026-12-28. Successful I2C device transfer remains
  **hardware-open**: relay `0x11` on bus `1` returned `1005` and the bus scan
  found zero ACK addresses.
- **Companion wrapper:** `Meadow.Linux/Bridge/ArduinoVentunoQCompanion.cs`.
- **Diagnostics:** [`samples/ArduinoVentunoQDiagnostics/`](samples/ArduinoVentunoQDiagnostics/)
  (builds with `-warnaserror`; no separate README/deploy script, matching UNO Q
  diagnostics layout). On-hardware diagnostics completed with
  `Diagnostics complete.`: board identity/OS/capabilities, 40 pins, Bridge
  `Available` with companion available, all 12 Linux LED toggles/readbacks, all
  unsupported-path checks PASS, and all Bridge surface metadata/guard checks
  PASS. Container warnings about missing `nmcli`/`ip`/`lsb_release`, the missing
  Meadow daemon, and `ip` fallback were non-fatal.
- **LED matrix sample:** [`samples/ArduinoVentunoQLedMatrix/`](samples/ArduinoVentunoQLedMatrix/README.md)
  and its `howto/` guide; deploy script `deploy-ventunoq-led-matrix.ps1`.
  Full deploy (including companion compile/flash) and app-only runs were
  verified live with logo and corner/orientation patterns (`LED_MATRIX_EXIT=0`);
  physical matrix orientation/brightness/clear observation remains open.
- **Relay + matrix sample:** [`samples/ArduinoVentunoQRelayMatrix/`](samples/ArduinoVentunoQRelayMatrix/README.md)
  and its `howto/` guide; deploy script `deploy-ventunoq-relay-matrix.ps1`.
  Preserves Qwiic bus `1`, `0x11` relay address, hold-5 s parity, local
  `Meadow.* 1.0.0.0` + `4-ChannelSpdtRelay.dll 2.5.0.0` pairing, firmware
  logging, and cleanup; the shared deploy/companion path is live-verified, but
  the relay sample's live run failed initializing the relay at `0x11` with
  `i2c/write` application error `1005` after Bridge `Available` and all four
  digit frames loaded. It is **not** a successful relay cycling run. I2C bus `1`
  at `0x11` should be checked physically (connection, power, cable, address,
  Qwiic connector, pull-ups); the relay cycle and physical relay/visual checks
  remain **hardware-open**.
- **Deploy scripts:** require `-Device`, `-RemoteRoot`, and `-ContainerImage`;
  accept optional `-User`, `-IdentityFile`, `-ContainerDotnet` (default
  `dotnet`, validated by `Assert-SingleQuoteSafe`), and `-Dotnet`; require
  `-OpenOcd`, `-OpenOcdDir`, `-OpenOcdConfig`, and `-GpioChipPath` unless
  `-SkipSketchDeploy`. The run step is `docker run --rm --user 0:0` with the
  host `/sys/firmware/devicetree/base` mounted read-only at
  `/run/meadow/device-tree` and `MEADOW_DEVICETREE_PATH=/run/meadow/device-tree`,
  `/var/run/arduino-router.sock`, and the staged app at `/app` (ro), plus
  `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1` and sample environment variables;
  `--entrypoint` is `-ContainerDotnet` and the image is `-ContainerImage`. No
  `--privileged` flag or host `.NET`/`ip`/ARM64 library mounts are used. Sketch
  flashing invokes the installed `flash_sketch.cfg` directly with the verified
  variant/FQBN; the direct flash flow was verified live, and the same OpenOCD
  `flash_sketch.cfg` flash/reset recovered an unresponsive MCU/companion
  (`shutdown command invoked`) with a following `--info` returning
  `protocol=meadow/ventunoq/v1`. The duplicate `boards.txt` upload address and
  effective `remoteocd` offset remain **hardware-open**.
- **Container runtime notes:** Docker masks `/sys/firmware` inside the
  container, so `/proc/device-tree` exists as a symlink but its target is not
  visible; the `/run/meadow/device-tree` mount with `MEADOW_DEVICETREE_PATH`
  is required for board detection. Minimal runtime containers may lack
  `/var/lib/dbus/machine-id` or have an empty `/etc/machine-id` (handled by
  fallback to `/etc/machine-id`, `/etc/hostname`, `/etc/os-release`, and
  `/proc/cpuinfo` with safe defaults), and may lack `nmcli`/`ip` (handled with
  a warning and an empty network-adapter collection instead of failing
  startup). Missing `lsb_release` produces a harmless shell message during OS
  info collection. The live diagnostics container output confirmed these
  non-fatal warnings (`nmcli`/`ip` unavailable, `lsb_release` missing, Meadow
  daemon connection refused) while still reporting the correct board identity,
  pin count, Bridge state, and diagnostics completion.
- **.NET runtime assumption:** host `.NET` and the stock App Lab Python image
  lack .NET; host/stock App Lab `.NET` availability remains unresolved, so
  deployment requires an approved runtime container/image providing the .NET 8
  runtime passed with `-ContainerImage`/`-ContainerDotnet`. A runtime-only .NET 8
  container image was verified live with the LED matrix sample in the root
  container with the router socket and device-tree mounts.

## Voltage-domain caveat

Voltage levels and electrical reuse of the 40-pin HAT, JMISC, JSPI, JOMEGA,
UNO, and Qwiic headers have not been electrically verified on VENTUNO Q. Do not
assume UNO Q's 1.8 V JMISC / 3.3 V Arduino header split or connect 3.3 V/5 V
signals directly to MPU SoC GPIO until the VENTUNO Q voltage domains are
confirmed against official documentation or measurement.

## Open VENT-001/implementation blockers

1. Companion compile/flash through the direct `flash_sketch.cfg`/OpenOCD flow,
   live `meadow/ventunoq/v1/info`, all 16 companion methods through success or
   error paths, live router/application error codes, and the request-size limit
   are verified live. Still resolve the successful I2C device transfer/relay
   path: relay `0x11` on Qwiic bus `1` returns `1005` and a 1..127 scan on buses
   `1`/`0`/`2` finds zero ACK addresses; verify physical relay connection,
   power, cable, address, Qwiic connector, and pull-ups, then rerun the relay
   sample before claiming relay parity.
2. Resolve the effective `remoteocd`/OpenOCD flash address and duplicate
   `boards.txt` entries (the direct `flash_sketch.cfg` flow at `0x8100000` is
   live-verified and was used for MCU reset/recovery).
3. Complete the live verification still open for SPI loopback/external checks,
   ADC/PWM electrical calibration, and timeout/disconnect/`1008`/`1009` error
   paths.
4. Verify the Arduino App Lab/IDE-managed deployment flow. The root-container
   runtime path is verified live with a runtime-only .NET 8 container image and
   the router socket/device-tree mounts for the LED matrix, relay (up to the
   `1005` I2C failure), diagnostics, and harness; host `.NET` and stock App Lab
   Python image `.NET` availability remain unresolved.
5. Resolve the VENTUNO Q PWM header pin set and `D10`/`PC6`/`PG2` LED-pin
   conflicts.
6. Confirm Linux user-button mapping/polarity (line 79 vs sleep-button line 69).
7. Discover the complete 40-pin HAT pin/controller map and Bluetooth UART
   conflict mapping.
8. Verify CAN-FD bitrate/data-bitrate bring-up and transceiver loopback.
9. Verify MCU RGB LED color/group labels, core API, active-low behavior, and boot
   state.
10. Verify LED matrix brightness/grayscale/orientation/clear behavior, plus
    physical checks for matrix orientation/brightness, relay contacts/indicators,
    and RGB LED visuals.
11. Verify `Serial1` (`usart3`) framing/buffering and `D0`/`D1` conflicts, and
    DAC behavior/sharing on `A0`/`A1`.

## Related planning and reference files

- [`VENTUNO_TODO.md`](../../../VENTUNO_TODO.md) — VENTUNO Q implementation plan,
  discovery checklist, feature matrix, acceptance criteria, and the recorded
  V1 build/mock-test evidence.
- [`README.md`](README.md) — Linux platform summary and links.
- [`companion/ArduinoVentunoQMeadowBridge/README.md`](companion/ArduinoVentunoQMeadowBridge/README.md)
  — VENTUNO Q companion protocol, error codes, wiring/loopback notes, and
  dependency versions.
- [`samples/ArduinoVentunoQLedMatrix/README.md`](samples/ArduinoVentunoQLedMatrix/README.md)
  and [`samples/ArduinoVentunoQRelayMatrix/README.md`](samples/ArduinoVentunoQRelayMatrix/README.md)
  — VENTUNO Q sample and deployment documentation (including `howto/` guides).
- [`samples/ArduinoVentunoQDiagnostics/`](samples/ArduinoVentunoQDiagnostics/)
  — VENTUNO Q diagnostics app.
- `tests/Meadow.Linux.Unit.Tests/ArduinoVentunoQ*.cs` — VENTUNO Q board,
  platform-selection, capability, pinout, Bridge, companion, and hardening
  tests.
- [`arduino-uno-q.md`](arduino-uno-q.md) — UNO Q platform/capability
  documentation used as a structural template only; its protocol and pin facts
  do not apply to VENTUNO Q.
- [`companion/ArduinoUnoQMeadowBridge/README.md`](companion/ArduinoUnoQMeadowBridge/README.md)
  — UNO Q companion protocol pattern; not VENTUNO Q protocol truth.
