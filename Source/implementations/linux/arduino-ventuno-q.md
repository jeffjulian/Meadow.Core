# Meadow Linux on Arduino VENTUNO Q — Verified Hardware Baseline

## Status

This document is the sanitized VENT-001 hardware baseline for Arduino VENTUNO Q
and the V1 implementation/support state. Facts below are from an actual board.
The V1 platform, `meadow/ventunoq/v1` companion sketch/wrapper, diagnostics, LED
matrix and relay+matrix samples, deploy scripts, and mock-transport tests are
implemented. As of 2026-12-28, `Meadow.Linux` and all three VENTUNO Q sample
projects build with `-warnaserror`, and the Linux unit suite reports 319 passed /
0 failed / 0 skipped. Those are build and mock-test results only: live companion
compile/flash/router/Bridge/RPC behavior, deployment, and physical/visual checks
remain open hardware-verification blockers listed below. V2 work remains planned
in [`VENTUNO_TODO.md`](../../../VENTUNO_TODO.md) under the separate
`meadow/ventunoq/v1` protocol namespace; nothing in the implemented support
matrix should be read as live hardware verification beyond the cited VENT-001
discovery facts.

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
| OS | Ubuntu 24.04.4 LTS (Noble), `aarch64` |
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
`sketch.yaml` pins `Arduino_RPClite 0.4.0`. On-device companion compilation and
flashing remain unverified hardware-verification items.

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
  notification arrays). Live router error codes and the effective Bridge
  request-size limit remain **unverified**; the UNO Q 256-byte request / 64-byte
  SPI/I2C chunk caps are the working baseline until confirmed.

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

#### 5.3 ADC and DAC

- `adc1` channels 18/19 on `PA4`/`PA5` (`A0`/`A1`), `adc3` channels 6–9 on
  `PE12`–`PE15` (`A2`–`A5`); all are 12-bit, gain 1, internal reference, with
  maximum acquisition time.
- `dac1` channels 1/2 are 12-bit on `PA4`/`PA5`.
- `analog-switch-gpios = <&gpioi 8 GPIO_ACTIVE_HIGH>`.
- VENTUNO Q ADC raw range is expected to be `0..4095`; do not reuse UNO Q's
  14-bit scaling. Exact Zephyr core DAC behavior and ADC/DAC sharing on
  `A0`/`A1` are still **unverified** (VENT-101).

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
baseline, but verify frequency/duty resolution on hardware.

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
- Frame packing, protocol frame length, orientation, grayscale response,
  brightness, and clear behavior require hardware/visual verification before
  claiming parity (VENT-006, VENT-104).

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
warnings as errors, and covered by unit/mock-transport tests; **hardware-open**
means live behavior or physical/electrical verification on a VENTUNO Q is still
pending. No V1 item below is claimed as hardware-verified merely because mock
tests pass.

### Platform identity and Linux MPU surface

| Surface | V1 state | Notes |
| --- | --- | --- |
| Board detection | mock-tested | `ArduinoVentunoQBoard` requires the exact case-insensitive `arduino,monza` compatible token when `compatible` is present/non-empty; a present compatible string is authoritative and `arduino,imola` is rejected. Only when compatible is absent/empty may model fallback match `Arduino Ventuno Q`, `Ventuno Q`, or `Monaco Monza`. |
| Device info / platform selection | mock-tested | `ArduinoVentunoQDeviceInfo` reports `MeadowPlatform.EmbeddedLinux` and model `Arduino Ventuno Q`; `MeadowOS` has a distinct `Meadow.ArduinoVentunoQ` case, leaving UNO Q selection unchanged. |
| `Device.Capabilities` | mock-tested | Reports Linux MPU path only: `AnalogCapabilities(false, null)`, `NetworkCapabilities(hasWifi: true, hasEthernet: true)`, `StorageCapabilities(true)`. Bluetooth and MCU capabilities are not claimed here. |
| Linux onboard RGB LEDs | mock-tested | 12 pins `Pins.Led1Red`–`Pins.Led4Blue` mapped to `pca963x:red`, `green`, `blue` and `_1`..`_3`, each `max_brightness=255`. `LedOutputPort.State = true` writes `255`, `false` writes `0`, and writing `false` while a non-`none` kernel trigger is active throws `InvalidOperationException`. |
| Linux path guards | mock-tested | General Linux GPIO, interrupts, bi-directional ports, counters, and signal analyzers are rejected; local Linux I2C/SPI overloads are rejected before opening `/dev`; analog/PWM on LED pins are rejected. Direct serial creation for `/dev/ttySTM0` throws `PlatformNotSupportedException`, and serial discovery filters the resolved reserved node. |
| Internal Linux buses | reserved | `/dev/i2c-12`, `/dev/i2c-13`, `/dev/i2c-14` are `root:root 0600`; there is no host `/dev/spidev*`; they are not exposed as Arduino headers or Qwiic. No Linux HAT GPIO, user button, or CAN-FD API is implemented in V1 (V2 tasks). |
| Wire vs SPI controller mapping | verified + mock-tested | `Wire` = `i2c4` (D20 SCL/D21 SDA), `Wire1` = `i2c3` Qwiic, `Wire2` = `i2c2`; header `SPI` = `spi2` bus 0 (D10–D13). `SPI1`/`spi3` is not exposed in V1. |

