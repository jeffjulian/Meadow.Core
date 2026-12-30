# Meadow Linux on Arduino VENTUNO Q — Verified Hardware Baseline

## Status

This document is the sanitized VENT-001 hardware baseline for Arduino VENTUNO Q
and the V1+V2 implementation/support state. Facts below are from an actual board.
The V1 platform, `meadow/ventunoq/v1` companion sketch/wrapper, diagnostics, LED
matrix and relay+matrix samples, deploy scripts, and mock-transport tests are
implemented. Phase 2 (`VENT-101`..`VENT-109`) added the V2 MCU DAC, MCU UART,
MCU RGB LEDs, matrix grayscale, Linux user button, 40-pin HAT guards, SocketCAN
transport, capability validation, and documentation updates under the same
separate `meadow/ventunoq/v1` protocol namespace. Linux MPU-side USB camera
photo capture (`LinuxUsbPhotoCamera : IPhotoCamera`) and Motion JPEG AVI video
recording (`LinuxUsbVideoCamera`/`MjpegAviWriter`) paths use V4L2 P/Invoke and
the `ArduinoVentunoQUsbCamera` sample, without MCU/Bridge RPCs or
`Meadow.Contracts` changes; the driver, sample, and its 58 unit tests now live in
the sibling `Meadow.Foundation` peripheral package
`Meadow.Foundation.Sensors.Camera.LinuxUsb`
(`Source/Meadow.Foundation.Peripherals/Sensors.Camera.LinuxUsb/`). As of
2026-12-30, `Meadow.Linux` builds with `-warnaserror` (0 warnings / 0 errors),
and the Linux unit suite reports **466 passed / 0 failed / 0 skipped**
(the 58 camera tests pass in `LinuxUsb.Unit.Tests` in Meadow.Foundation); the
V2 companion sketch compiled with
`arduino-cli compile --profile default` (latest 150,900 bytes flash / 14%,
57,368 bytes RAM / 21% after the 7-bit UART parity-mask fix) and flashed
cleanly via OpenOCD `flash_sketch.cfg`.

Live hardware evidence recorded on 2026-12-28 (V1) and 2026-12-29/30 (V2
probe, UART loopback, visual sweep, relay cycle, SocketCAN loopback, and USB
camera photo/video capture):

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
- A live V1 parity harness exercised all 16 V1 companion methods plus
  router/protocol error paths. The initial 2026-12-28 run failed the three relay
  I2C calls on Qwiic bus `1` at address `0x11` (`i2c/read`, `i2c/write`,
  `i2c/exchange`) with application error `1005`, and an address scan found zero
  ACK addresses. After physically reseating the Qwiic cable on 2026-12-30, a
  bus `1` scan found `0x11`; firmware register `0x13` returned `1`, register
  `0x10` writes succeeded, and the full relay + LED matrix sample ran with
  relays `1` through `4` switching on and off in order while the matrix showed
  digits `1`-`4` (cleanup turned all relays off and cleared/ended the matrix).
- Live router/protocol behavior was verified: missing method code `2`, malformed
  RPC call `0xFD` (253), a 300-byte request rejected by the router with code `6`
  (`message size exceeds the limit`), and `meadow/ventunoq/v1/info` still
  succeeding afterward. The sketch-side 256-byte request buffer and 64-byte
  SPI/I2C limits were also exercised.
- MCU flash/reset recovery was verified through OpenOCD `flash_sketch.cfg` with
  the installed loader/sketch image (`shutdown command invoked`), after which
  `--info` returned `protocol=meadow/ventunoq/v1`.
- Live V2 companion RPC probe (all with V1 `info`/`analog/read` preserved):
  DAC valid logical pins `14` (`A0`/DAC0) and `15` (`A1`/DAC1) returned `true`;
  invalid pin `13` returned `1001`; raw `4096`/`-1` returned `1002`; ADC readback
  tracked the DAC sweep on `A0`/`A1` (raw `0` -> ~`26`, `4095` -> `4055`, reset
  `0` -> `26`). UART before configure returned `1011`; invalid framing `1002`;
  `115200 8N1` configure returned `true`; empty write returned `0`; `abc`
  returned `3`; a 65-byte write returned `1002`; `available` returned `0` and a
  short read returned empty; read length `65` returned `1002`; `clear`/`close`
  returned `true`; post-close write returned `1011`; `9600 7E2` configure/close
  returned `true`. McLed valid `(0,0,true)` and `(3,2,false)` returned `true`;
  invalid index/channel returned `1002`. Matrix grayscale bits (1..3), grayscale
  frame (104 bytes, including a 104-zero clear frame), `end`, binary
  frame/clear, invalid lengths/levels, and pre-begin/post-end `1006` paths were
  verified through the companion.
- Live UART loopback (2026-12-30, D0↔D1 jumpered): `Serial1` loopback passed
  11/11 checks for `115200 8N1` (34-byte payload), a 100-byte chunked payload,
  and `9600 7E2` (8-byte payload); zero-length read returned `0`, and post-close
  write threw `InvalidOperationException`. The initial `9600 7E2` run returned
  the payload with bit 7 carrying parity (`0x37`→`0xB7`, `0x45`→`0xC5`,
  `0x32`→`0xB2`); the sketch now masks received bytes to the configured data
  width, and the rerun matched all bytes.
- Live V2 visual sweep (2026-12-30): a slow McLed sweep lit one channel at a
  time (2.5 s hold, 1 s gap, then all off). All four MCU RGB LEDs visibly cycled
  red, green, and blue one channel at a time and all channels ended off,
  confirming per-channel illumination/color control and active-low on/off
  behavior. A matrix sweep showed a uniform blue binary all-on frame, a visible
  brightness gradient during the 3-bit grayscale ramp, and an unlit panel after
  clear/end. Exact panel orientation direction, per-level intensity linearity,
  brightness/PWM capability, and McLed boot state remain open; DAC calibrated
  voltage also remains unobserved.
- Live SocketCAN internal loopback (2026-12-30): `can0` was brought up in a
  root `--network=host` container with `NET_ADMIN`/`NET_RAW` at classic
  500 kbps/sample-point 0.875 and CAN-FD data 2 Mbps/dsample-point 0.75 with
  `fd on loopback on`. A live harness passed 17/17 checks covering bus 0 to
  `can0`, classic standard/extended/RTR echo, CAN-FD 64-byte echo, classic frame
  on the FD bus, acceptance-filter accept/reject, `BitRate` classic/FD toggling,
  idempotent dispose, and post-dispose `ObjectDisposedException`. The interface
  was restored to `DOWN`/`STOPPED` with loopback off, FD off, MTU 16, and
  bitrate setting 500000. External transceiver/two-node traffic remains open.
- Live hardware topology probe (2026-12-30 UTC): `can0`/`can1`/`can2` have
  `type 280` (`AF_CAN`), operstate `down`, flags `0x40080`, MTU `16`, `gs_usb`
  CAN-FD timing, clock 240 MHz, USB `3-1:1.0`; `ip -details link show can0`
  reports `DOWN`/`STOPPED`. Network: `wlp3s0` type `1` up carrier `1`, PCI
  `0x17cb:0x1103`, driver `ath11k_pci`, NetworkManager connected/associated
  (`5.18 GHz`, `432.4 Mb/s`, link quality `69/70`; SSID/MAC omitted); `end0`
  type `1` down carrier `0`, supported `10/100/1000/2500baseT`; `nmcli` reports
  `wlp3s0:wifi:connected`, `end0:ethernet:unavailable`, and CAN interfaces
  unmanaged. Bluetooth: `hci0` Type Primary Bus UART, UP RUNNING, HCI/LMP 5.3,
  Qualcomm.
- Latest `gpiochip2` facts: lines `47`/`70`/`71`/`78`/`95` are output/unused
  active-high; line `79` is `"Home Key"`, input, active-low, `[used]` by kernel
  `gpio-keys`; line `69` is `"Sleep Button"`, input, active-high, `[used]` by
  kernel `gpio-keys`. Both `gpioget` attempts fail with `Device or resource
  busy`. Device tree `/gpio-keys/vertical-button` is label `Home Key`,
  `linux,code 0x66`, gpiochip2 pin 79, active-low flag, 60 ms debounce, wakeup;
  `/gpio-keys/sleep-button` is label `Sleep Button`, `linux,code 0x8e`,
  gpiochip2 pin 69, active-high, wakeup. `/proc/bus/input/devices` shows the
  `gpio-keys` keyboard (`event0`).
- Live USB camera photo/video capture (2026-12-30): an attached USB UVC camera
  is bound to `uvcvideo`, with capture node `/dev/video0` and metadata node
  `/dev/video1` (also reachable through `/dev/v4l/by-id` on the host).
  `/dev/video32` and `/dev/video33` are Qualcomm Iris VPU mem2mem codec nodes
  (`msm_vidc_v4l2`, `qcom,qcs8300-iris`), not cameras. The Meadow
  `LinuxUsbPhotoCamera`/`LinuxUsbVideoCamera` implementations (now in the
  sibling Meadow.Foundation driver `Meadow.Foundation.Sensors.Camera.LinuxUsb`)
  and the moved `ArduinoVentunoQUsbCamera` sample ran in a root .NET 8 runtime container with
  `--device /dev/video0:/dev/video0:rwm` (no `--privileged`). Photo mode logged
  `Captured 1280x720 MJPG frame (49949 bytes JPEG)` / `Saved capture to
  /output/capture.jpg` with exit code `0`; the retrieved file was a valid
  1280x720 JPEG decoded on the host and visually checked as a real indoor scene
  with a bright window and foreground objects (exposure/camera controls were
  not tuned). Video mode recorded 3 seconds at 1280x720/30 fps and logged
  `Recorded 90 frames at 1280x720 MJPG (30 fps, 3s playback, 10825888 bytes
  AVI)` / `Saved recording to /output/capture.avi` with exit code `0`; the
  retrieved AVI was verified with `ffprobe` as `avi`, `mjpeg`/`MJPG`,
  1280x720, `r_frame_rate=30/1`, `nb_frames=90`, `duration=3.000000`, and
  `ffmpeg -v error -i <file> -f null -` decoded all frames with no errors. A
  1-second/15 fps recording logged 15 frames at 15 fps (1,652,798 bytes AVI),
  exited `0`, and was verified by `ffprobe` as `15/1` with 15 frames and
  `duration=1.000000` plus a clean `ffmpeg` decode. A 1-second recording
  requested at 24 fps negotiated 25 fps through `VIDIOC_S_PARM` (25 frames,
  2,960,134 bytes AVI; `ffprobe` `25/1`, 25 frames, `duration=1.000000`;
  clean `ffmpeg` decode), confirming driver-side frame-rate negotiation.
  Cancellation was live-verified with a temporary harness using the public
  `LinuxUsbVideoCamera` API: a 5-second/30 fps request canceled after 2 seconds
  propagated `OperationCanceledException` and finalized a 5,485,528-byte
  partial AVI (`ffprobe` 1280x720 MJPG, `30/1`, 46 frames,
  `duration=1.533333`; clean `ffmpeg` decode). Post-refactor photo
  regression logged a 1280x720 MJPG frame (`121331 bytes JPEG`) with exit `0`.
  Explicit error paths were live-verified in both modes: a missing device node
  (`/dev/video99`) produced `FileNotFoundException` and exit code `1`, and the
  `/dev/video1` metadata node produced `NotSupportedException` (capabilities
  `0x04A00000`, not a video capture device) and exit code `1`.

