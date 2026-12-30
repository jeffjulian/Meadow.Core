/*
 * Meadow VENTUNO Q companion sketch for Arduino Router Bridge.
 *
 * Exposes the versioned meadow/ventunoq/v1 RPC schema over Arduino_RouterBridge.
 * All methods are registered with Bridge.provide() in setup(). Handlers only
 * use the MCU core APIs (GPIO, ADC, PWM, SPI, Wire, LED matrix); they never call
 * back into Bridge, because doing so can deadlock the MCU/CPU IPC path.
 *
 * Requires Arduino_RouterBridge 0.4.4+, Arduino_RPClite 0.4.0+ (for
 * RpcResponseWrapper<T>), MsgPack 0.4.2+, and the Arduino_LED_Matrix library
 * bundled with the arduino:zephyr VENTUNO Q core.
 */

#include <Arduino.h>
#include <Arduino_RouterBridge.h>
#include <SPI.h>
#include <Wire.h>
#include <Arduino_LED_Matrix.h>

#include <string.h>

#include "MeadowBridgeSupport.h"

// Protocol and limit constants.
static constexpr const char* kProtocolVersion = "meadow/ventunoq/v1";
static constexpr int kMaxDigitalPin = 21;       // D0..D21 (D14..D19 are A0..A5)
static constexpr int kFirstAnalogPin = 14;      // A0
static constexpr int kLastAnalogPin = 19;       // A5
static constexpr int kPwmDutyMax = 255;
static constexpr size_t kMaxTransferBytes = 64;
static constexpr size_t kLedMatrixFrameBytes = 13;

// Application sketch error codes. Zero is reserved for success (RPCLite NO_ERR).
static constexpr int kErrInvalidPin = 1001;
static constexpr int kErrInvalidParameter = 1002;
static constexpr int kErrNotPwmCapable = 1003;
static constexpr int kErrSpiError = 1004;
static constexpr int kErrI2cError = 1005;
static constexpr int kErrMatrixError = 1006;
static constexpr int kErrUnsupportedBus = 1007;
static constexpr int kErrAnalogError = 1008;
static constexpr int kErrBridgeNotReady = 1009;
static constexpr int kErrDacError = 1010;
static constexpr int kErrUartError = 1011;
static constexpr int kErrMcLedError = 1012;

static constexpr int kDacResolutionBits = 12;
static constexpr int kDacMaxRawValue = 4095;
static constexpr int kUartMaxBaudRate = 4000000;
static constexpr int kUartMaxChunkBytes = 64;
static constexpr int kMcLedCount = 4;
static constexpr int kMcLedChannelsPerGroup = 3;
static constexpr int kMatrixGrayscaleFrameBytes = 104;
static constexpr int kMatrixGrayscaleMaxBits = 3;
static constexpr int kPwmResolutionBits = 8;

static volatile bool gHandlersReady = false;

static bool gSpiConfigured = false;
static int gSpiMode = 0;
static uint32_t gSpiSpeedHz = 0;

static bool gI2cConfigured[3] = {false, false, false};

static bool gMatrixBegun = false;
static int gMatrixGrayscaleBits = 0;
static bool gUartConfigured = false;
static uint8_t gUartDataMask = 0xFF;

static bool isValidDigitalPin(int pin) {
    return pin >= 0 && pin <= kMaxDigitalPin;
}

static bool isValidAnalogPin(int pin) {
    return pin >= kFirstAnalogPin && pin <= kLastAnalogPin;
}

static bool isPwmCapablePin(int pin) {
    // Verified VENTUNO Q variant overlay PWM channels:
    // D3 (pwm3 ch4 PB1), D5 (pwm3 ch2 PB5), D6 (pwm8 ch4 PB2 complementary),
    // D9 (pwm4 ch2 PB7), D11 (pwm12 ch2 PB15).
    switch (pin) {
        case 3:
        case 5:
        case 6:
        case 9:
        case 11:
            return true;
        default:
            return false;
    }
}

static bool isValidDacPin(int pin) {
    return pin == 14 || pin == 15;
}

static bool isValidMcLed(int ledIndex, int channel) {
    return ledIndex >= 0 && ledIndex < kMcLedCount &&
           channel >= 0 && channel < kMcLedChannelsPerGroup;
}

