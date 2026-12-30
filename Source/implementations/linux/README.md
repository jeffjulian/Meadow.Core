# Wilderness Labs Meadow.Linux

## Repo Status

[![Build](https://github.com/WildernessLabs/Meadow.Linux/actions/workflows/build.yml/badge.svg)](https://github.com/WildernessLabs/Meadow.Linux/actions/workflows/build.yml)
[![NuGet Package Creation](https://github.com/WildernessLabs/Meadow.Linux/actions/workflows/package.yml/badge.svg)](https://github.com/WildernessLabs/Meadow.Linux/actions/workflows/package.yml)

## Summary

Wilderness Labs Meadow.Linux is a .NET Framework for running IoT applications on Linux devices. A Meadow.Linux application provides developers the ease of quickly creating applications for popular platforms that can use any of the peripheral drivers available in the [Meadow.Foundation](https://github.com/WildernessLabs/Meadow.Foundation) library.

## Supported Platforms and Distributions

Linux Embedded Hardware is a broad space and we've made efforts to test support on a broad number of devices.  because Meadow is modular and interface-based, adding new platform support is generally simple, requiring only a few days to port and test with hardware.

The table below shows the platforms we have done at least some work on and to what degree we have tested subsystems.

| Platform | OS Tested | GPIO | I2C | SPI | ADC | UART | PWM |
| --- | --- | --- | --- | --- | --- | --- |
| Raspberry Pi 3b+ | Rasberry Pi OS xxx 64-bit Lite | X | X | X | - | U | O |
| Raspberry Pi 4 | Rasberry Pi OS xxx 64-bit Lite | X | X | X | - | U | O |
| Raspberry Pi 5 | Rasberry Pi OS xxx 64-bit Lite | X | X | X | - | X | O |
| Raspberry Pi Zero 2 W | Rasberry Pi OS Lite 64 (kernel 6.6.20+rpt-rpi-v8, Debian Bookworm 1:6.6.20-1+rpt1)  | X | X | X | - | X | O |
| BeagleBone Black | Debian Bullseye (kernel 5.10.168-ti-r72) | X | X | X | X | O | X |
| NVIDIA Jetson Xavier Nano | Ubuntu 18.04 | X | O | O | - | O | O |
| NVIDIA Jetson Xavier AGX | Ubuntu 18.04 | X | X | U | - | O | O |
| krtkl Snickerdoodle Black | Ubuntu 20.04 | X | O | O | - | O | O |
| AMD64 Ubuntu 20.04 under WSL2  | Ubuntu 20.04 | - | - | - | - | U | - |
| Arduino Uno Q | Debian GNU/Linux 13 (trixie) | B | B | B | B | - | B |
| Arduino VENTUNO Q | Ubuntu 24.04.5 LTS (Noble) | B | B | B | B | B | B |

X: Implemented and tested
U: Implemented but untested
O: Not implemented/Not Tested
B: Available through an Arduino Bridge / MCU companion sketch (`meadow/unoq/v1` for UNO Q, `meadow/ventunoq/v1` for VENTUNO Q); MCU-owned, requires `arduino-router` socket access and the companion sketch
-: Not supported by hardware (or reserved on UNO Q/VENTUNO Q)

### Arduino Uno Q (Linux MPU + Bridge-backed MCU companion)

The `ArduinoUnoQ` platform always exposes the Linux MPU-owned onboard resources:

- Six onboard LED channels through `/sys/class/leds/unoq:*` (`Pins.UserRed1`, `Pins.UserGreen1`, `Pins.UserBlue1`, `Pins.PanicRed2`, `Pins.WlanGreen2`, `Pins.BtBlue2`).
- Wi-Fi networking and the Linux OS itself.
- Accurate Linux-path capabilities: Wi-Fi `true`, Ethernet `false`, analog `false`, storage `true` (`Device.Capabilities` describes the Linux MPU path, not the MCU headers).

MCU-owned resources (`D0`–`D21`, `A0`–`A5`, header GPIO, 14-bit ADC, fixed-500 Hz PWM, header SPI bus 0, I2C buses 0–2, and the 8 × 13 LED matrix) are exposed **only** through the Arduino Bridge / MCU companion sketch (`meadow/unoq/v1`) over `/var/run/arduino-router.sock`. `Initialize` / `TryInitializeBridge` verifies the companion's `meadow/unoq/v1/info` method before exposing header pins. When available, `Pins.AllPins` contains 34 pins (six LEDs plus `D0`–`D21` and `A0`–`A5` aliasing `D14`–`D19`), and Bridge-backed digital input/output, analog input, PWM, SPI, I2C, and matrix wrapper operations are available. All Bridge operations are synchronous RPC round trips with explicit `BridgeException` error propagation; there is no silent fallback to Linux gpiod, spidev, or internal I2C buses.

`ArduinoUnoQ.BridgeStatus` reports Bridge availability (`State`, initialized/available flags, socket path, protocol version, unavailable reason) and `BridgeCompanion` exposes the verified companion wrapper. If the router socket or companion sketch is unavailable, the pinout remains LED-only, `GetPin("D13")` throws `KeyNotFoundException` with the Bridge reason, and Bridge-dependent APIs throw a clear `PlatformNotSupportedException`. When Bridge support is available, unsupported operations on Bridge pins (interrupts, bi-directional ports, counters, signal analyzers) remain rejected, and `/dev/ttyHS1` is still reserved for `arduino-router`.

Linux-internal buses are reserved and are not opened by default: `/dev/ttyHS1` (owned by `arduino-router`), `/dev/spidev0.0` (`root:root 0600`, internal bus), and `/dev/i2c-0`, `/dev/i2c-1`, `/dev/i2c-2` (`root:i2c 0660`, internal buses). Generic serial APIs reject any name resolving to `/dev/ttyHS1`, and serial port discovery filters it out. Kernel-owned `gpiochip1` LED lines are never requested directly.

Board detection accepts the exact `arduino,imola` compatible token, or falls back to a model containing `Arduino Uno Q` or `Arduino UnoQ` (the NUL-terminated value reported by UNO Q firmware) only when compatible is absent or empty. `ArduinoUnoQ.LedOutputPort.State = false` throws `InvalidOperationException` while an active kernel trigger other than `none` is selected, because writing brightness `0` would silently detach it.

See [Arduino Uno Q](arduino-uno-q.md) for the Bridge protocol, port semantics, companion deployment, LED permissions, trigger behavior, reserved devices, and voltage-domain caveats. The companion sketch and its deployment/RPC documentation are in [`companion/ArduinoUnoQMeadowBridge/`](companion/ArduinoUnoQMeadowBridge/README.md); the LED matrix logo sample is in [`samples/ArduinoUnoQLedMatrix/`](samples/ArduinoUnoQLedMatrix/README.md); and the Qwiic relay + LED matrix sample is in [`samples/ArduinoUnoQRelayMatrix/`](samples/ArduinoUnoQRelayMatrix/README.md). Each sample folder includes a self-contained `howto/` guide. The sample READMEs record the on-device verification results, including human visual confirmation on verified hardware of matrix orientation/brightness/clear behavior, logo display, relay clicks, all-off cleanup, and digit display/clear.

### Arduino VENTUNO Q (Linux MPU + Bridge-backed MCU companion)

The `ArduinoVentunoQ` platform (V1 parity + V2 majority coverage, `VENT-101`..`VENT-109`) is implemented and covered by mock-transport/unit tests and warnings-as-errors builds. As of 2026-12-29, `Meadow.Linux` builds with `-warnaserror` (0 warnings / 0 errors) and the Linux unit suite reports **466 passed / 0 failed / 0 skipped**; the V2 companion sketch (26 methods total) compiled with `arduino-cli compile --profile default` and flashed through OpenOCD `flash_sketch.cfg`. Live hardware evidence: LED matrix sample full deployment (companion `--profile default` compile, OpenOCD `flash_sketch.cfg` flash, Bridge probe, matrix `begin`/`frame`/`clear`/`end` RPCs for logo and corner frames with exit 0); diagnostics sample completed (`Diagnostics complete.`, 40 pins, Bridge Available, 12 LED toggles/readbacks, all unsupported/Bridge guard checks PASS); a V1 parity harness exercised all 16 V1 companion methods plus router/application error paths; V2 live RPC probes verified DAC pin/raw validation and ADC readback tracking (`A0`/`A1`), UART framing/write/read/available/clear/close and `1011`/`1002` errors, with D0↔D1 loopback on `Serial1` passing 11/11 for 115200 8N1 (34 bytes), 100-byte chunked, and 9600 7E2 (8 bytes) after masking the STM32/Zephyr parity bit in bit 7 for 7-bit frames, SPI bus 0 at 1 MHz with D11↔D12 loopback passing 2/2 (4-byte `rx=A55A0180`, 80-byte chunked matched), McLed valid/invalid indices, and matrix grayscale/binary frame/clear/end plus state errors; a 2026-12-30 visual sweep observed all four McLed RGB LEDs cycle red/green/blue one channel at a time then all off, and the matrix showed uniform blue all-on, a visible grayscale gradient, and clear/off; internal SocketCAN loopback on `can0` passed 17/17 and `can0` was restored DOWN/STOPPED; after physically reseating the Qwiic cable, the relay at `0x11` on I2C bus `1` responded (firmware version `1`), the full relay + matrix sample cycled relays `1`-`4` with observed relay switching and matrix digits `1`-`4`, and cleanup turned all relays off and cleared/ended the matrix; and MCU flash/reset recovery was verified. Remaining hardware-verification items are documented in [`arduino-ventuno-q.md`](arduino-ventuno-q.md) and [`VENTUNO_TODO.md`](../../../VENTUNO_TODO.md): external relay contact continuity/load switching, SPI electrical/external checks beyond the verified D11↔D12 loopback, ADC/PWM electrical calibration, calibrated DAC voltage (ADC readback is verified, DMM tolerance is not), timeout/disconnect/`1008`/`1009` live paths, App Lab/IDE-managed deployment, Linux user-button gpiod edge/debounce timing beyond the verified `/dev/input/event0` press/release (`KEY_HOME` value `1` then `0` about 1.33 s later; live gpiod access verified explicitly busy because kernel `gpio-keys` owns `gpiochip2` lines 79/69), complete 40-pin HAT mapping, CAN external transceiver/two-node traffic (internal loopback passed 17/17; `can0` restored DOWN/STOPPED), and remaining matrix orientation/intensity and McLed brightness/boot visual details plus external relay contact continuity.

The platform always exposes the Linux MPU-owned onboard resources:

- Twelve Linux RGB LED channels through `/sys/class/leds/pca963x:*` (`Pins.Led1Red` through `Pins.Led4Blue`; classes `pca963x:red`, `green`, `blue` with `_1`..`_3` groups, `max_brightness=255`). Boolean `true` writes `255`, `false` writes `0`, and `State = false` throws `InvalidOperationException` while an active kernel trigger other than `none` is selected.
- Linux user button `Pins.UserButton` (`UserButtonPin`, `gpiochip2` line 79, device-tree `Home Key`, active-low, 60 ms debounce, wakeup) as a Linux gpiod digital input (`UserButtonInputPort`, logical `State = !raw`, lazy libgpiod access, explicit errors when unavailable/busy; interrupts/edge/debounce/bi-directional modes rejected). The kernel `gpio-keys` driver currently owns lines 79 (`Home Key`) and 69 (`Sleep Button`); live `CreateDigitalInputPort(UserButton)` was verified to throw the explicit busy/`gpio-keys` `PlatformNotSupportedException`, while `/dev/input/event0` (`gpio-keys`, key code `0x66`) is readable via the `input` group; a physical press/release was captured as `EV_KEY code=102 (KEY_HOME) value=1` then `value=0` about 1.33 s later. Edge/debounce through the gpiod port remains blocked by kernel ownership, and the 60 ms debounce is device-tree-configured rather than separately measured.
- `HatHeader` for the 40-pin HAT header: `PinCount = 40`, `MappingVerified = false`, Bluetooth UART conflict pins `8`/`10`/`11`/`36`; all pin/function lookups fail explicitly with `PlatformNotSupportedException` (no guessed offsets/bus nodes) until the mapping is verified.
- Wi-Fi and Ethernet capability flags (`hasWifi: true`, `hasEthernet: true`), storage `true`, analog `false`, and `MeadowPlatform.EmbeddedLinux`; `Device.Information.Model` is `Arduino Ventuno Q`. `Device.Capabilities` contains only `Analog`, `Network`, and `Storage`; `NetworkCapabilities` has only `HasEthernet`/`HasWiFi` (Bluetooth 5.3 `hci0` is documented separately and not advertised). `hasEthernet` reflects the verified 2.5 GbE interface hardware even though `end0` currently has no carrier.
- Linux SocketCAN controller (`ArduinoVentunoQ : ICanController`): `CreateCanBus(CanBitrate, int busNumber)` discovers CAN interfaces from sysfs (`type == 280`), validates up/MTU (`CanFdMtu = 72`, `ClassicCanMtu = 16`), and returns a `SocketCanBus` supporting standard/extended data/RTR frames, classic `0..8` bytes and CAN-FD up to `64` bytes when `Can_FD`/FD-enabled, 32 software acceptance filters, a 1024-frame receive queue, `BusError` events, idempotent dispose, and post-dispose `ObjectDisposedException`. Internal SocketCAN loopback on `can0` (classic 500 kbps/sample 0.875, FD data 2 Mbps/dsample 0.75, `fd on loopback on`) passed 17/17 checks and `can0` was restored to DOWN/STOPPED with loopback/FD off and MTU 16; external transceiver/two-node traffic remains hardware-open. No MCU GPIO bit-bang fallback exists.

MCU-owned resources (`D0`–`D21`, `A0`–`A5`, digital GPIO, 12-bit ADC and DAC on `A0`/`A1`, MCU `Serial1` UART on `D0`/`D1`, 4 active-low MCU RGB LEDs (`McLed1Red`..`McLed4Blue`), fixed-500 Hz PWM on the verified overlay set `D3`/`D5`/`D6`/`D9`/`D11`, header SPI bus 0, I2C buses 0–2 including Qwiic on bus 1, and the 8×13 LED matrix with 13-byte binary and 104-byte grayscale frames) are exposed **only** through the Arduino Bridge / MCU companion sketch (`meadow/ventunoq/v1`, 26 methods: 16 V1 + 10 V2) over `/var/run/arduino-router.sock`. `Initialize` / `TryInitializeBridge` verifies the companion's `meadow/ventunoq/v1/info` method before exposing header pins. When available, `Pins.AllPins` contains 40 pins (12 LED pins plus `D0`–`D21` and `A0`–`A5` aliasing `D14`–`D19`); the pinout also exposes `UserButton` and the 12 `McLedPin`s, and `GetPin` supports `HAT*` aliases routed to `HatHeader` validation. All Bridge operations are synchronous MessagePack-RPC round trips with explicit `BridgeException` propagation; there is no silent fallback to Linux gpiod, spidev, internal I2C buses, `/dev/tty*`, or sysfs. DAC and analog input reservations are mutually exclusive on `A0`/`A1`; MCU UART sessions are mutually exclusive with `D0`/`D1` GPIO and other UART sessions; McLed/UserButton/analog-output conflict guards are explicit.

`ArduinoVentunoQ.BridgeStatus` reports Bridge availability (`State`, initialized/available flags, socket path, protocol version, unavailable reason) and `BridgeCompanion` exposes the companion wrapper. If the router socket or companion sketch is unavailable, the pinout remains LED-only, `GetPin("D13")` throws `KeyNotFoundException` with the Bridge reason, and Bridge-dependent APIs throw a clear `PlatformNotSupportedException`. When Bridge support is available, unsupported operations on Bridge pins (interrupts, bi-directional ports, counters, signal analyzers) remain rejected. Board detection accepts the exact `arduino,monza` compatible token, rejects `arduino,imola`, and only falls back to a model containing `Arduino Ventuno Q`, `Ventuno Q`, or `Monaco Monza` when compatible is absent or empty. The device-tree root defaults to `/proc/device-tree` and can be overridden with `MEADOW_DEVICETREE_PATH`; inside containers the deploy scripts mount the host `/sys/firmware/devicetree/base` at `/run/meadow/device-tree` because Docker masks `/sys/firmware`.

`/dev/ttySTM0` (symlink to `/dev/ttyACM0`) is reserved for `arduino-router` and is filtered from serial discovery and rejected on direct open; MCU UART `Serial1`/`D0`/`D1` names route to the Bridge-backed `BridgeUartSerialPort`, while other serial names use the Linux serial path. Linux-internal `/dev/i2c-12`, `/dev/i2c-13`, `/dev/i2c-14` (`root:root 0600`) and the absence of host `/dev/spidev*` are not exposed as Arduino headers or Qwiic. OS-managed features (Wi-Fi `wlp3s0` connected/associated via `ath11k_pci`, Ethernet `end0` 2.5 GbE with no carrier, Bluetooth `hci0` HCI/LMP 5.3 on UART, USB/HDMI/MIPI/camera/audio/NVMe/storage/services) are documented in [`arduino-ventuno-q.md`](arduino-ventuno-q.md) and are outside Meadow's hardware API. Host and stock App Lab `.NET` availability is unresolved, so the sample deploy scripts require `-ContainerImage` (an image providing the .NET 8 runtime) and run `docker run --rm --user 0:0` with the router socket and device-tree mounts, optionally using `-ContainerDotnet` as the entrypoint; this path was live-verified with a runtime-only .NET 8 container image for the LED matrix sample and was also used for diagnostics, the relay sample, and the live harness. See the [VENTUNO Q companion README](companion/ArduinoVentunoQMeadowBridge/README.md), the [`ArduinoVentunoQLedMatrix`](samples/ArduinoVentunoQLedMatrix/README.md) and [`ArduinoVentunoQRelayMatrix`](samples/ArduinoVentunoQRelayMatrix/README.md) sample guides, and the diagnostics app in [`samples/ArduinoVentunoQDiagnostics/`](samples/ArduinoVentunoQDiagnostics/).

## Platform-Specific Instructions and Details

### [Arduino Uno Q](arduino-uno-q.md)

### [Arduino VENTUNO Q](arduino-ventuno-q.md)

### [BeagleBone Black](beaglebone.md)
### [Raspberry Pi](raspberrypi.md)

## License

Apache 2.0

See [LICENSE File](/LICENSE)