The remaining hardware-verification blockers are: SPI electrical/external
protocol checks beyond the verified D11↔D12 loopback and ADC/PWM electrical calibration;
timeout/disconnect and `1008`/`1009` live paths; calibrated DAC voltage
(DMM/scope) rather than ADC readback;
remaining visual details (matrix orientation direction and per-level intensity
linearity, McLed brightness/PWM capability and boot state, and external relay
contact continuity beyond observed switching); physical Linux user-button press/release is verified via
`/dev/input/event0` (`KEY_HOME` value `1` then `0` about 1.33 s later), while
gpiod edge/debounce remains blocked by kernel ownership (the kernel `gpio-keys`
driver owns `gpiochip2` lines `79` and `69`; live gpiod access was verified to
fail explicitly as busy, and the 60 ms debounce is device-tree-configured rather
than separately measured); the complete 40-pin HAT mapping; and
CAN external transceiver/two-node tests (the internal SocketCAN loopback path
passed 17/17 and `can0` was restored to `DOWN`/`STOPPED`); and USB camera
follow-ups (MJPEG/JPEG only with no YUYV conversion, no camera-control/exposure
tuning, Motion JPEG AVI only without audio or transcoding, one clip per run,
and App Lab camera device passthrough not yet verified). Unless explicitly
noted, implemented rows in the support matrix
are mock-tested and not yet live-verified beyond the cited facts and live
evidence above. See
[`VENTUNO_TODO.md`](../../../VENTUNO_TODO.md) for task-level acceptance status.

## Scope and ownership model

Arduino VENTUNO Q pairs a Qualcomm Dragonwing IQ8 MPU running Ubuntu Linux with
an STM32H5F5 MCU running Arduino Core/Zephyr.

- **MCU-owned resources** (UNO headers, ADC, DAC, PWM, SPI, header I2C, Qwiic,
  MCU UART, 4 MCU RGB LEDs, and the 8×13 MCU LED matrix) must be exposed only
  through the Arduino Router/Bridge and a VENTUNO Q MCU companion sketch under
  `meadow/ventunoq/v1`. There is no Linux `gpiod`, `/dev/spidev*`, `/dev/i2c-*`,
  sysfs, local-emulation, or `/dev/tty*` fallback for these resources.
- **Linux MPU-owned resources** (Linux user button, 40-pin HAT GPIO/I2C/SPI/UART,
  CAN-FD via SocketCAN, networking, USB, display/audio/media, NVMe, and other
  OS-managed features) use only verified Linux facilities. No HAT pin/bus
  mapping is currently verified, so HAT APIs fail explicitly rather than guessing.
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
| Kernel | `6.8.0-1093-qcom` (current live board; earlier baseline recorded `6.8.0-1080-qcom`) |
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
via OpenOCD were verified live on 2026-12-28 and again for the V2 sketch on
2026-12-29.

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
  socket mounted rather than weakening permissions. On the live board the root
  container accesses `/var/run/arduino-router.sock`.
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
| `A0` | `PA4` | ADC `adc1` ch18; DAC `dac1` ch1; DAC0 logical pin 14 |
| `A1` | `PA5` | ADC `adc1` ch19; DAC `dac1` ch2; DAC1 logical pin 15 |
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
returned `1005`. The initial relay transfers on Qwiic bus `1` at `0x11` returned
`1005` and the address scan found zero ACK addresses. After physically reseating
the Qwiic cable on 2026-12-30, a 1..127 scan on bus `1` found `0x11` (buses `0`
and `2` had no ACK addresses), firmware register `0x13` read `1`, register
`0x10` writes succeeded, and the full relay + matrix sample cycled relays `1`-`4`
with matching matrix digits `1`-`4`; physical relay switching on/off and digits
on the panel were observed. The `i2c3` pinctrl entries (`i2c3_scl_pa8`,
`i2c3_sda_pc9`) are pull-up open-drain in the generated device tree. External
relay contact continuity/load switching remains open.

#### 5.3 ADC and DAC

- `adc1` channels 18/19 on `PA4`/`PA5` (`A0`/`A1`), `adc3` channels 6–9 on
  `PE12`–`PE15` (`A2`–`A5`); all are 12-bit, gain 1, internal reference, with
  maximum acquisition time.
- `dac1` channels 1/2 are 12-bit on `PA4`/`PA5` (logical pins 14 and 15,
  `A0`/DAC0 and `A1`/DAC1).
- `analog-switch-gpios = <&gpioi 8 GPIO_ACTIVE_HIGH>`.
- VENTUNO Q ADC raw range is expected to be `0..4095`; do not reuse UNO Q's
  14-bit scaling. Live `analog/read` calls on 2026-12-28 returned raw 12-bit
  values in range for `A0`..`A5` (logical pins `14`..`19`).
- Live V2 DAC RPC evidence (2026-12-29): the companion's `dac/write` method
  accepts logical pins `14`/`15` (raw `0..4095`, 12-bit) and returns `true`;
  logical pin `13` returns `1001`, and raw `4096`/`-1` return `1002`. The
  companion temporarily selects 12-bit `analogWriteResolution` for the DAC
  channel and restores 8-bit PWM resolution afterward. Raw DAC writes changed
  shared ADC readback on `A0`/`A1` (`0` -> ~`26`, `4095` -> `4055`, reset `0` ->
  `26`), confirming writes reach the MCU DAC path; however, **calibrated output
  voltage / DMM or oscilloscope tolerance remains unverified**. The .NET wrapper
  uses a nominal 3.3 V reference for `DacRawToVoltage`/`DacVoltageToRaw` until
  measured on hardware. Active analog input and a DAC output on the same
  `A0`/`A1` pin are mutually exclusive through platform conflict tracking.

#### 5.4 MCU UART

- `serials = <&usart3>` at 115200 on `PB10`/`PB11` (`D1`/`D0`).
- `Serial`/Monitor is the router CDC ACM `board_cdc_acm_uart`.
- Unlike UNO Q, `usart3` pins are not shared with `D20`/`D21`.
- V2 added a Bridge-backed `ISerialPort` for `Serial1`/`D0`/`D1` (case-
  insensitive names; non-MCU names delegate to the base `Linux` serial path and
  `/dev/ttySTM0` remains reserved). Framing supports baud `1..4,000,000`, data
  bits `5..8`, parity `None`/`Odd`/`Even`, and stop bits `One`/`Two`; the sketch
  calls `Serial1.begin(baud, config)` and rejects unsupported framing with
  `1002`. Writes/reads are chunked at 64 bytes per RPC; empty writes send one
  call (returning `0`), and RPCs before `uart/configure` or after `uart/close`
  return `1011`.
- Live V2 RPC evidence (2026-12-29): `115200 8N1` configure -> `true`; empty
  write -> `0`; `"abc"` write -> `3`; 65-byte write -> `1002`; `available` ->
  `0`; short read -> empty; read length `65` -> `1002`; `clear`/`close` ->
  `true`; post-close write -> `1011`; `9600 7E2` configure/close -> `true`.
- Live UART loopback evidence (2026-12-30, D0↔D1 jumpered): `Serial1` loopback
  passed 11/11 for `115200 8N1` (34-byte payload), a 100-byte chunked payload,
  and `9600 7E2` (8-byte payload), including `available`/`read` transfer.
  STM32/Zephyr exposes the parity bit in bit 7 for 7-bit frames with parity
  enabled (initial `7E2` returned `0xB7`/`0xC5`/`0xB2` for `0x37`/`0x45`/`0x32`);
  the sketch masks received bytes to the configured data width, and the rerun
  matched.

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
- V2 exposes 12 `McLedPin`s (`McLed1Red`..`McLed4Blue`) backed only by the
  companion method `meadow/ventunoq/v1/mcled/write` (led index `0..3`, channel
  `0=red, 1=green, 2=blue`, boolean on). The sketch maps these to the variant's
  `LED1_R`..`LED4_B` pins and drives them active-low (`LOW` = on, `HIGH` = off);
  the companion returns `1002` for invalid index/channel and `1012` when a pin
  mapping is unavailable. There is no Linux sysfs/gpiod fallback.
- Live V2 RPC evidence (2026-12-29): valid `(0,0,true)` and `(3,2,false)`
  returned `true`; invalid index/channel returned `1002`.
- Live V2 visual evidence (2026-12-30): a slow channel sweep lit one channel at
  a time (2.5 s hold, 1 s gap). All four RGB LEDs visibly cycled red, green, and
  blue individually and all channels ended off, confirming physical
  illumination, per-channel color control, and active-low logical on/off
  behavior. Brightness/PWM capability and boot state remain visually
  unverified.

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
- The 13-byte binary frame and `begin`/`frame`/`clear`/`end` RPCs were verified
  live for the logo and corner/orientation frames (RPC success and clean
  `clear`/`end`).
- V2 adds `matrix/grayscale-bits` (`1..3` bits, requires a begun matrix) and
  `matrix/grayscale-frame` (exact **104 bytes**, one level byte per pixel,
  each `<= (1 << bits) - 1`; requires begun + configured bits). Grayscale bits
  reset to `0` on begin/end and result in `1006` for frame/clear before configure
  or before begin; `1006` also resets wrapper local state. The binary
  `matrix/clear` RPC sends a 13-byte zero frame; the wrapper
  `MatrixGrayscaleClear` sends 104 zero bytes through `matrix/grayscale-frame`.
- Live V2 RPC evidence (2026-12-29): grayscale bits/frame/clear/end, binary
  frame/clear, invalid lengths/levels (`1002`), and pre-begin/post-end `1006`
  paths passed through the companion.
- Live V2 visual evidence (2026-12-30): the binary all-on frame appeared as a
  uniform blue panel, the 3-bit grayscale ramp produced a visible brightness
  gradient, and the panel was unlit after clear/end. Exact orientation direction
  and per-level intensity linearity remain open visual checks.

#### 5.8 MCU CAN controllers