static bool mcLedPinFor(int ledIndex, int channel, pin_size_t& outPin) {
    if (!isValidMcLed(ledIndex, channel)) {
        return false;
    }

    // Channel mapping matches the .NET wrapper: 0 = red, 1 = green, 2 = blue.
    // The variant LEDx_* macros resolve to the MCU headerless LED GPIO pins.
    switch (ledIndex) {
        case 0:
            outPin = (channel == 0) ? LED1_R : (channel == 1) ? LED1_G : LED1_B;
            return true;
        case 1:
            outPin = (channel == 0) ? LED2_R : (channel == 1) ? LED2_G : LED2_B;
            return true;
        case 2:
            outPin = (channel == 0) ? LED3_R : (channel == 1) ? LED3_G : LED3_B;
            return true;
        case 3:
            outPin = (channel == 0) ? LED4_R : (channel == 1) ? LED4_G : LED4_B;
            return true;
        default:
            return false;
    }
}

static bool makeUartConfig(int dataBits, int parity, int stopBits, uint16_t& config) {
    switch (parity) {
        case 0: // Parity.None
            config = SERIAL_PARITY_NONE;
            break;
        case 1: // Parity.Odd
            config = SERIAL_PARITY_ODD;
            break;
        case 2: // Parity.Even
            config = SERIAL_PARITY_EVEN;
            break;
        default:
            // Mark/Space are not exposed by Meadow's Parity enum and ZephyrSerial
            // silently maps unknown parity values to NONE; reject them explicitly.
            return false;
    }

    switch (dataBits) {
        case 5:
            config |= SERIAL_DATA_5;
            break;
        case 6:
            config |= SERIAL_DATA_6;
            break;
        case 7:
            config |= SERIAL_DATA_7;
            break;
        case 8:
            config |= SERIAL_DATA_8;
            break;
        default:
            return false;
    }

    switch (stopBits) {
        case 1: // StopBits.One
            config |= SERIAL_STOP_BIT_1;
            break;
        case 2: // StopBits.Two
            config |= SERIAL_STOP_BIT_2;
            break;
        default:
            return false;
    }

    return true;
}

static TwoWire* i2cBusFor(int bus) {
    switch (bus) {
        case 0:
            return &Wire;   // Header I2C: D20 SCL (PH11) / D21 SDA (PH12), i2c4
#if defined(WIRE_HOWMANY) && (WIRE_HOWMANY >= 2)
        case 1:
            return &Wire1;  // Qwiic I2C: PA8 SCL / PC9 SDA, i2c3
#endif
#if defined(WIRE_HOWMANY) && (WIRE_HOWMANY >= 3)
        case 2:
            return &Wire2;  // Third bus: PF1 SCL / PF0 SDA, i2c2
#endif
        default:
            return nullptr;
    }
}

static bool i2cWriteBuffer(TwoWire* wire, int address, const MsgPack::bin_t<uint8_t>& data, bool stopBit) {
    wire->beginTransmission(static_cast<uint8_t>(address));
    if (!data.empty()) {
        const size_t written = wire->write(data.data(), data.size());
        if (written != data.size()) {
            return false;
        }
    }
    return wire->endTransmission(stopBit) == 0;
}

static bool i2cReadBuffer(TwoWire* wire, int address, int length, MsgPack::bin_t<uint8_t>& out) {
    const size_t expected = static_cast<size_t>(length);
    const size_t received = wire->requestFrom(static_cast<uint8_t>(address), expected, true);
    if (received != expected) {
        return false;
    }

    out.resize(received);
    for (size_t i = 0; i < received; ++i) {
        const int value = wire->read();
        if (value < 0) {
            return false;
        }
        out[i] = static_cast<uint8_t>(value);
    }
    return true;
}

static void writeMatrixFrame(const uint8_t* frameBytes) {
    uint32_t words[4] = {0, 0, 0, 0};
    memcpy(words, frameBytes, kLedMatrixFrameBytes);
    matrixWrite(words);
}

// ---------------------------------------------------------------------------
// RPC handlers
// ---------------------------------------------------------------------------