### Bridge availability and pinout

| Surface | V1 state | Notes |
| --- | --- | --- |
| Bridge status/probe | mock-tested; hardware-open | `ArduinoVentunoQBridgeStatus` reports `NotInitialized`, `Unavailable`, or `Available`, socket path, protocol version, and unavailable reason. `TryInitializeBridge()` probes `meadow/ventunoq/v1/info` with a 2 s timeout, publishes an atomic snapshot, and never falls back for expected failures. |
| Pin exposure | mock-tested; hardware-open | Twelve LED pins are always available. Logical header pins `D0`–`D21` and `A0`–`A5` (aliases of logical pins `14`–`19`) appear only while Bridge is available, giving 40 pins total (`12` LED + `22` digital + `6` analog). Missing header pin lookup throws `KeyNotFoundException` with the Bridge reason. |
| Companion wrapper | mock-tested; hardware-open | `BridgeCompanion` exposes `ArduinoVentunoQCompanion` with protocol `meadow/ventunoq/v1`, local validation, chunked SPI/I2C transfers, and bridge exception propagation. |

### MCU Bridge-backed surface (`meadow/ventunoq/v1`)

| Surface | V1 state | Notes |
| --- | --- | --- |
| Digital I/O `D0`–`D21` | mock-tested; hardware-open | Output is push-pull only; input supports disabled/pull-up/pull-down resistor modes; interrupts, bi-directional ports, counters, and signal analyzers are rejected. |
| ADC `A0`–`A5` | mock-tested; hardware-open | Logical pins `14`–`19`, 12-bit resolution, raw `0..4095`; live analog reading/scaling and reference behavior await hardware verification. DAC is V2. |
| PWM | mock-tested; hardware-open | Verified overlay header set `D3`, `D5`, `D6`, `D9`, `D11` at fixed 500 Hz, 8-bit duty `0..255`. `D10` is rejected explicitly until the official pin-table/overlay (`PC6`/`PG2` LED-pin) discrepancy is reconciled; non-PWM pins are rejected before RPC. |
| SPI | mock-tested; hardware-open | Bus `0` only (`SPI`/`spi2`; D10 SS, D11 MOSI, D12 MISO, D13 SCK), modes `0..3`, positive speed, 64-byte chunking; `SPI1` is not exposed. |
| I2C | mock-tested; hardware-open | Buses `0` (`Wire`/header), `1` (`Wire1`/Qwiic), `2` (`Wire2`); 7-bit addresses, Standard/Fast/FastPlus validation, 64-byte chunked write/read/exchange. |
| LED matrix 8×13 | mock-tested; hardware-open | 13-byte row-major LSB-first frame (`i = row * 13 + col`), direct `matrixWrite`, begun-state validation in sketch and wrapper for begin/frame/clear/end. Core grayscale helpers are not exposed in V1; packing/orientation/brightness/clear remain physical hardware checks (VENT-104). |
| Failure behavior | mock-tested | Router missing-method code `2`, timeout, disconnect, protocol mismatch, and application errors `1001`–`1009` propagate as bridge exceptions; no local gpiod/spidev/I2C fallback. Live router error codes and request-size limits remain **unverified** hardware items. |
| Reserved router serial | verified + mock-tested | `/dev/ttySTM0` (udev symlink to `/dev/ttyACM0`) is owned by `arduino-router`; it is excluded from generic serial discovery and rejected on direct open. |

### Companion, samples, and deployment