- `fdcan1`/`fdcan2`/`fdcan3` are enabled with `cannectivity` channels 0–2
  (state LED placeholder `red_led_3`), `CONFIG_USBD_GS_USB_MAX_CHANNELS=3`, and
  `CONFIG_CAN_FD_MODE=y`.
- MCU CAN library exposes Classic/FD frames (`CanFDMsg` up to 64 bytes,
  `beginFD`, `writeFD`, `readFD`, filters). Host access is through Linux
  `gs_usb` SocketCAN (see 7). The Linux transport never falls back to MCU GPIO
  bit-banging.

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
- Lines 70/71 are OpenOCD `swdio`/`swclk`; line 47/70/71/78/95 are reported as
  output or unused/active-high.
- Line 79 is `"Home Key"`, input, **active-low**, `[used]` by kernel
  `gpio-keys` (device tree `/gpio-keys/vertical-button`: `linux,code 0x66`,
  gpiochip2 pin 79, active-low flag, 60 ms debounce, wakeup).
- Line 69 is `"Sleep Button"`, input, active-high, `[used]` by kernel
  `gpio-keys` (device tree `/gpio-keys/sleep-button`: `linux,code 0x8e`,
  gpiochip2 pin 69, wakeup).
- `/proc/bus/input/devices` shows the `gpio-keys` keyboard (`event0`). Direct
  `gpioget` on lines 79/69 fails with `Device or resource busy` because the
  kernel driver owns them.
- V2 exposes `Pins.UserButton` (`UserButtonPin`, `gpiochip2` line 79) and
  `UserButtonInputPort` through Linux gpiod only. The port treats line 79 as
  active-low (`State = !rawValue`, so raw low reports logical pressed/`true`),
  lazily requests only that line, and wraps missing/unavailable libgpiod or
  inaccessible/busy lines as `PlatformNotSupportedException`. Interrupt/edge/
  debounce/bi-directional requests are rejected with explicit messages
  referencing `gpio-keys`/`Home Key`.
- Live V2 evidence (2026-12-30): `Pins.UserButton` identity resolved to
  `gpiochip2` offset 79, and `CreateDigitalInputPort(UserButton)` failed with the
  explicit `PlatformNotSupportedException` naming `gpio-keys`/`Home Key` because
  libgpiod reports the kernel-owned line busy. `/dev/input/event0` (`gpio-keys`
  keyboard, key code `0x66`) is readable by the `input` group and is the kernel
  input observation path. A live physical press/release produced
  `EV_KEY code=102 (KEY_HOME) value=1` then `value=0` about 1.33 s later,
  verifying physical press/release. Edge/debounce through `UserButtonInputPort`
  remains blocked by kernel ownership; the 60 ms debounce is
  device-tree-configured and not separately measured. Direct gpiod access is
  verified unavailable while the kernel driver owns the line.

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
conflicts on HAT pins `8`, `10`, `11`, and `36` (per official documentation)
must be enforced once mapped (VENT-106).

The implemented `ArduinoVentunoQ.HatHeader` static API reports
`PinCount = 40`, `MappingVerified == false`, and
`BluetoothUartConflictPins = [8, 10, 11, 36]`. `TryGetPin(1..40)` always returns
`false` (`ArgumentOutOfRangeException` outside `1..40`). `ValidateFunction`
throws `ArgumentOutOfRangeException` for an undefined `HatPinFunction` and
`PlatformNotSupportedException` for any valid pin: a Bluetooth-conflict message
for pins `8`/`10`/`11`/`36` and an unverified-mapping/no-guessed-offsets message
for all others. `IsBluetoothConflictPin` validates the `1..40` range, and pin
lookup accepts `HAT8`, `HAT_8`, `HAT-8`, `HAT 8` style aliases and routes them
through `ValidateFunction(..., HatPinFunction.Gpio)`, which fails explicitly
until the mapping is verified.

### 7. Network, USB, CAN-FD, storage, media

- **Network (probed 2026-12-30 UTC):** Wi-Fi `wlp3s0` (PCI
  `0x17cb:0x1103`, driver `ath11k_pci`) is `type 1`, operstate `up`, carrier
  `1`, and NetworkManager reports connected/associated (`5.18 GHz`,
  `432.4 Mb/s`, link quality `69/70`; SSID/MAC/address omitted). Ethernet
  `end0` is `type 1`, down with no carrier (`0`), and advertises
  `10/100/1000/2500baseT` (2.5 GbE hardware). `nmcli` reports
  `wlp3s0:wifi:connected`, `end0:ethernet:unavailable`, and CAN interfaces are
  `unmanaged` by NetworkManager. Bluetooth `hci0` is Type Primary Bus UART, UP
  RUNNING, HCI/LMP 5.3, Qualcomm. `nmcli`, `bluetoothctl`, `ethtool`,
  `/usr/sbin/ip`, and `tc` are present.
- **CAN-FD:** `can0`, `can1`, `can2` are `gs_usb` SocketCAN netdevs with sysfs
  `type 280` (`AF_CAN`), USB `3-1:1.0`, CAN-FD timing parameters, clock 240 MHz,
  MTU `16`, flags `0x40080`, currently `DOWN`/`STOPPED`; `ip -details link show
  can0` reports `DOWN`/`STOPPED`. `gs_usb` and `can_dev` modules are loaded;
  `socket(AF_CAN)` create/bind succeeds. `/dev/ttyACM0` is the CDC ACM interface
  of the same composite USB device and is aliased `/dev/ttySTM0`. There is no
  `can-utils` package on the board.
- V2 `LinuxSocketCanTransport` discovers interfaces from sysfs
  (`/sys/class/net`, `type == 280`, sorted by ifindex/name) instead of
  hardcoding names, validates up/MTU requirements (`CanFdMtu = 72` for
  `CanBitrate.Can_FD`, `ClassicCanMtu = 16`), enables CAN error reporting, and
  maps native errno failures to `UnauthorizedAccessException`,
  `PlatformNotSupportedException`, or `IOException` with no-fallback messages.
  `ArduinoVentunoQ` implements `ICanController` and `CreateCanBus(CanBitrate,
  int busNumber)` returns a `SocketCanBus` with 11/29-bit data/RTR frames,
  classic payloads `0..8` and CAN-FD payloads up to `64` bytes only when
  `CanBitrate.Can_FD` and FD is enabled, 32 acceptance filters in software, a
  1024-frame receive queue, `BusError` on error frames, and idempotent dispose
  with `ObjectDisposedException` afterward. **Bitrate/data-bitrate/sample-point
  bring-up, transceiver loopback, and two-node traffic remain open**; no
  hardware CAN frames were exchanged.
- **Storage/media:** eMMC (`mmcblk0`) and loop devices are present;
  `/dev/video32` and `/dev/video33` exist (`root:video 0660`) and are Qualcomm
  Iris VPU mem2mem codec nodes (`msm_vidc_v4l2`, `qcom,qcs8300-iris`), not
  camera capture nodes.
- **USB camera (verified 2026-12-30):** an attached USB UVC camera bound to
  `uvcvideo` exposes `/dev/video0` as the video-capture/streaming node and
  `/dev/video1` as the index1 metadata node; the host exposes
  `/dev/v4l/by-id` and `/dev/v4l/by-path` symlinks to `/dev/video0`. The camera
  advertises MJPEG (including 1280x720 and other modes up to 4656x3496) and
  YUY2 (640x480, 320x240). Meadow captures MJPEG frames unchanged as JPEG via
  `LinuxUsbPhotoCamera` and records MJPEG frames into Motion JPEG AVI via
  `LinuxUsbVideoCamera`/`MjpegAviWriter` in the Meadow.Foundation
  `Meadow.Foundation.Sensors.Camera.LinuxUsb` driver (V4L2 P/Invoke, no
  GStreamer/FFmpeg/`v4l2-ctl` or other auxiliary tool, no MCU/Bridge RPC); raw
  YUYV is rejected explicitly. Video mode negotiated 30 fps, 15 fps, and
  25 fps from a 24 fps request with `VIDIOC_S_PARM`, produced valid AVI files
  verified by `ffprobe`/`ffmpeg`, and a canceled recording finalized a decodable
  partial AVI.
  The camera remains an OS-managed MPU/USB resource, not an MCU peripheral or a
  `Device.Capabilities` entry; container access requires an explicit
  `--device` mapping.

### 8. App Lab conventions

- App layout: `app.yaml` (name/icon/description/bricks), `python/main.py`
  (required entry point ending in `App.run()`), optional
  `python/requirements.txt`, optional `sketch/sketch.ino` + `sketch/sketch.yaml`,
  optional `assets/`, optional local bricks under `bricks/<name>/`, and build
  output `.cache/` (do not edit; gitignore it).
- Local bricks: each brick under `bricks/<name>/` has `brick_config.yaml`
  (`id`, `name`, optional description) and optional `brick_compose.yaml` with
  `services:`. `app.yaml` lists a brick by id (or a mapping with
  `version`/`model`/`variables`/`devices`). App Lab renders the app compose from
  the app, brick, and service compose files, sets the main/brick container user
  (`1000:1000`) and standard `group_add`, and resolves relative bind mounts
  (for example `./publish:/app:ro` inside the brick) to the staged app or
  installed release directory.
- **Verified local-brick sidecar flow for .NET/Meadow (2026-12-30):** a local
  brick can run a published Meadow app as a sidecar container while the required
  Python launcher stays idle. The fireworks sample templates
  (`samples/ArduinoVentunoQFireworksMatrix/applab/`) were started with
  `arduino-app-cli app start <app-dir>`: App Lab started both `main` and the
  `fireworks` brick using a board `.NET 8` runtime image, injected `group_add`
  including `127` (`arduino-router`), mounted the brick `publish/` directory
  read-only at `/app` plus `/sys/firmware/devicetree/base` at
  `/run/meadow/device-tree` and the router socket, and the sidecar logged
  `Bridge state: Available`, protocol `meadow/ventunoq/v1`, companion
  available, and the 305-frame fireworks loop.
  `arduino-app-cli app build . --target ventunoq` produced a gzip-tar `.ard`
  release containing the frozen compose files and `publish/` output;
  `arduino-app-cli app install <release>.ard --yes --no-prepare` installed it
  under the CLI releases directory, and starting from the release path ran the
  same Bridge/fireworks path. The app was stopped afterward. Running as
  `1000:1000` logs a non-fatal `/meadow` Cloud-services permission warning; the
  sample disables Meadow cloud and the Bridge/matrix path is unaffected.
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

## Implemented capability and support matrix (V1 + V2)

**Status key:** **mock-tested** means implemented, build-verified with
warnings as errors, and covered by unit/mock-transport tests; **live-verified**
means the operation completed end-to-end on an actual board with sanitized
evidence; **hardware-open** means live behavior or physical/electrical
verification on a VENTUNO Q is still pending or incomplete; **reserved** means
owned by the router/kernel and not exposed; **unsupported** means an explicit
guard/error is implemented rather than a feature; **OS-managed** means present
in Linux but outside Meadow's hardware API. No item below is claimed as
hardware-verified merely because mock tests pass.