RpcResponseWrapper<MsgPack::str_t> rpcInfo() {
    if (!gHandlersReady) {
        return rpcError<MsgPack::str_t>(kErrBridgeNotReady, "Bridge setup did not complete");
    }
    return rpcSuccess(MsgPack::str_t(kProtocolVersion));
}

RpcResponseWrapper<bool> rpcDigitalConfigure(int pin, int mode) {
    if (!gHandlersReady) {
        return rpcError<bool>(kErrBridgeNotReady, "Bridge setup did not complete");
    }
    if (!isValidDigitalPin(pin)) {
        return rpcError<bool>(kErrInvalidPin, "Invalid VENTUNO Q header digital pin");
    }

    switch (mode) {
        case 0:
            pinMode(static_cast<pin_size_t>(pin), INPUT);
            break;
        case 1:
            pinMode(static_cast<pin_size_t>(pin), OUTPUT);
            break;
        case 2:
            pinMode(static_cast<pin_size_t>(pin), INPUT_PULLUP);
            break;
        case 3:
            pinMode(static_cast<pin_size_t>(pin), INPUT_PULLDOWN);
            break;
        default:
            return rpcError<bool>(kErrInvalidParameter,
                                  "Invalid pin mode (expected 0=INPUT, 1=OUTPUT, 2=INPUT_PULLUP, 3=INPUT_PULLDOWN)");
    }
    return rpcSuccess(true);
}

RpcResponseWrapper<bool> rpcDigitalWrite(int pin, bool state) {
    if (!gHandlersReady) {
        return rpcError<bool>(kErrBridgeNotReady, "Bridge setup did not complete");
    }
    if (!isValidDigitalPin(pin)) {
        return rpcError<bool>(kErrInvalidPin, "Invalid VENTUNO Q header digital pin");
    }
    digitalWrite(static_cast<pin_size_t>(pin), state ? HIGH : LOW);
    return rpcSuccess(true);
}

RpcResponseWrapper<bool> rpcDigitalRead(int pin) {
    if (!gHandlersReady) {
        return rpcError<bool>(kErrBridgeNotReady, "Bridge setup did not complete");
    }
    if (!isValidDigitalPin(pin)) {
        return rpcError<bool>(kErrInvalidPin, "Invalid VENTUNO Q header digital pin");
    }
    return rpcSuccess(digitalRead(static_cast<pin_size_t>(pin)) == HIGH);
}

RpcResponseWrapper<int> rpcAnalogRead(int pin) {
    if (!gHandlersReady) {
        return rpcError<int>(kErrBridgeNotReady, "Bridge setup did not complete");
    }
    if (!isValidAnalogPin(pin)) {
        return rpcError<int>(kErrInvalidPin, "Invalid VENTUNO Q analog pin (A0..A5 are logical pins 14..19)");
    }
    const int value = analogRead(static_cast<pin_size_t>(pin));
    if (value < 0) {
        return rpcError<int>(kErrAnalogError, "Analog read failed");
    }
    return rpcSuccess(value);
}

RpcResponseWrapper<bool> rpcPwmWrite(int pin, int duty) {
    if (!gHandlersReady) {
        return rpcError<bool>(kErrBridgeNotReady, "Bridge setup did not complete");
    }
    if (!isValidDigitalPin(pin)) {
        return rpcError<bool>(kErrInvalidPin, "Invalid VENTUNO Q header pin");
    }
    if (duty < 0 || duty > kPwmDutyMax) {
        return rpcError<bool>(kErrInvalidParameter, "PWM duty must be 0..255");
    }
    if (!isPwmCapablePin(pin)) {
        return rpcError<bool>(kErrNotPwmCapable, "Pin is not PWM-capable on VENTUNO Q (D3, D5, D6, D9, D11 only)");
    }
    analogWrite(static_cast<pin_size_t>(pin), duty);
    return rpcSuccess(true);
}