- **Companion sketch:** [`companion/ArduinoVentunoQMeadowBridge/`](companion/ArduinoVentunoQMeadowBridge/README.md)
  contains `ArduinoVentunoQMeadowBridge.ino`, `MeadowBridgeSupport.h`,
  `sketch.yaml` (FQBN `arduino:zephyr:ventunoq`, core 1.1.0, RPClite 0.4.0), and
  protocol/error documentation. It registers 16 methods under
  `meadow/ventunoq/v1`; actual on-device compile, flash, and live `info`/RPC
  probes remain **hardware-open**.
- **Companion wrapper:** `Meadow.Linux/Bridge/ArduinoVentunoQCompanion.cs`.
- **Diagnostics:** [`samples/ArduinoVentunoQDiagnostics/`](samples/ArduinoVentunoQDiagnostics/)
  (builds with `-warnaserror`; no separate README/deploy script, matching UNO Q
  diagnostics layout). On-hardware diagnostics output remains pending.
- **LED matrix sample:** [`samples/ArduinoVentunoQLedMatrix/`](samples/ArduinoVentunoQLedMatrix/README.md)
  and its `howto/` guide; deploy script `deploy-ventunoq-led-matrix.ps1`.
- **Relay + matrix sample:** [`samples/ArduinoVentunoQRelayMatrix/`](samples/ArduinoVentunoQRelayMatrix/README.md)
  and its `howto/` guide; deploy script `deploy-ventunoq-relay-matrix.ps1`.
  Preserves Qwiic bus `1`, `0x11` relay address, hold-5 s parity, local
  `Meadow.* 1.0.0.0` + `4-ChannelSpdtRelay.dll 2.5.0.0` pairing, firmware
  logging, and cleanup; physical relay/visual checks remain **hardware-open**.
- **Deploy scripts:** require `-Device`, `-RemoteRoot`, and `-ContainerImage`;
  accept optional `-User`, `-IdentityFile`, `-ContainerDotnet` (default
  `dotnet`, validated by `Assert-SingleQuoteSafe`), and `-Dotnet`; require
  `-OpenOcd`, `-OpenOcdDir`, `-OpenOcdConfig`, and `-GpioChipPath` unless
  `-SkipSketchDeploy`. The run step is `docker run --rm --user 0:0` with only
  `/sys/firmware/devicetree/base` (ro), `/var/run/arduino-router.sock`, and the
  staged app at `/app` (ro), plus `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1` and
  sample environment variables; `--entrypoint` is `-ContainerDotnet` and the
  image is `-ContainerImage`. No `--privileged` flag or host `.NET`/`ip`/ARM64
  library mounts are used. Sketch flashing invokes the installed
  `flash_sketch.cfg` directly with the verified variant/FQBN; the duplicate
  `boards.txt` upload address and effective `remoteocd` offset remain
  **hardware-open**.
- **.NET runtime assumption:** host `.NET` and the stock App Lab Python image
  lack .NET; deployment requires an approved runtime container/image providing
  the .NET 8 runtime passed with `-ContainerImage`/`-ContainerDotnet`. That
  runtime path is not yet verified on hardware.

## Voltage-domain caveat

Voltage levels and electrical reuse of the 40-pin HAT, JMISC, JSPI, JOMEGA,
UNO, and Qwiic headers have not been electrically verified on VENTUNO Q. Do not
assume UNO Q's 1.8 V JMISC / 3.3 V Arduino header split or connect 3.3 V/5 V
signals directly to MPU SoC GPIO until the VENTUNO Q voltage domains are
confirmed against official documentation or measurement.

## Open VENT-001/implementation blockers

1. Compile and flash the implemented VENTUNO Q companion sketch
   (`ArduinoVentunoQMeadowBridge`) for `arduino:zephyr:ventunoq` through the
   supported App Lab/OpenOCD flow, and verify it is reachable over
   `/var/run/arduino-router.sock` (including live `meadow/ventunoq/v1/info`,
   all 16 parity RPC methods, and live router error codes).
2. Resolve the effective `remoteocd`/OpenOCD flash address and duplicate
   `boards.txt` entries.
3. Confirm Bridge request-size limit and live router error-code behavior.
4. Verify the deployment/runtime path: neither the host nor the stock App Lab
   Python container includes .NET, so the deploy scripts rely on a supplied
   runtime image (`-ContainerImage`/`-ContainerDotnet`) run as a root container
   with the router socket mounted. Confirm the actual image and live run on
   hardware without weakening socket permissions.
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