### Platform identity, capabilities, and Linux MPU surface

| Surface | Category / owner | State | Notes |
| --- | --- | --- | --- |
| Board detection | Linux MPU/platform | mock-tested; live-verified | `ArduinoVentunoQBoard` requires the exact case-insensitive `arduino,monza` compatible token when `compatible` is present/non-empty; a present compatible string is authoritative and `arduino,imola` is rejected. Only when compatible is absent/empty may model fallback match `Arduino Ventuno Q`, `Ventuno Q`, or `Monaco Monza`. Diagnostics reported `Model: Arduino Ventuno Q` and compatible `arduino,monza qcom,monaco-monza qcom,qcs8300`. |
| Device info / platform selection | Linux MPU/platform | mock-tested; live-verified | `ArduinoVentunoQDeviceInfo` reports `MeadowPlatform.EmbeddedLinux` and model `Arduino Ventuno Q`; `MeadowOS` has a distinct `Meadow.ArduinoVentunoQ` case, leaving UNO Q selection unchanged. Diagnostics logged model, OS `24.04.5 LTS (Noble Numbat)`, `Platform: EmbeddedLinux`, capabilities, and pin count. |
| `Device.Capabilities` | Linux MPU/platform | mock-tested; live-verified | Exact model surface: `AnalogCapabilities(false, null)`, `NetworkCapabilities(hasWifi: true, hasEthernet: true)`, `StorageCapabilities(true)`. `NetworkCapabilities` has only `HasEthernet`/`HasWiFi`; there are no Bluetooth/MCU/CAN/DAC/PWM capability properties. Bluetooth (`hci0`, HCI/LMP 5.3) is documented separately and not advertised through `Device.Capabilities`. `hasEthernet` reflects the verified 2.5 GbE interface hardware even though `end0` currently has no link carrier. Diagnostics reported `Wi-Fi=True, Ethernet=True, Analog=False, Storage=True`. |
| Linux onboard RGB LEDs | Linux MPU (PCA9635 LED class) | mock-tested; live-verified (physical appearance open) | 12 pins `Pins.Led1Red`–`Pins.Led4Blue` mapped to `pca963x:red`, `green`, `blue` and `_1`..`_3`, each `max_brightness=255`. `LedOutputPort.State = true` writes `255`, `false` writes `0`, and writing `false` while a non-`none` kernel trigger is active throws `InvalidOperationException`. Diagnostics logged all 12 channels and toggled true/false with state readback; physical LED appearance is still a visual check. |
| Linux user button | Linux MPU (gpiod) | mock-tested; live busy-path and event0 press/release verified; gpiod edge/debounce blocked | `Pins.UserButton` = `UserButtonPin` on `gpiochip2` line 79 (`Home Key`, active-low per device tree); `UserButtonInputPort` reports logical `State = !raw` (raw low = pressed/`true`), uses lazy libgpiod only on line 79, validates resistor modes, and throws explicit `PlatformNotSupportedException` when libgpiod is missing/inaccessible or the line is busy. Interrupt/edge/debounce/bi-directional modes are explicitly unsupported (`gpio-keys`/`Home Key` messages). Live: identity resolved and `CreateDigitalInputPort(UserButton)` failed with the explicit busy/`gpio-keys` error while the kernel driver owns lines 79/69; `/dev/input/event0` (`gpio-keys`, key code `0x66`) is readable via the `input` group and is the observation path; a physical press/release produced `EV_KEY code=102 (KEY_HOME) value=1` then `value=0` about 1.33 s later. Edge/debounce through the gpiod port remains blocked by kernel ownership; the 60 ms debounce is device-tree-configured and not separately measured. |
| 40-pin HAT header | Linux MPU (reserved/unverified) | unsupported/guarded; mock-tested | `HatHeader` reports 40 pins, `MappingVerified == false`, and Bluetooth UART conflict pins `8`, `10`, `11`, `36`. `TryGetPin` always returns `false` for `1..40` (throws outside); `ValidateFunction` throws explicit `PlatformNotSupportedException` messages for Bluetooth conflicts or unverified mapping with no guessed offsets/bus nodes; HAT-style pin names route through `ValidateFunction` and fail explicitly. Full pin/controller mapping remains open. |
| Linux path guards | Linux MPU/platform | mock-tested; live-verified | General Linux GPIO, interrupts, bi-directional ports, counters, and signal analyzers are rejected; local Linux I2C/SPI overloads are rejected before opening `/dev`; analog/PWM on LED pins are rejected. Direct serial creation for `/dev/ttySTM0` throws `PlatformNotSupportedException`, and serial discovery filters the resolved reserved node. Unsupported modes on the user button/McLed/HAT pins throw explicit errors. Diagnostics reported all unsupported-path checks as PASS, including the reserved `/dev/ttySTM0` rejection. |
| Internal Linux buses | Reserved | reserved | `/dev/i2c-12`, `/dev/i2c-13`, `/dev/i2c-14` are `root:root 0600`; there is no host `/dev/spidev*`; they are not exposed as Arduino headers or Qwiic. |
| Wire vs SPI controller mapping | MCU Bridge + verified mapping | verified + mock-tested | `Wire` = `i2c4` (D20 SCL/D21 SDA), `Wire1` = `i2c3` Qwiic, `Wire2` = `i2c2`; header `SPI` = `spi2` bus 0 (D10–D13). `SPI1`/`spi3` is not exposed. Live `i2c/configure` accepted buses 0-2 and rejected bus 3 (`1007`); live `spi/configure` accepted bus 0 and rejected bus 1 (`1007`). |
| SocketCAN transport | Linux MPU (SocketCAN) | mock-tested; internal SocketCAN loopback live-verified (17/17); external transceiver/two-node open | `ArduinoVentunoQ : ICanController` implements `CreateCanBus(CanBitrate, int busNumber)` over `LinuxSocketCanTransport`/`LinuxSocketCanSocket`. Discovery scans sysfs `type == 280`, sorts by ifindex/name, requires up/MTU (`CanFdMtu = 72`, `ClassicCanMtu = 16`), enables error reporting, and maps errno to explicit exceptions. `SocketCanBus` (from sibling `Meadow.Contracts` interfaces) supports standard/extended data/RTR frames, classic `0..8` bytes, CAN-FD up to `64` bytes when `Can_FD`/FD-enabled, 32 software acceptance filters, 1024-frame receive queue, `BusError` events with swallowed handler exceptions, idempotent dispose, and post-dispose `ObjectDisposedException`. No MCU GPIO bit-bang fallback. Live internal loopback with `can0` at classic 500 kbps/sample 0.875 and FD data 2 Mbps/dsample 0.75 (`fd on loopback on`) passed 17/17 checks (bus mapping, classic standard/extended/RTR echo, CAN-FD 64-byte echo, classic frame on FD bus, filter accept/reject, `BitRate` classic/FD toggle, dispose lifecycle); `can0` was restored to `DOWN`/`STOPPED`, loopback/FD off, MTU 16. External transceiver/two-node traffic remains open. |
| USB camera capture and video | Linux MPU/USB (V4L2/`uvcvideo`); sibling Meadow.Foundation package `Meadow.Foundation.Sensors.Camera.LinuxUsb` | mock-tested; live-verified (MJPEG/JPEG only; camera controls open) | Shared `UsbV4l2JpegStream` handles V4L2 streaming `open`/`ioctl`/`mmap`/`poll`/`munmap`/`close` P/Invoke with no auxiliary GStreamer/FFmpeg/`v4l2-ctl` tool, no MCU/Bridge RPC, and no `Device.Capabilities` change: `LinuxUsbPhotoCamera : IPhotoCamera` reuses sibling `Meadow.Contracts` `IPhotoCamera` unchanged for still JPEG, while `LinuxUsbVideoCamera` and `MjpegAviWriter` record Motion JPEG AVI (rational `dwRate`/`dwScale`, `VIDIOC_S_PARM` frame-rate negotiation with requested-rate fallback for `EINVAL`/`ENOTTY`, `00dc` frames, `idx1` index, partial-AVI finalization on cancellation/errors, 4 GB RIFF guard) and return `LinuxUsbVideoRecording`. Both enumerate formats, require capture+streaming and `MJPG`/`JPEG` (explicit `NotSupportedException` for YUYV-only or non-capture nodes), validate SOI/EOI and trim trailing padding. Explicit missing-device (`FileNotFoundException`), permission (`UnauthorizedAccessException`), busy/timeout/ioctl (`IOException`/`TimeoutException`), malformed-JPEG (`InvalidDataException`), and argument/AVI errors. 58 unit tests total (21 photo, 37 video). Live 2026-12-30: `/dev/video0` captured 1280x720 MJPG -> 49,949-byte JPEG (and post-refactor 121,331-byte JPEG) with valid 1280x720 decoding/visual check; 3 s/30 fps video -> 90 frames, 10,825,888-byte AVI (`ffprobe` `30/1`, `duration=3.000000`, clean `ffmpeg` decode); 1 s/15 fps -> 15 frames, 1,652,798-byte AVI (`ffprobe` `15/1`, `duration=1.000000`, clean decode); a 24 fps request negotiated 25 fps (25 frames, 2,960,134-byte AVI; `ffprobe` `25/1`, `duration=1.000000`, clean decode); a 5 s/30 fps request canceled after 2 s via a temporary public-API harness finalized a decodable 5,485,528-byte partial AVI (46 frames, 1.533333 s); `/dev/video99` missing-node and `/dev/video1` metadata-node errors verified in photo and video modes. The requested-rate fallback for drivers rejecting `VIDIOC_S_PARM` is implemented but not live-exercised. Container access requires explicit `--device /dev/video0:/dev/video0:rwm` (no `--privileged`). |
| OS-managed networking/Bluetooth/storage/media | OS-managed | documented; live topology probed | Wi-Fi `wlp3s0` connected/associated (`ath11k_pci`), Ethernet `end0` 2.5 GbE hardware with no carrier, Bluetooth `hci0` HCI/LMP 5.3 (Qualcomm) on UART, eMMC/storage, Iris VPU video nodes (`/dev/video32`/`33`), USB/HDMI/MIPI/audio/NVMe/services remain OS-managed and are not exposed as Meadow API features (USB UVC camera photo/video are the separate `LinuxUsbPhotoCamera`/`LinuxUsbVideoCamera` MPU paths in the sibling `Meadow.Foundation.Sensors.Camera.LinuxUsb` package above; `/dev/video1` is camera metadata). SSID/MAC/address omitted. |