RpcResponseWrapper<bool> rpcSpiConfigure(int bus, int mode, int speedHz) {
    if (!gHandlersReady) {
        return rpcError<bool>(kErrBridgeNotReady, "Bridge setup did not complete");
    }
    if (bus != 0) {
        return rpcError<bool>(kErrUnsupportedBus, "Unsupported SPI bus (only bus 0 is supported)");
    }
    if (mode < 0 || mode > 3) {
        return rpcError<bool>(kErrInvalidParameter, "SPI mode must be 0..3");
    }
    if (speedHz <= 0) {
        return rpcError<bool>(kErrInvalidParameter, "SPI speedHz must be > 0");
    }

    SPI.begin();
    gSpiMode = mode;
    gSpiSpeedHz = static_cast<uint32_t>(speedHz);
    gSpiConfigured = true;
    return rpcSuccess(true);
}

RpcResponseWrapper<MsgPack::bin_t<uint8_t>> rpcSpiTransfer(int bus, MsgPack::bin_t<uint8_t> tx) {
    if (!gHandlersReady) {
        return rpcError<MsgPack::bin_t<uint8_t>>(kErrBridgeNotReady, "Bridge setup did not complete");
    }
    if (bus != 0) {
        return rpcError<MsgPack::bin_t<uint8_t>>(kErrUnsupportedBus, "Unsupported SPI bus (only bus 0 is supported)");
    }
    if (tx.size() > kMaxTransferBytes) {
        return rpcError<MsgPack::bin_t<uint8_t>>(kErrInvalidParameter,
                                                "SPI transfer exceeds 64-byte limit; split into chunks");
    }
    if (!gSpiConfigured) {
        return rpcError<MsgPack::bin_t<uint8_t>>(kErrSpiError,
                                                "SPI bus 0 is not configured; call spi/configure first");
    }

    if (!tx.empty()) {
        SPI.beginTransaction(SPISettings(gSpiSpeedHz, MSBFIRST, gSpiMode));
        SPI.transfer(tx.data(), tx.size());
        SPI.endTransaction();
    }
    return rpcSuccess(tx);
}

RpcResponseWrapper<bool> rpcI2cConfigure(int bus, int speedHz) {
    if (!gHandlersReady) {
        return rpcError<bool>(kErrBridgeNotReady, "Bridge setup did not complete");
    }
    TwoWire* wire = i2cBusFor(bus);
    if (wire == nullptr) {
        return rpcError<bool>(kErrUnsupportedBus, "Unsupported I2C bus");
    }
    if (speedHz <= 0) {
        return rpcError<bool>(kErrInvalidParameter, "I2C speedHz must be > 0");
    }

    wire->begin();
    wire->setClock(static_cast<uint32_t>(speedHz));
    gI2cConfigured[bus] = true;
    return rpcSuccess(true);
}

RpcResponseWrapper<int> rpcI2cWrite(int bus, int address, MsgPack::bin_t<uint8_t> data) {
    if (!gHandlersReady) {
        return rpcError<int>(kErrBridgeNotReady, "Bridge setup did not complete");
    }
    TwoWire* wire = i2cBusFor(bus);
    if (wire == nullptr) {
        return rpcError<int>(kErrUnsupportedBus, "Unsupported I2C bus");
    }
    if (address < 0 || address > 127) {
        return rpcError<int>(kErrInvalidParameter, "I2C address must be 0..127");
    }
    if (data.size() > kMaxTransferBytes) {
        return rpcError<int>(kErrInvalidParameter, "I2C write exceeds 64-byte limit; split into chunks");
    }
    if (!gI2cConfigured[bus]) {
        return rpcError<int>(kErrI2cError, "I2C bus is not configured; call i2c/configure first");
    }

    if (!i2cWriteBuffer(wire, address, data, true)) {
        return rpcError<int>(kErrI2cError, "I2C write failed");
    }
    return rpcSuccess(static_cast<int>(data.size()));
}

