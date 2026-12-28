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

X: Implemented and tested
U: Implemented but untested
O: Not implemented/Not Tested
B: Available through the Arduino Bridge / MCU companion sketch (`meadow/unoq/v1`); MCU-owned, requires `arduino-router` socket access and the companion sketch
-: Not supported by hardware (or reserved on UNO Q)

### Arduino Uno Q (Linux MPU + Bridge-backed MCU companion)

The `ArduinoUnoQ` platform always exposes the Linux MPU-owned onboard resources:

- Six onboard LED channels through `/sys/class/leds/unoq:*` (`Pins.UserRed1`, `Pins.UserGreen1`, `Pins.UserBlue1`, `Pins.PanicRed2`, `Pins.WlanGreen2`, `Pins.BtBlue2`).
- Wi-Fi networking and the Linux OS itself.
- Accurate Linux-path capabilities: Wi-Fi `true`, Ethernet `false`, analog `false`, storage `true` (`Device.Capabilities` describes the Linux MPU path, not the MCU headers).

MCU-owned resources (`D0`–`D21`, `A0`–`A5`, header GPIO, 14-bit ADC, fixed-500 Hz PWM, header SPI bus 0, I2C buses 0–2, and the 8 × 13 LED matrix) are exposed **only** through the Arduino Bridge / MCU companion sketch (`meadow/unoq/v1`) over `/var/run/arduino-router.sock`. `Initialize` / `TryInitializeBridge` verifies the companion's `meadow/unoq/v1/info` method before exposing header pins. When available, `Pins.AllPins` contains 34 pins (six LEDs plus `D0`–`D21` and `A0`–`A5` aliasing `D14`–`D19`), and Bridge-backed digital input/output, analog input, PWM, SPI, I2C, and matrix wrapper operations are available. All Bridge operations are synchronous RPC round trips with explicit `BridgeException` error propagation; there is no silent fallback to Linux gpiod, spidev, or internal I2C buses.

`ArduinoUnoQ.BridgeStatus` reports Bridge availability (`State`, initialized/available flags, socket path, protocol version, unavailable reason) and `BridgeCompanion` exposes the verified companion wrapper. If the router socket or companion sketch is unavailable, the pinout remains LED-only, `GetPin("D13")` throws `KeyNotFoundException` with the Bridge reason, and Bridge-dependent APIs throw a clear `PlatformNotSupportedException`. When Bridge support is available, unsupported operations on Bridge pins (interrupts, bi-directional ports, counters, signal analyzers) remain rejected, and `/dev/ttyHS1` is still reserved for `arduino-router`.

Linux-internal buses are reserved and are not opened by default: `/dev/ttyHS1` (owned by `arduino-router`), `/dev/spidev0.0` (`root:root 0600`, internal bus), and `/dev/i2c-0`, `/dev/i2c-1`, `/dev/i2c-2` (`root:i2c 0660`, internal buses). Generic serial APIs reject any name resolving to `/dev/ttyHS1`, and serial port discovery filters it out. Kernel-owned `gpiochip1` LED lines are never requested directly.

Board detection accepts the exact `arduino,imola` compatible token, or falls back to a model containing `Arduino Uno Q` or `Arduino UnoQ` (the NUL-terminated value reported by UNO Q firmware) only when compatible is absent or empty. `ArduinoUnoQ.LedOutputPort.State = false` throws `InvalidOperationException` while an active kernel trigger other than `none` is selected, because writing brightness `0` would silently detach it.

See [Arduino Uno Q](arduino-uno-q.md) for the Bridge protocol, port semantics, companion deployment, LED permissions, trigger behavior, reserved devices, and voltage-domain caveats. The companion sketch and its deployment/RPC documentation are in [`companion/ArduinoUnoQMeadowBridge/`](companion/ArduinoUnoQMeadowBridge/README.md); the LED matrix logo sample is in [`samples/ArduinoUnoQLedMatrix/`](samples/ArduinoUnoQLedMatrix/README.md); and the Qwiic relay + LED matrix sample is in [`samples/ArduinoUnoQRelayMatrix/`](samples/ArduinoUnoQRelayMatrix/README.md). Each sample folder includes a self-contained `howto/` guide. The sample READMEs record the on-device verification results and the remaining limitation that physical matrix orientation/brightness/clear appearance (and physical relay actuation) require visual confirmation.

## Platform-Specific Instructions and Details

### [Arduino Uno Q](arduino-uno-q.md)
### [BeagleBone Black](beaglebone.md)
### [Raspberry Pi](raspberrypi.md)

## License

Apache 2.0

See [LICENSE File](/LICENSE)