### Bridge availability and pinout

| Surface | State | Notes |
| --- | --- | --- |
| Bridge status/probe | mock-tested; live-verified | `ArduinoVentunoQBridgeStatus` reports `NotInitialized`, `Unavailable`, or `Available`, socket path, protocol version, and unavailable reason. `TryInitializeBridge()` probes `meadow/ventunoq/v1/info` with a 2 s timeout, publishes an atomic snapshot, and never falls back for expected failures. Live diagnostics, LED matrix, relay sample, and harness runs reported `Bridge state: Available`, socket `/var/run/arduino-router.sock`, protocol `meadow/ventunoq/v1`, and companion available. |
| Pin exposure | mock-tested; live-verified | Twelve Linux LED pins are always available. When Bridge is unavailable, `Pins.AllPins` remains LED-only (12); when available it contains 40 pins (`12` LED + `22` digital `D0`–`D21` + `6` analog `A0`–`A5` aliases of logical pins `14`–`19`). The pinout also exposes the Linux `UserButton` pin and 12 `McLedPin` channels; `GetPin` resolves LED/header/`HAT*` names and throws `KeyNotFoundException` with available pins/Bridge reason when unresolved. Diagnostics reported 40 pins and PASS for `GetPin` D13/A0/D3/D10 metadata and Bridge pin guard checks; the unavailable-Bridge exposure path is mock-tested. |
| Companion wrapper | mock-tested; all 16 V1 methods exercised live; V2 methods live-probed; I2C/relay transfer live-verified | `BridgeCompanion` exposes `ArduinoVentunoQCompanion` with protocol `meadow/ventunoq/v1`, local validation, chunked SPI/I2C/UART transfers, DAC conversions, McLed/matrix grayscale validation, and bridge exception propagation. Live V1/V2 probes exercised `info`, `digital/configure|write|read`, `analog/read`, `pwm/write`, `spi/configure|transfer`, `i2c/configure`, `matrix/*`, `dac/write`, `uart/*`, `mcled/write`, and `matrix/grayscale-*` plus validation/error paths; after reseating the Qwiic cable, `i2c/read|write|exchange` to relay `0x11` succeeded, firmware version `1` was read, and the relay sample cycled relays `1`-`4`. |

### MCU Bridge-backed surface (`meadow/ventunoq/v1`)

| Surface | State | Notes |
| --- | --- | --- |
| Digital I/O `D0`–`D21` | mock-tested; live-verified | Output is push-pull only; input supports disabled/pull-up/pull-down resistor modes; interrupts, bi-directional ports, counters, and signal analyzers are rejected. Live checks: D13 output HIGH/LOW with readback, D2 pull-up/pull-down reads, invalid pin `1001`, invalid mode `1002`. |
| ADC `A0`–`A5` | mock-tested; raw reads live-verified; electrical calibration open | Logical pins `14`–`19`, 12-bit resolution, raw `0..4095`; live `analog/read` returned raw in-range values for all six channels. DAC output reserves `A0`/`A1` against active analog input and vice versa. Electrical voltage accuracy/reference remains open. |
| DAC `DAC0`/`DAC1` on `A0`/`A1` | mock-tested; RPC/readback live-verified; calibrated voltage open | `ArduinoVentunoQ : IAnalogOutputController` implements `CreateAnalogOutputPort` returning `BridgeAnalogOutputPort` for logical pins `14` (`A0`/DAC0) and `15` (`A1`/DAC1) only; other pins are rejected (local error names `A0/DAC0`/`A1/DAC1`). `GenerateOutput(uint)` validates raw `0..4095`; `GenerateOutput(Voltage, referenceVoltage = 3.3)` validates finite positive reference and voltage range before RPC. Sibling `Meadow.Contracts` `IAnalogOutputController`/`IAnalogOutputPort`/`AnalogPortBase` are reused without editing. One `dac/write` RPC; no Linux IIO/GPIO fallback. Live: pins 14/15 true, pin 13 `1001`, raw 4096/-1 `1002`, ADC readback tracked the sweep (~`26` at 0, `4055` at 4095). Calibrated voltage/DMM tolerance open. |
| UART `Serial1` on `D0`/`D1` | mock-tested; RPC and loopback live-verified | `CreateSerialPort` recognizes `Serial1`/`D0`/`D1` case-insensitively and returns `BridgeUartSerialPort` (`ISerialPort`), never a Linux serial node. Non-MCU names delegate to base `Linux.CreateSerialPort`; `/dev/ttySTM0` stays reserved. Framing: baud `1..4,000,000`, data bits `5..8`, parity `None`/`Odd`/`Even`, stop bits `One`/`Two`; `readBufferSize > 0`. Companion RPCs `uart/configure|write|read|available|clear|close`; writes/reads chunked at 64 bytes, empty write sends one call, read length `0` requires empty result, short/empty reads stop, oversized/negative results raise `BridgeProtocolException`/validation errors, `available` rejects negative counts, `clear`/`close` require `true`. `DataReceived` polls only while open with a subscriber; `BufferOverrun` drops oldest and raises event (handler exceptions swallowed). Mutually exclusive with `D0`/`D1` GPIO use and concurrent UART sessions (`PlatformNotSupportedException`/`InvalidOperationException`, explicit no-`/dev/tty*`-fallback messages). Live framing/write/read/available/clear/close and `1011`/`1002` errors verified; D0↔D1 loopback passed 11/11 for `115200 8N1` (34 bytes), 100-byte chunked, and `9600 7E2` (8 bytes); received bytes are masked to the configured data width because STM32/Zephyr can expose the 7-bit parity bit in bit 7. |
| PWM `D3`/`D5`/`D6`/`D9`/`D11` | mock-tested; RPC live-verified; electrical output open | Verified overlay header set at fixed 500 Hz, 8-bit duty `0..255`. `D10` is rejected explicitly until the official pin-table/overlay (`PC6`/`PG2` LED-pin) discrepancy is reconciled; non-PWM pins are rejected before RPC. Live `D3` duty `128`/`255`/`0` accepted; `D4`/`D10` rejected with `1003`. Oscilloscope-level frequency/duty checks remain open. |
| SPI | mock-tested; RPC path and D11↔D12 loopback live-verified; electrical/external checks open | Bus `0` only (`SPI`/`spi2`; D10 SS, D11 MOSI, D12 MISO, D13 SCK), modes `0..3`, positive speed, 64-byte chunking; `SPI1` is not exposed. Live: unconfigured transfer `1004`, bus `1` configure `1007`, bus `0` configure, empty/4-byte/65-byte chunked transfers, raw 65-byte transfer rejected `1002`; with D11↔D12 jumpered, bus `0` at 1 MHz passed 2/2 loopback checks (4-byte transfer `rx=A55A0180`, and an 80-byte chunked transfer matched). Electrical signal-integrity/external-device verification remains open. |
| I2C | mock-tested; configure/validation and device transfer/relay live-verified | Buses `0` (`Wire`/header), `1` (`Wire1`/Qwiic), `2` (`Wire2`); 7-bit addresses, Standard/Fast/FastPlus validation, 64-byte chunked write/read/exchange. Live: bus 3 configure `1007`, unconfigured bus 0 write `1005`, bus 1 configure at 100 kHz; initial relay `0x11` calls returned `1005` with zero ACK addresses, but after reseating the Qwiic cable the bus 1 scan found `0x11`, firmware `1` was read, relay register writes succeeded, and the full relay + matrix sample cycled relays `1`-`4` with observed relay switching and matrix digits `1`-`4` (buses 0/2 scan had no ACK addresses). |
| MCU RGB LEDs | mock-tested; RPC live-probed; visual sweep live-verified (brightness/boot state open) | 12 channels `Pins.McLed1Red`..`Pins.McLed4Blue` (`McLedPin` with `LedIndex`, `Channel`, `ActiveLow => true`, `Color` Red/Green/Blue) backed only by `mcled/write` (index `0..3`, channel `0..2`). `McLedOutputPort` maps logical `State = true` to active-low ON (pin low) and `false` to OFF; construction sends initial state; each setter sends one synchronous RPC. Unsupported PWM/brightness APIs throw explicit platform errors; no sysfs/gpiod fallback. Live `(0,0,true)`/`(3,2,false)` true and invalid index/channel `1002`; slow visual sweep observed all four RGB LEDs cycle red/green/blue one channel at a time then all off, confirming illumination, color grouping, and active-low on/off. Brightness/PWM capability and boot state remain open. |
| LED matrix 8×13 | mock-tested; RPC path live-verified; visual sweep live-verified (orientation direction/intensity linearity open) | Binary 13-byte row-major LSB-first frame (`i = row * 13 + col`), direct `matrixWrite`, begun-state validation in sketch and wrapper for begin/frame/clear/end. V2 grayscale: `matrix/grayscale-bits` (`1..3`) and `matrix/grayscale-frame` (exact 104 pixel bytes, each `<= (1 << bits) - 1`); wrapper `MatrixGrayscaleClear` sends 104 zero bytes through `matrix/grayscale-frame`; grayscale config/state resets on begin/end/`1006`; unsupported bit depths/levels/lengths return explicit errors. Live RPC success for binary and grayscale frames/clears/end and error paths; live visual sweep showed uniform blue all-on, a visible brightness gradient on the 3-bit ramp, and an unlit panel after clear/end. Exact orientation direction and per-level intensity linearity remain open. |
| Companion error behavior | mock-tested; live router/app error paths verified; timeout/disconnect live open | Router missing-method code `2`, timeout, disconnect, protocol mismatch, and application errors `1001`–`1012` propagate as bridge exceptions; no local gpiod/spidev/I2C/serial fallback. Live observed: invalid pin `1001`, invalid mode/address/oversized raw transfer `1002`, non-PWM `1003`, unconfigured SPI `1004`, I2C errors `1005`, matrix state `1006`, unsupported bus `1007`, DAC/UART/McLed error codes `1010`–`1012` paths (DAC hardware-enabled in this core; UART `1011` observed for unconfigured/closed, McLed invalid `1002`), RPClite malformed call `0xFD` (253), and 300-byte request rejected by router code `6` (`message size exceeds the limit`) with `info` succeeding afterward. Live timeout/disconnect, `1008`, and `1009` paths remain open. |
| Reserved router serial | verified + mock-tested | `/dev/ttySTM0` (udev symlink to `/dev/ttyACM0`) is owned by `arduino-router`; it is excluded from generic serial discovery and rejected on direct open. Diagnostics reported the reserved `ttySTM0` rejection as PASS. |

### Companion, samples, and deployment