RpcResponseWrapper<MsgPack::bin_t<uint8_t>> rpcI2cRead(int bus, int address, int length) {
    if (!gHandlersReady) {
        return rpcError<MsgPack::bin_t<uint8_t>>(kErrBridgeNotReady, "Bridge setup did not complete");
    }
    TwoWire* wire = i2cBusFor(bus);
    if (wire == nullptr) {
        return rpcError<MsgPack::bin_t<uint8_t>>(kErrUnsupportedBus, "Unsupported I2C bus");
    }
    if (address < 0 || address > 127) {
        return rpcError<MsgPack::bin_t<uint8_t>>(kErrInvalidParameter, "I2C address must be 0..127");
    }
    if (length < 0 || static_cast<size_t>(length) > kMaxTransferBytes) {
        return rpcError<MsgPack::bin_t<uint8_t>>(kErrInvalidParameter, "I2C read length must be 0..64");
    }
    if (!gI2cConfigured[bus]) {
        return rpcError<MsgPack::bin_t<uint8_t>>(kErrI2cError,
                                                "I2C bus is not configured; call i2c/configure first");
    }

    MsgPack::bin_t<uint8_t> rx;
    if (!i2cReadBuffer(wire, address, length, rx)) {
        return rpcError<MsgPack::bin_t<uint8_t>>(kErrI2cError, "I2C read failed or returned fewer bytes than requested");
    }
    return rpcSuccess(rx);
}

RpcResponseWrapper<MsgPack::bin_t<uint8_t>> rpcI2cExchange(int bus, int address,
                                                            MsgPack::bin_t<uint8_t> writeData,
                                                            int readLength) {
    if (!gHandlersReady) {
        return rpcError<MsgPack::bin_t<uint8_t>>(kErrBridgeNotReady, "Bridge setup did not complete");
    }
    TwoWire* wire = i2cBusFor(bus);
    if (wire == nullptr) {
        return rpcError<MsgPack::bin_t<uint8_t>>(kErrUnsupportedBus, "Unsupported I2C bus");
    }
    if (address < 0 || address > 127) {
        return rpcError<MsgPack::bin_t<uint8_t>>(kErrInvalidParameter, "I2C address must be 0..127");
    }
    if (writeData.size() > kMaxTransferBytes) {
        return rpcError<MsgPack::bin_t<uint8_t>>(kErrInvalidParameter,
                                                "I2C exchange write exceeds 64-byte limit; split into chunks");
    }
    if (readLength < 0 || static_cast<size_t>(readLength) > kMaxTransferBytes) {
        return rpcError<MsgPack::bin_t<uint8_t>>(kErrInvalidParameter, "I2C exchange readLength must be 0..64");
    }
    if (!gI2cConfigured[bus]) {
        return rpcError<MsgPack::bin_t<uint8_t>>(kErrI2cError,
                                                "I2C bus is not configured; call i2c/configure first");
    }

    if (!i2cWriteBuffer(wire, address, writeData, false)) {
        return rpcError<MsgPack::bin_t<uint8_t>>(kErrI2cError, "I2C exchange write failed");
    }

    MsgPack::bin_t<uint8_t> rx;
    if (!i2cReadBuffer(wire, address, readLength, rx)) {
        return rpcError<MsgPack::bin_t<uint8_t>>(kErrI2cError,
                                                "I2C exchange read failed or returned fewer bytes than requested");
    }
    return rpcSuccess(rx);
}

RpcResponseWrapper<bool> rpcDacWrite(int pin, int rawValue) {
    if (!gHandlersReady) {
        return rpcError<bool>(kErrBridgeNotReady, "Bridge setup did not complete");
    }
    if (!isValidDacPin(pin)) {
        return rpcError<bool>(kErrInvalidPin, "Invalid VENTUNO Q DAC pin (DAC0=14/A0, DAC1=15/A1)");
    }
    if (rawValue < 0 || rawValue > kDacMaxRawValue) {
        return rpcError<bool>(kErrInvalidParameter, "DAC raw value must be 0..4095 (12-bit)");
    }
#if defined(CONFIG_DAC)
    // analogWriteResolution is shared with PWM; temporarily select 12-bit for
    // the DAC channel and restore the 8-bit PWM duty resolution afterward.
    analogWriteResolution(kDacResolutionBits);
    analogWrite(static_cast<dacPins>(pin - kFirstAnalogPin), rawValue);
    analogWriteResolution(kPwmResolutionBits);
    return rpcSuccess(true);
#else
    return rpcError<bool>(kErrDacError, "DAC hardware is not enabled in this VENTUNO Q core build");
#endif
}

RpcResponseWrapper<bool> rpcUartConfigure(int baudRate, int dataBits, int parity, int stopBits) {
    if (!gHandlersReady) {
        return rpcError<bool>(kErrBridgeNotReady, "Bridge setup did not complete");
    }
    if (baudRate <= 0 || baudRate > kUartMaxBaudRate) {
        return rpcError<bool>(kErrInvalidParameter, "UART baud rate must be 1..4000000");
    }
    if (dataBits < 5 || dataBits > 8) {
        return rpcError<bool>(kErrInvalidParameter, "UART data bits must be 5..8");
    }
    if (stopBits != 1 && stopBits != 2) {
        return rpcError<bool>(kErrInvalidParameter, "UART stop bits must be 1 or 2 (StopBits.One/Two)");
    }

    uint16_t config = 0;
    if (!makeUartConfig(dataBits, parity, stopBits, config)) {
        return rpcError<bool>(kErrInvalidParameter,
                              "UART parity must be 0=None, 1=Odd, or 2=Even; unsupported framing is rejected");
    }

    Serial1.begin(static_cast<unsigned long>(baudRate), config);
    // STM32/Zephyr can expose the parity bit in bit 7 for 7-bit frames with
    // parity enabled; strip any bits above the configured data width.
    gUartDataMask = static_cast<uint8_t>((1u << dataBits) - 1u);
    gUartConfigured = true;
    return rpcSuccess(true);
}

RpcResponseWrapper<int> rpcUartWrite(MsgPack::bin_t<uint8_t> data) {
    if (!gHandlersReady) {
        return rpcError<int>(kErrBridgeNotReady, "Bridge setup did not complete");
    }
    if (data.size() > kUartMaxChunkBytes) {
        return rpcError<int>(kErrInvalidParameter, "UART write exceeds 64-byte limit; split into chunks");
    }
    if (!gUartConfigured) {
        return rpcError<int>(kErrUartError, "MCU UART Serial1 is not configured; call uart/configure first");
    }
    if (data.empty()) {
        return rpcSuccess(0);
    }

    const size_t written = Serial1.write(data.data(), data.size());
    if (written != data.size()) {
        return rpcError<int>(kErrUartError, "MCU UART write failed");
    }
    Serial1.flush();
    return rpcSuccess(static_cast<int>(written));
}

RpcResponseWrapper<MsgPack::bin_t<uint8_t>> rpcUartRead(int length) {
    if (!gHandlersReady) {
        return rpcError<MsgPack::bin_t<uint8_t>>(kErrBridgeNotReady, "Bridge setup did not complete");
    }
    if (length < 0 || length > kUartMaxChunkBytes) {
        return rpcError<MsgPack::bin_t<uint8_t>>(kErrInvalidParameter, "UART read length must be 0..64");
    }
    if (!gUartConfigured) {
        return rpcError<MsgPack::bin_t<uint8_t>>(kErrUartError,
                                                 "MCU UART Serial1 is not configured; call uart/configure first");
    }

    MsgPack::bin_t<uint8_t> rx;
    rx.resize(static_cast<size_t>(length));
    size_t count = 0;
    while (count < static_cast<size_t>(length)) {
        const int value = Serial1.read();
        if (value < 0) {
            break;
        }
        rx[count++] = static_cast<uint8_t>(value & gUartDataMask);
    }
    rx.resize(count);
    return rpcSuccess(rx);
}

RpcResponseWrapper<int> rpcUartAvailable() {
    if (!gHandlersReady) {
        return rpcError<int>(kErrBridgeNotReady, "Bridge setup did not complete");
    }
    if (!gUartConfigured) {
        return rpcError<int>(kErrUartError, "MCU UART Serial1 is not configured; call uart/configure first");
    }
    return rpcSuccess(Serial1.available());
}

RpcResponseWrapper<bool> rpcUartClear() {
    if (!gHandlersReady) {
        return rpcError<bool>(kErrBridgeNotReady, "Bridge setup did not complete");
    }
    if (!gUartConfigured) {
        return rpcError<bool>(kErrUartError, "MCU UART Serial1 is not configured; call uart/configure first");
    }
    while (Serial1.available() > 0) {
        if (Serial1.read() < 0) {
            break;
        }
    }
    return rpcSuccess(true);
}

RpcResponseWrapper<bool> rpcUartClose() {
    if (!gHandlersReady) {
        return rpcError<bool>(kErrBridgeNotReady, "Bridge setup did not complete");
    }
    if (gUartConfigured) {
        Serial1.end();
    }
    gUartConfigured = false;
    gUartDataMask = 0xFF;
    return rpcSuccess(true);
}