- **Companion sketch:** [`companion/ArduinoVentunoQMeadowBridge/`](companion/ArduinoVentunoQMeadowBridge/README.md)
  contains `ArduinoVentunoQMeadowBridge.ino`, `MeadowBridgeSupport.h`,
  `sketch.yaml` (FQBN `arduino:zephyr:ventunoq`, core 1.1.0, RPClite 0.4.0), and
  protocol/error documentation. It registers **26 methods** under
  `meadow/ventunoq/v1` (16 V1 + 10 V2). On-device compile with
  `--profile default`, flash with `flash_sketch.cfg`, live V1 methods and error
  paths, the V2 DAC/UART/McLed/matrix-grayscale probe, the McLed/matrix visual
  sweep, internal SocketCAN loopback, and I2C relay transfer/cycling were
  verified on hardware on 2026-12-28/29/30. After reseating the Qwiic cable,
  relay `0x11` on bus `1` responded with firmware version `1`, and the relay
  sample cycled relays `1`-`4`.
- **Companion wrapper:** `Meadow.Linux/Bridge/ArduinoVentunoQCompanion.cs` with
  V1 and V2 method constants, conversions (`DacRawToVoltage`/`DacVoltageToRaw`),
  sync/async APIs, and local validation. Existing `MatrixBegin`/`End`/`Frame`/
  `Clear` state handling resets grayscale bits on begin/end/state reset.
- **V2 companion source files:** `BridgeAnalogOutputPort`, `BridgeUartSerialPort`,
  `HatHeader`, `McLedOutputPort`/`McLedPin`, `UserButton`, `Conflicts`,
  `SocketCan`, `SocketCanTransport`, and `ArduinoVentunoQ.cs` wiring (analog
  output/CAN controllers, pin resolution, conflict tracking, UART routing,
  user button, McLed rejections, `CreateCanBus`).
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
  a live visual sweep observed uniform blue all-on, a visible grayscale-ramp
  gradient, and an unlit panel after clear/end. Exact orientation direction and
  per-level intensity linearity remain open checks.
- **Fireworks matrix sample:** [`samples/ArduinoVentunoQFireworksMatrix/`](samples/ArduinoVentunoQFireworksMatrix/README.md),
  its `deploy-ventunoq-fireworks-matrix.ps1` script, and its `applab/`
  local-brick template. It builds a deterministic 305-frame
  finale (8 x 13, 3-bit grayscale, 104-byte frames, levels 0-7) and loops until
  `Ctrl+C`/`SIGTERM`, clearing/ending the matrix in `finally`; the frame delay
  is configured with `MEADOW_FIREWORKS_FRAME_DELAY_MS` (default 50 ms). Live
  2026-12-30: direct container deployment connected to `meadow/ventunoq/v1`
  (Bridge Available, companion available), completed loop 1 and continued into
  loop 2 until stopped, and the user confirmed the visible fireworks result
  looks good. The `applab/` local-brick template was also started, built into a
  Ventuno Q release archive, installed under the CLI releases directory, and
  started from the release path with the same Bridge/fireworks logs before
  being stopped.
- **USB camera sample:** [`Sensors.Camera.LinuxUsb/Samples/ArduinoVentunoQUsbCamera/`](../../../../Meadow.Foundation/Source/Meadow.Foundation.Peripherals/Sensors.Camera.LinuxUsb/Samples/ArduinoVentunoQUsbCamera/README.md)
  (with `deploy-ventunoq-usb-camera.ps1`) in the sibling Meadow.Foundation driver package. It reads `MEADOW_CAMERA_MODE`
  (`photo`/`video`, default `photo`),
  `MEADOW_CAMERA_DEVICE`/`MEADOW_CAMERA_OUTPUT`/`MEADOW_CAMERA_WIDTH`/`MEADOW_CAMERA_HEIGHT`
  (defaults `/dev/video0`, `/tmp/ventunoq-camera.jpg` or
  `/tmp/ventunoq-camera.avi`, `1280`, `720`), plus video
  `MEADOW_CAMERA_FPS`/`MEADOW_CAMERA_DURATION_SECONDS` (defaults `30`, `3`).
  Photo mode captures a still JPEG through `LinuxUsbPhotoCamera`; video mode
  records a Motion JPEG AVI through `LinuxUsbVideoCamera`; either exits `1` with
  an explicit error on failure. The deploy script requires `-Device`,
  `-RemoteRoot`, and `-ContainerImage`, accepts optional `-Mode`,
  `-CameraDevice`, `-Width`, `-Height`, `-DurationSeconds`,
  `-FramesPerSecond`, `-LocalOutputFile`, `-ContainerDotnet`, `-User`,
  `-IdentityFile`, `-Dotnet`, and `-CleanRemote`, validates single-quote-safe
  parameters, and mounts the camera node with
  `--device <node>:<node>:rwm` plus the device-tree/router/app/output mounts
  (no `--privileged`, no host .NET/`ip`/ARM64 library mounts). Live 2026-12-30:
  captured valid 1280x720 MJPEG-derived JPEGs (49,949 and 121,331 bytes),
  recorded and validated a 3 s/30 fps 90-frame 10,825,888-byte AVI and a 1 s/15
  fps 15-frame 1,652,798-byte AVI (`ffprobe`/`ffmpeg`), negotiated 25 fps from
  a 24 fps request (25 frames, 2,960,134-byte AVI, `ffprobe` `25/1`,
  `duration=1.000000`, clean decode), finalized a decodable 5,485,528-byte
  partial AVI (46 frames, 1.533333 s) when a 2 s cancellation interrupted a
  5 s/30 fps request via the public API, and verified explicit missing-device
  and metadata-node error paths in both modes.
- **Relay + matrix sample:** [`samples/ArduinoVentunoQRelayMatrix/`](samples/ArduinoVentunoQRelayMatrix/README.md)
  and its `howto/` guide; deploy script `deploy-ventunoq-relay-matrix.ps1`.
  Preserves Qwiic bus `1`, `0x11` relay address, hold-5 s parity, local
  `Meadow.* 1.0.0.0` + `4-ChannelSpdtRelay.dll 2.5.0.0` pairing, firmware
  logging, and cleanup. After reseating the Qwiic cable on 2026-12-30, the relay
  sample ran to completion: firmware version `1` was read from `0x11` on bus `1`,
  relays `1`-`4` switched on/off in order with matching matrix frames, the panel
  showed digits `1`-`4`, and cleanup turned all relays off and cleared/ended the
  matrix. An earlier 2026-12-28 run had failed at `0x11` with `1005` before the
  cable reseat; physical relay switching and matrix digits are now observed,
  while external relay contact continuity/load switching remains open.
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
  `--privileged` flag or host `.NET`/`ip`/ARM64 library mounts are used. The
  USB camera deploy script follows the same parameter/safety pattern, adds the
  output-directory mount, `-Mode photo|video` (default `photo`),
  `-DurationSeconds` (`1..3600`, default `3`), `-FramesPerSecond` (`1..240`,
  default `30`), and an explicit
  `--device <camera-node>:<camera-node>:rwm` mapping (default `/dev/video0`,
  configurable with `-CameraDevice`), with a `DurationSeconds + 60`s video run
  timeout and no sketch-deployment step. It verifies the local JPEG SOI marker
  for photo output and the RIFF/AVI header for video output. Sketch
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
  lack .NET, and stock App Lab `.NET` availability remains unresolved. Two
  verified deployment paths use a board container image providing the .NET 8
  runtime: the direct container scripts (`-ContainerImage`/`-ContainerDotnet`)
  and the App Lab local-brick sidecar template (`applab/` in the fireworks
  sample, with the brick image set in `brick_compose.yaml`). A runtime-only
  .NET 8 container image was verified live with the LED matrix sample in the
  root container and with the fireworks sample both directly and as an App Lab
  local brick sidecar (started from an app directory and from an installed
  release archive).

## V2 implementation details

### DAC (`BridgeAnalogOutputPort`)

- `ArduinoVentunoQ` implements sibling `Meadow.Contracts`
  `IAnalogOutputController`; `CreateAnalogOutputPort(IPin)` accepts only
  Bridge `A0` (logical pin 14, DAC0) and `A1` (logical pin 15, DAC1). All other
  pins throw; `UserButtonPin`/`McLedPin` are rejected with explicit messages.
  DAC pins are reserved against duplicate DAC ports and active analog input
  ports; analog input creation rejects DAC-reserved pins.
- `BridgeAnalogOutputPort` derives from `AnalogPortBase` and exposes
  `GenerateOutput(uint)` (raw `0..4095`) and
  `GenerateOutput(Voltage voltage, double referenceVoltage = 3.3)`. Conversion
  uses 12-bit full scale and validates raw range, voltage range, and finite
  positive reference locally before sending one synchronous `dac/write` RPC.
  Disposal releases the pin reservation and never touches Linux IIO/GPIO.
- Companion constants: `DacResolutionBits = 12`, `DacMaxRawValue = 4095`,
  `DacNominalReferenceVoltage = 3.3`, `Dac0LogicalPin = 14`,
  `Dac1LogicalPin = 15`, `DacErrorCode = 1010`; wrapper helpers
  `DacRawToVoltage`/`DacVoltageToRaw` validate finite/positive reference and
  round `AwayFromZero`. RPC failures propagate as `BridgeException` subtypes.

### UART (`BridgeUartSerialPort`)

- MCU UART port names `Serial1`, `D0`, and `D1` (case-insensitive) route to
  `BridgeUartSerialPort`; other names delegate to the base `Linux` serial path
  and `/dev/ttySTM0` is rejected as reserved. D0/D1 are logical pins `0`/`1`.
- The port uses only the router RPC socket (never `/dev/tty*` or
  `LinuxSerialPort`): `Open` sends `uart/configure`; writes are chunked at 64
  bytes with returned-count verification (empty payload sends one call and
  expects `0`); reads use non-blocking `uart/available` and `uart/read`, with
  `Read(..., count == 0)` returning `0` without an RPC. Positive `ReadTimeout`
  throws `TimeoutException`, zero timeout returns `0` on empty, and default
  `-1 ms` polls every 10 ms.
- Validated framing: baud `1..4,000,000`, data bits `5..8`, defined parity
  (`None`/`Odd`/`Even`), stop bits `One`/`Two`; `readBufferSize > 0`. Property
  setters allow an unchanged value while open and throw
  `IOException($"You cannot change {propertyName} on an Open port")` for changed
  values. Overlong companion fetch data triggers `BufferOverrun` (drops oldest;
  handler exceptions swallowed). `DataReceived` is optional and only runs a
  polling task while open with a subscriber.
- One MCU UART session at a time; concurrent sessions throw
  `InvalidOperationException`, and using D0/D1 as GPIO while UART is open or
  opening UART while D0/D1 GPIO is active throws `PlatformNotSupportedException`
  with explicit no-`/dev/tty*`-fallback text requested before any fallback.

### 40-pin HAT (`HatHeader`)