RpcResponseWrapper<bool> rpcMcLedWrite(int ledIndex, int channel, bool on) {
    if (!gHandlersReady) {
        return rpcError<bool>(kErrBridgeNotReady, "Bridge setup did not complete");
    }
    if (!isValidMcLed(ledIndex, channel)) {
        return rpcError<bool>(kErrInvalidParameter,
                              "MCU RGB LED index must be 0..3 and channel 0=red, 1=green, 2=blue");
    }

    pin_size_t pin = 0;
    if (!mcLedPinFor(ledIndex, channel, pin)) {
        return rpcError<bool>(kErrMcLedError, "MCU RGB LED pin mapping is not available");
    }

    pinMode(pin, OUTPUT);
    // The four MCU RGB LEDs are active-low: LOW illuminates, HIGH turns off.
    digitalWrite(pin, on ? LOW : HIGH);
    return rpcSuccess(true);
}

RpcResponseWrapper<bool> rpcMatrixBegin() {
    if (!gHandlersReady) {
        return rpcError<bool>(kErrBridgeNotReady, "Bridge setup did not complete");
    }
    matrixBegin();
    gMatrixBegun = true;
    gMatrixGrayscaleBits = 0;
    return rpcSuccess(true);
}

RpcResponseWrapper<bool> rpcMatrixFrame(MsgPack::bin_t<uint8_t> frame) {
    if (!gHandlersReady) {
        return rpcError<bool>(kErrBridgeNotReady, "Bridge setup did not complete");
    }
    if (frame.size() != kLedMatrixFrameBytes) {
        return rpcError<bool>(kErrInvalidParameter, "LED matrix frame must be exactly 13 bytes");
    }
    if (!gMatrixBegun) {
        return rpcError<bool>(kErrMatrixError, "LED matrix has not been begun; call matrix/begin first");
    }
    writeMatrixFrame(frame.data());
    return rpcSuccess(true);
}

RpcResponseWrapper<bool> rpcMatrixClear() {
    if (!gHandlersReady) {
        return rpcError<bool>(kErrBridgeNotReady, "Bridge setup did not complete");
    }
    if (!gMatrixBegun) {
        return rpcError<bool>(kErrMatrixError, "LED matrix has not been begun; call matrix/begin first");
    }
    uint8_t zeros[kLedMatrixFrameBytes] = {0};
    writeMatrixFrame(zeros);
    return rpcSuccess(true);
}

RpcResponseWrapper<bool> rpcMatrixEnd() {
    if (!gHandlersReady) {
        return rpcError<bool>(kErrBridgeNotReady, "Bridge setup did not complete");
    }
    matrixEnd();
    gMatrixBegun = false;
    gMatrixGrayscaleBits = 0;
    return rpcSuccess(true);
}

RpcResponseWrapper<bool> rpcMatrixGrayscaleBits(int bits) {
    if (!gHandlersReady) {
        return rpcError<bool>(kErrBridgeNotReady, "Bridge setup did not complete");
    }
    if (bits < 1 || bits > kMatrixGrayscaleMaxBits) {
        return rpcError<bool>(kErrInvalidParameter, "LED matrix grayscale bits must be 1..3");
    }
    if (!gMatrixBegun) {
        return rpcError<bool>(kErrMatrixError, "LED matrix has not been begun; call matrix/begin first");
    }

    matrixSetGrayscaleBits(static_cast<uint8_t>(bits));
    gMatrixGrayscaleBits = bits;
    return rpcSuccess(true);
}