- `HatHeader` is a static nested class with `PinCount = 40`,
  `MappingVerified => false`, and `BluetoothUartConflictPins = {8, 10, 11, 36}`
  (read-only). `TryGetPin(1..40)` always returns `false` and throws
  `ArgumentOutOfRangeException` outside `1..40`.
- `ValidateFunction(pinNumber, function)` validates `1..40` and defined enum
  values (`ArgumentOutOfRangeException` otherwise), then throws
  `PlatformNotSupportedException`: for conflict pins, a message naming the
  Bluetooth UART conflict and unverified mapping; for all other pins, a message
  stating the complete HAT pin-to-gpiochip/device-node mapping is unverified and
  no guessed gpiod offsets or Linux bus nodes are exposed.
- Pin lookup recognizes `HAT8`, `HAT_8`, `HAT-36`, `HAT 8` (case-insensitive
  `HAT` prefix) and routes `HAT*` names through
  `ValidateFunction(..., HatPinFunction.Gpio)`, so HAT aliases fail explicitly
  rather than resolving guessed Linux pins.

### MCU RGB LEDs (`McLedPin`/`McLedOutputPort`)

- `Pins.McLed1Red`..`Pins.McLed4Blue` are `McLedPin` instances with `LedIndex`
  (`0..3`), `Channel` (`0..2`), `ActiveLow => true`, and `Color`
  (`Red`/`Green`/`Blue`). Linux LED pins remain separate.
- `CreateDigitalOutputPort` routes `McLedPin` to `McLedOutputPort`;
  construction sends the initial state; `State = true` drives the active-low MCU
  pin low (illuminate) and `false` drives it high (off) via synchronous
  `mcled/write`. Each setter is one RPC round trip. `CreateDigitalInputPort`,
  input-only/analog/PWM or other unsupported uses on McLed pins are rejected with
  explicit messages. Unsupported PWM/brightness APIs guarded with explicit
  platform errors; never falls back to Linux sysfs/gpiod.
- Live visual evidence (2026-12-30): a slow channel sweep (one channel at a time,
  2.5 s hold) showed all four RGB LEDs cycle red, green, and blue individually
  and all channels end off. Brightness/PWM capability and boot state remain
  unverified.

### SocketCAN (`SocketCanBus`/`LinuxSocketCanTransport`)

- Internal injectable seams: `ISocketCanTransport.OpenSocket(int busNumber,
  CanBitrate bitrate)` and `ISocketCanSocket` (`InterfaceName`, `SupportsFd`,
  `IsFdEnabled`, `SetFdEnabled`, `WriteFrame`, `TryReadFrame`,
  `ClearReceiveBuffers`), with production `LinuxSocketCanTransport`/
  `LinuxSocketCanSocket` and `ArduinoVentunoQ.SocketCanBus`.
- `LinuxSocketCanTransport` defaults sysfs to `/sys/class/net`, discovers CAN
  interfaces with `type == 280` (`AF_CAN`) rather than hardcoded names, rejects
  down/not-up interfaces and missing/malformed flags, requires MTU >= `72` for
  `CanBitrate.Can_FD` (classic `16`), sorts discovered interfaces by
  ifindex/name, enables CAN error reporting, and maps native errno to
  `UnauthorizedAccessException`/`PlatformNotSupportedException`/`IOException`
  with no-fallback messages.
- `SocketCanBus` exposes `BusNumber`, `InterfaceName`, `IsDisposed`, `BitRate`
  (setter validates FD and reconfigures), `IsFrameAvailable`, `ReadFrame`,
  frame write, acceptance filters, error events, and lifecycle. Standard/extended
  data/RTR frames are supported; classic payloads are `0..8` bytes and CAN-FD
  payloads up to `64` only when `CanBitrate.Can_FD` and FD-enabled. Max `32`
  acceptance filters (software acceptance filtering), `1024`-frame receive queue;
  error frames raise `BusError`; callback handler exceptions are swallowed;
  dispose is idempotent and post-dispose operations throw
  `ObjectDisposedException`. `CreateCanBus` wraps unexpected errors as
  `PlatformNotSupportedException` except `PlatformNotSupportedException`/
  `UnauthorizedAccessException`.

### Linux user button (`UserButtonPin`/`UserButtonInputPort`)

- `UserButtonPin : GpiodPin` identifies `gpiochip2` line 79 (`Home Key`,
  active-low). `CreateDigitalInputPort` accepts the verified pin/resistor modes
  and rejects mismatched chip/offset; `CreateDigitalOutputPort` rejects the
  input-only pin; interrupt/edge/debounce/bi-directional modes throw explicit
  `PlatformNotSupportedException` referencing `gpio-keys`/`Home Key` and
  poll-based input guidance.
- `UserButtonInputPort` lazily requests the line through injected or lazily
  created libgpiod without initializing general Linux `_gpiod` fields; a
  missing libgpiod or null factory is wrapped as `PlatformNotSupportedException`.
  `State` returns `!_line.GetValue()` (raw low = logical pressed/`true`,
  raw high = released/`false`); resistor modes normalize defined `ResistorMode`
  values and map to `GpiodLineBias.Disabled`/`PullUp`/`PullDown`. Disposal
  releases the line. The kernel `gpio-keys` driver currently owns line 79 (and
  line 69 Sleep Button), so live gpiod requests return busy with the explicit
  `PlatformNotSupportedException` naming `gpio-keys`/`Home Key` (verified live
  2026-12-30). `/dev/input/event0` (`gpio-keys`, key code `0x66`) is readable by
  the `input` group and is the kernel input observation path. A live physical
  press/release produced `EV_KEY code=102 (KEY_HOME) value=1` then `value=0`
  about 1.33 s later; gpiod edge/debounce remains blocked by kernel ownership
  and the 60 ms debounce is device-tree-configured rather than separately
  measured.

### V2 capability validation and OS-managed documentation

- `Device.Capabilities` contains exactly `Analog`, `Network`, and `Storage`
  properties; `NetworkCapabilities` contains only `HasEthernet` and `HasWiFi`.
  Unit test reflection asserts no Bluetooth/Mcu/Can/Dac/Pwm capability property
  exists. `NetworkCapabilities(hasWifi: true, hasEthernet: true)` matches the
  verified Wi-Fi and 2.5 GbE hardware present in the OS topology; Ethernet link
  carrier is currently down and is documented separately. Bluetooth 5.3
  (`hci0`) is documented separately and not advertised in `Device.Capabilities`.
- OS-managed features (Wi-Fi/Ethernet networking, Bluetooth, USB host/device,
  HDMI/MIPI DSI, camera/media, audio, NVMe/storage, Linux services/permissions,
  App Lab container conventions) are documented as OS-managed and outside the
  Meadow hardware API; no unsupported Meadow APIs are advertised. USB UVC
  camera still capture and Motion JPEG AVI video recording are additionally
  implemented as explicit MPU V4L2 paths (`LinuxUsbPhotoCamera`,
  `LinuxUsbVideoCamera`) in the sibling Meadow.Foundation package
  `Meadow.Foundation.Sensors.Camera.LinuxUsb`, with the moved sample, without
  changing `Device.Capabilities` or adding MCU/Bridge RPCs.

## USB camera capture and video recording (Linux MPU V4L2)

The camera driver and sample live in the sibling Meadow.Foundation repository
under `Source/Meadow.Foundation.Peripherals/Sensors.Camera.LinuxUsb/` as package
`Meadow.Foundation.Sensors.Camera.LinuxUsb` (assembly `LinuxUsb`); the
`Meadow.Contracts` `IPhotoCamera` contract is unchanged. The camera remains an
MPU/USB-owned V4L2 path and adds no MCU/Bridge RPCs or `Device.Capabilities`
entries.

- `UsbV4l2JpegStream` provides the shared V4L2 streaming session used by both
  `LinuxUsbPhotoCamera` and `LinuxUsbVideoCamera`; it opens the configured
  device path (default `/dev/video0`) with `O_RDWR | O_NONBLOCK | O_CLOEXEC`,
  issues `VIDIOC_QUERYCAP`, `VIDIOC_ENUM_FMT`, `VIDIOC_S_FMT` (and
  `VIDIOC_S_PARM` for video), `VIDIOC_REQBUFS`, `VIDIOC_QUERYBUF`,
  `VIDIOC_QBUF`, `VIDIOC_STREAMON`, `poll`, `VIDIOC_DQBUF`, requeues buffers,
  and cleans up with `VIDIOC_STREAMOFF`/`munmap`/`close` through libc P/Invoke.
  No Linux GStreamer, FFmpeg, OpenCV, `v4l2-ctl`, or auxiliary capture tool is
  invoked.
- `LinuxUsbPhotoCamera : IPhotoCamera` implements the sibling
  `Meadow.Contracts` contract (`Task<byte[]> CapturePhoto()`) with no contract
  edits. It returns one native JPEG payload, exposes negotiated
  width/height/format and byte count, and retains the existing public API.
- `LinuxUsbVideoCamera` records a requested duration into a Motion JPEG AVI
  file via `MjpegAviWriter` and returns a `LinuxUsbVideoRecording` result
  (`OutputPath`, `Width`, `Height`, `PixelFormat`, `FrameCount`,
  `FramesPerSecond`, `Duration`, `Bytes`). It requests the frame rate with
  `VIDIOC_S_PARM`; if the driver returns `EINVAL`/`ENOTTY`, it falls back to
  the requested rate as container metadata. The writer emits a RIFF AVI with
  `vids`/`MJPG` stream headers, a 24-bit `BITMAPINFOHEADER`, rational
  `dwRate`/`dwScale`, `00dc` frame chunks (even-byte padded), and an `idx1`
  keyframe index. It uses the negotiated rational frame rate and computes the
  target/playback frame count from the requested duration. Cancellation or
  capture errors finalize the partial AVI before propagating; recordings over
  the 4 GB RIFF limit fail explicitly.
- Both paths require a capture+streaming V4L2 device and an MJPEG (`MJPG`) or
  JPEG format (explicit `NotSupportedException` for YUYV-only or non-capture
  nodes). MJPEG frames are validated for SOI (`FF D8`) and the first EOI
  (`FF D9`), and trailing driver padding after EOI is trimmed. Raw YUYV frames
  are not converted and are rejected with explicit errors instead.
- Explicit failure paths: missing device (`FileNotFoundException` with
  container `--device` guidance), permission/operation-not-permitted
  (`UnauthorizedAccessException` with `video` group guidance), busy
  (`IOException`), non-capture metadata node / non-streaming device / no
  MJPEG-JPEG format / non-MJPEG negotiated format (`NotSupportedException`),
  ioctl/mmap/poll/dequeue failures (`IOException` with errno), 10-second frame
  timeout (`TimeoutException`), malformed JPEG payload
  (`InvalidDataException`), and video argument/AVI errors. The 58 unit tests
  (21 photo and 37 video/AVI tests) live in the Foundation
  `LinuxUsb.Unit.Tests` project and cover the pure logic and writer layout.