RpcResponseWrapper<bool> rpcMatrixGrayscaleFrame(MsgPack::bin_t<uint8_t> frame) {
    if (!gHandlersReady) {
        return rpcError<bool>(kErrBridgeNotReady, "Bridge setup did not complete");
    }
    if (frame.size() != kMatrixGrayscaleFrameBytes) {
        return rpcError<bool>(kErrInvalidParameter, "LED matrix grayscale frame must be exactly 104 bytes");
    }
    if (!gMatrixBegun) {
        return rpcError<bool>(kErrMatrixError, "LED matrix has not been begun; call matrix/begin first");
    }
    if (gMatrixGrayscaleBits == 0) {
        return rpcError<bool>(kErrMatrixError,
                              "LED matrix grayscale depth is not configured; call matrix/grayscale-bits first");
    }

    const int maxLevel = (1 << gMatrixGrayscaleBits) - 1;
    for (size_t i = 0; i < frame.size(); ++i) {
        if (static_cast<int>(frame[i]) > maxLevel) {
            return rpcError<bool>(kErrInvalidParameter,
                                  "LED matrix grayscale pixel exceeds the configured bit depth");
        }
    }

    matrixGrayscaleWrite(frame.data());
    return rpcSuccess(true);
}

static void haltForever() {
    while (true) {
        delay(1000);
    }
}

void setup() {
    analogReadResolution(12);
    analogWriteResolution(8);

    if (!Bridge.begin()) {
        gHandlersReady = false;
        haltForever();
    }

    bool registered = true;
    registered = Bridge.provide("meadow/ventunoq/v1/info", rpcInfo) && registered;
    registered = Bridge.provide("meadow/ventunoq/v1/digital/configure", rpcDigitalConfigure) && registered;
    registered = Bridge.provide("meadow/ventunoq/v1/digital/write", rpcDigitalWrite) && registered;
    registered = Bridge.provide("meadow/ventunoq/v1/digital/read", rpcDigitalRead) && registered;
    registered = Bridge.provide("meadow/ventunoq/v1/analog/read", rpcAnalogRead) && registered;
    registered = Bridge.provide("meadow/ventunoq/v1/pwm/write", rpcPwmWrite) && registered;
    registered = Bridge.provide("meadow/ventunoq/v1/spi/configure", rpcSpiConfigure) && registered;
    registered = Bridge.provide("meadow/ventunoq/v1/spi/transfer", rpcSpiTransfer) && registered;
    registered = Bridge.provide("meadow/ventunoq/v1/i2c/configure", rpcI2cConfigure) && registered;
    registered = Bridge.provide("meadow/ventunoq/v1/i2c/write", rpcI2cWrite) && registered;
    registered = Bridge.provide("meadow/ventunoq/v1/i2c/read", rpcI2cRead) && registered;
    registered = Bridge.provide("meadow/ventunoq/v1/i2c/exchange", rpcI2cExchange) && registered;
    registered = Bridge.provide("meadow/ventunoq/v1/matrix/begin", rpcMatrixBegin) && registered;
    registered = Bridge.provide("meadow/ventunoq/v1/matrix/frame", rpcMatrixFrame) && registered;
    registered = Bridge.provide("meadow/ventunoq/v1/matrix/clear", rpcMatrixClear) && registered;
    registered = Bridge.provide("meadow/ventunoq/v1/matrix/end", rpcMatrixEnd) && registered;
    registered = Bridge.provide("meadow/ventunoq/v1/dac/write", rpcDacWrite) && registered;
    registered = Bridge.provide("meadow/ventunoq/v1/uart/configure", rpcUartConfigure) && registered;
    registered = Bridge.provide("meadow/ventunoq/v1/uart/write", rpcUartWrite) && registered;
    registered = Bridge.provide("meadow/ventunoq/v1/uart/read", rpcUartRead) && registered;
    registered = Bridge.provide("meadow/ventunoq/v1/uart/available", rpcUartAvailable) && registered;
    registered = Bridge.provide("meadow/ventunoq/v1/uart/clear", rpcUartClear) && registered;
    registered = Bridge.provide("meadow/ventunoq/v1/uart/close", rpcUartClose) && registered;
    registered = Bridge.provide("meadow/ventunoq/v1/mcled/write", rpcMcLedWrite) && registered;
    registered = Bridge.provide("meadow/ventunoq/v1/matrix/grayscale-bits", rpcMatrixGrayscaleBits) && registered;
    registered = Bridge.provide("meadow/ventunoq/v1/matrix/grayscale-frame", rpcMatrixGrayscaleFrame) && registered;

    if (!registered) {
        gHandlersReady = false;
        haltForever();
    }

    gHandlersReady = true;
}

void loop() {
    if (!gHandlersReady) {
        delay(1000);
        return;
    }
    delay(1000);
}