- The camera is MPU/USB-owned: no MCU companion RPCs or Bridge changes are
  involved, and `Device.Capabilities` is unchanged. In containers the V4L2
  node must be granted explicitly (`--device /dev/video0:/dev/video0:rwm`),
  using a root container or equivalent video-group/device-cgroup access; no
  `--privileged` flag is used.
- Camera device facts: the capture node is `/dev/video0`; `/dev/video1` is the
  UVC metadata node; `/dev/video32`/`/dev/video33` are Qualcomm Iris VPU
  mem2mem codec nodes, not cameras. Host `/dev/v4l/by-id`/`by-path` symlinks
  point at `/dev/video0`; inside containers those symlinks are visible only if
  mounted, so `MEADOW_CAMERA_DEVICE` accepts an explicit device path.
- Live evidence (2026-12-30): 3 s/30 fps recording at 1280x720 produced 90
  frames (10,825,888-byte AVI; `ffprobe` `mjpeg`/`MJPG`, `30/1`,
  `duration=3.000000`; `ffmpeg` decoded all frames with no errors), 1 s/15 fps
  produced 15 frames (1,652,798-byte AVI; `ffprobe` `15/1`,
  `duration=1.000000`; clean decode), and a 1 s recording requested at 24 fps
  negotiated 25 fps (25 frames, 2,960,134-byte AVI; `ffprobe` `25/1`,
  `duration=1.000000`; clean decode), confirming `VIDIOC_S_PARM` negotiation.
  A 5 s/30 fps request canceled after 2 s through a temporary public-API
  harness propagated `OperationCanceledException` and finalized a
  5,485,528-byte partial AVI (1280x720 MJPG, 46 frames, `duration=1.533333`;
  clean decode). Photo mode produced valid 1280x720 JPEGs (49,949 bytes and
  post-refactor 121,331 bytes) with visual checks; explicit `/dev/video99`
  missing-node and `/dev/video1` metadata-node errors were verified in both
  modes.
- Limits/open checks: only MJPEG/JPEG capture is implemented (no YUYV
  conversion/encoding or PNG/BMP output); video is Motion JPEG AVI only with no
  audio, transcoding, or other containers, and one clip per run; the
  requested-rate fallback for drivers that reject `VIDIOC_S_PARM` with
  `EINVAL`/`ENOTTY` is implemented but was not live-exercised because this
  camera's driver accepts `VIDIOC_S_PARM`; camera control ioctls
  (exposure/brightness/gain/white-balance/focus) are not implemented, so
  captures use camera/driver defaults; device-path resolution is explicit
  rather than by-id auto-discovery; App Lab camera device passthrough is not
  yet verified (the stock App Lab Python image lacks .NET, and the verified
  direct container used `--device /dev/video0:/dev/video0:rwm`).

## Voltage-domain caveat

Voltage levels and electrical reuse of the 40-pin HAT, JMISC, JSPI, JOMEGA,
UNO, and Qwiic headers have not been electrically verified on VENTUNO Q. Do not
assume UNO Q's 1.8 V JMISC / 3.3 V Arduino header split or connect 3.3 V/5 V
signals directly to MPU SoC GPIO until the VENTUNO Q voltage domains are
confirmed against official documentation or measurement. DAC output uses a
nominal 3.3 V reference only for conversion; calibrated DAC voltage remains
unverified. CAN-FD interfaces were restored to `DOWN`/`STOPPED` after an
internal SocketCAN loopback pass (17/17); external bus/transceiver electrical
behavior remains unverified.

## Open VENT-001/V2 implementation blockers

1. Verify external relay contact continuity/load switching. The Qwiic relay
   I2C path is now live-verified after physically reseating the cable: bus `1`
   address `0x11` responds, firmware `1` is read, relays `1`-`4` switch with
   matching matrix frames, and panel digits `1`-`4` were observed.
2. Resolve the effective `remoteocd`/OpenOCD flash address and duplicate
   `boards.txt` entries (the direct `flash_sketch.cfg` flow at `0x8100000` is
   live-verified and was used for MCU reset/recovery).
3. Complete live verification still open for SPI electrical/external checks beyond the verified D11↔D12 loopback,
   ADC/PWM electrical calibration, and timeout/disconnect/`1008`/`1009` error
   paths.
4. Resolve the VENTUNO Q PWM header pin set and `D10`/`PC6`/`PG2` LED-pin
   conflicts.
5. Verify Linux user-button edge/debounce behavior beyond the physically
   verified press/release through the readable `/dev/input/event0` (`gpio-keys`)
   path; the kernel `gpio-keys` driver owns `gpiochip2` line 79 (`Home Key`,
   active-low, `linux,code 0x66`, 60 ms debounce, wakeup) and line 69 (`Sleep
   Button`, `linux,code 0x8e`). Live gpiod access was verified to fail explicitly
   as busy (`gpioget` also reports busy); a physical press/release produced
   `EV_KEY code=102 (KEY_HOME) value=1` then `value=0` about 1.33 s later; the
   implementation treats line 79 as active-low per device tree, and the 60 ms
   debounce is device-tree-configured and not separately measured.
6. Discover the complete 40-pin HAT pin/controller map and Bluetooth UART
   conflict mapping; keep `HatHeader` APIs explicit unsupported/conflict errors
   until verified.
7. Verify DAC calibrated voltage/DMM tolerance on `A0`/`A1` (ADC readback
   tracking is verified; calibrated voltage is not). UART physical
   transmit/receive/loopback framing is now live-verified (115200 8N1,
   100-byte chunked, and 9600 7E2).
8. Verify remaining visual details: McLed brightness/PWM capability and boot
   state (illumination/color grouping/active-low on/off were observed in the
   slow sweep); LED matrix orientation direction and per-level intensity
   linearity (uniform all-on, gradient, and clear/off were observed); external
   relay contact continuity/load switching remains unverified beyond the
   observed relay switching and matrix digits `1`-`4`.
9. Verify CAN-FD external bus behavior: internal SocketCAN loopback passed
   17/17 with classic 500 kbps/sample 0.875 and FD data 2 Mbps/dsample 0.75,
   then `can0` was restored to `DOWN`/`STOPPED`; transceiver/two-node traffic
   and external CAN frames remain open.
10. USB camera follow-ups: evaluate YUYV -> RGB/JPEG conversion if raw formats
    are required; camera control/exposure tuning; audio/transcoded or other
    video containers; multi-clip/streaming workflows; by-id auto-resolution;
    and App Lab camera device passthrough. MJPEG/JPEG photo capture and Motion
    JPEG AVI video recording are live-verified (including explicit
    missing-device and metadata-node errors); captures use default camera
    exposure.

## Related planning and reference files

- [`VENTUNO_TODO.md`](../../../VENTUNO_TODO.md) — VENTUNO Q implementation plan,
  discovery checklist, feature matrix, acceptance criteria, and recorded V1/V2
  build/mock-test/hardware evidence.
- [`README.md`](README.md) — Linux platform summary and links.
- [`companion/ArduinoVentunoQMeadowBridge/README.md`](companion/ArduinoVentunoQMeadowBridge/README.md)
  — VENTUNO Q companion protocol, V1/V2 methods, error codes
  `1001`–`1012`, wiring/loopback notes, and dependency versions.
- [`samples/ArduinoVentunoQLedMatrix/README.md`](samples/ArduinoVentunoQLedMatrix/README.md),
  [`samples/ArduinoVentunoQRelayMatrix/README.md`](samples/ArduinoVentunoQRelayMatrix/README.md),
  [`samples/ArduinoVentunoQFireworksMatrix/README.md`](samples/ArduinoVentunoQFireworksMatrix/README.md)
  - VENTUNO Q sample and deployment documentation (including `howto/` guides
  and the fireworks `applab/` local-brick template).
- [`Sensors.Camera.LinuxUsb/Samples/ArduinoVentunoQUsbCamera/README.md`](../../../../Meadow.Foundation/Source/Meadow.Foundation.Peripherals/Sensors.Camera.LinuxUsb/Samples/ArduinoVentunoQUsbCamera/README.md)
  - moved USB camera photo/video sample/deploy documentation in the sibling
  Meadow.Foundation driver package.
- `Meadow.Foundation/Source/Meadow.Foundation.Peripherals/Sensors.Camera.LinuxUsb/Driver/LinuxUsbPhotoCamera.cs`,
  `LinuxUsbVideoCamera.cs`, `UsbV4l2JpegStream.cs`, and `MjpegAviWriter.cs`
  plus `Tests/LinuxUsb.Unit.Tests/LinuxUsbPhotoCameraTests.cs` and
  `LinuxUsbVideoCameraTests.cs` - MPU V4L2 USB camera photo/video
  implementations and unit tests (sibling Meadow.Foundation repository).
- [`samples/ArduinoVentunoQDiagnostics/`](samples/ArduinoVentunoQDiagnostics/)
  — VENTUNO Q diagnostics app.
- `tests/Meadow.Linux.Unit.Tests/ArduinoVentunoQ*.cs` — VENTUNO Q board,
  platform-selection, capability, pinout, Bridge, companion, port/bus, and
  hardening tests; V2 suites `ArduinoVentunoQV2CompanionTests.cs` (21),
  `ArduinoVentunoQV2DacAndLedTests.cs` (13), `ArduinoVentunoQV2UartTests.cs`
  (14), `ArduinoVentunoQV2UserButtonTests.cs` (8),
  `ArduinoVentunoQV2HatHeaderTests.cs` (12), and
  `ArduinoVentunoQV2SocketCanTests.cs` (16), with
  `ArduinoVentunoQV2TestFakes.cs` (full Linux unit suite: 466 passed / 0 failed /
  0 skipped; `Meadow.Linux` build with `-warnaserror` 0 warnings / 0 errors);
  the 58 camera tests (`LinuxUsbPhotoCameraTests.cs` 21 and
  `LinuxUsbVideoCameraTests.cs` 37) moved with the driver to
  `Meadow.Foundation/Source/Meadow.Foundation.Peripherals/Sensors.Camera.LinuxUsb/Tests/LinuxUsb.Unit.Tests/`.
- [`arduino-uno-q.md`](arduino-uno-q.md) — UNO Q platform/capability
  documentation used as a structural template only; its protocol and pin facts
  do not apply to VENTUNO Q.
- [`companion/ArduinoUnoQMeadowBridge/README.md`](companion/ArduinoUnoQMeadowBridge/README.md)
  — UNO Q companion protocol pattern; not VENTUNO Q protocol truth.
