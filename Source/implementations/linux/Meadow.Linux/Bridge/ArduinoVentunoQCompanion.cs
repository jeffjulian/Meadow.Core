using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Meadow.Hardware;

namespace Meadow.Bridge;

/// <summary>
/// Logical VENTUNO Q header pin modes accepted by the <c>meadow/ventunoq/v1/digital/configure</c> companion method.
/// </summary>
public enum ArduinoVentunoQPinMode
{
    /// <summary>
    /// Digital input mode (sketch value 0, maps to Arduino <c>INPUT</c>).
    /// </summary>
    Input = 0,

    /// <summary>
    /// Digital output mode (sketch value 1, maps to Arduino <c>OUTPUT</c>).
    /// </summary>
    Output = 1,

    /// <summary>
    /// Digital input with internal pull-up enabled (sketch value 2, maps to Arduino <c>INPUT_PULLUP</c>).
    /// </summary>
    InputPullUp = 2,

    /// <summary>
    /// Digital input with internal pull-down enabled (sketch value 3, maps to Arduino <c>INPUT_PULLDOWN</c>).
    /// </summary>
    InputPullDown = 3,
}

/// <summary>
/// Typed .NET wrapper for the fixed Arduino VENTUNO Q companion sketch protocol (<c>meadow/ventunoq/v1</c>).
/// </summary>
/// <remarks>
/// <para>
/// This wrapper is stateless around the thread-safe <see cref="ArduinoRouterClient"/> and exposes the 16 RPC
/// methods registered by the Arduino VENTUNO Q companion sketch. Every operation is a synchronous request/response
/// round trip over the Arduino Router MessagePack-RPC transport: either as an asynchronous <c>*Async</c> method
/// or as a blocking convenience method using <c>GetAwaiter().GetResult()</c>. The same timeout, cancellation,
/// error, and threading semantics as <see cref="ArduinoRouterClient.CallAsync"/> apply to each method.
/// </para>
/// <para>
/// Application errors returned by the sketch or router are not swallowed: <see cref="BridgeRpcException"/>
/// propagates unchanged so callers can inspect <see cref="BridgeRpcException.Code">Code</see> and
/// <see cref="BridgeRpcException.IsMethodNotAvailable">IsMethodNotAvailable</see>. Transport failures surface as
/// <see cref="BridgeTransportException"/>, timeouts as <see cref="BridgeTimeoutException"/>, malformed or
/// unexpected result values as <see cref="BridgeProtocolException"/>, and local argument validation failures as
/// <see cref="ArgumentException"/> or <see cref="ArgumentOutOfRangeException"/> before any RPC is sent.
/// </para>
/// <para>
/// The wrapper never falls back to local Linux <c>gpiod</c>, <c>/dev/spidev*</c>, or internal Linux I2C buses.
/// All MCU-owned header and LED matrix operations go through the companion sketch via the router socket.
/// </para>
/// </remarks>
public sealed class ArduinoVentunoQCompanion : ArduinoBridgeCompanion<ArduinoVentunoQPinMode>
{
    /// <summary>
    /// The protocol namespace and version reported by <c>meadow/ventunoq/v1/info</c>.
    /// </summary>
    public const string ProtocolVersion = "meadow/ventunoq/v1";

    /// <summary>
    /// RPC method name for querying the companion protocol version.
    /// </summary>
    public const string InfoMethod = ProtocolVersion + "/info";

    /// <summary>
    /// RPC method name for configuring a digital pin direction and pull mode.
    /// </summary>
    public const string DigitalConfigureMethod = ProtocolVersion + "/digital/configure";

    /// <summary>
    /// RPC method name for writing a digital pin state.
    /// </summary>
    public const string DigitalWriteMethod = ProtocolVersion + "/digital/write";

    /// <summary>
    /// RPC method name for reading a digital pin state.
    /// </summary>
    public const string DigitalReadMethod = ProtocolVersion + "/digital/read";

    /// <summary>
    /// RPC method name for reading an analog input channel.
    /// </summary>
    public const string AnalogReadMethod = ProtocolVersion + "/analog/read";

    /// <summary>
    /// RPC method name for writing an 8-bit PWM duty cycle.
    /// </summary>
    public const string PwmWriteMethod = ProtocolVersion + "/pwm/write";

    /// <summary>
    /// RPC method name for configuring the SPI bus.
    /// </summary>
    public const string SpiConfigureMethod = ProtocolVersion + "/spi/configure";

    /// <summary>
    /// RPC method name for performing a full-duplex SPI transfer.
    /// </summary>
    public const string SpiTransferMethod = ProtocolVersion + "/spi/transfer";

    /// <summary>
    /// RPC method name for configuring an I2C bus clock.
    /// </summary>
    public const string I2cConfigureMethod = ProtocolVersion + "/i2c/configure";

    /// <summary>
    /// RPC method name for writing data to an I2C target.
    /// </summary>
    public const string I2cWriteMethod = ProtocolVersion + "/i2c/write";

    /// <summary>
    /// RPC method name for reading data from an I2C target.
    /// </summary>
    public const string I2cReadMethod = ProtocolVersion + "/i2c/read";

    /// <summary>
    /// RPC method name for performing an I2C write-then-read exchange.
    /// </summary>
    public const string I2cExchangeMethod = ProtocolVersion + "/i2c/exchange";

    /// <summary>
    /// RPC method name for initializing the onboard LED matrix.
    /// </summary>
    public const string MatrixBeginMethod = ProtocolVersion + "/matrix/begin";

    /// <summary>
    /// RPC method name for writing a packed LED matrix frame.
    /// </summary>
    public const string MatrixFrameMethod = ProtocolVersion + "/matrix/frame";

    /// <summary>
    /// RPC method name for clearing the LED matrix.
    /// </summary>
    public const string MatrixClearMethod = ProtocolVersion + "/matrix/clear";

    /// <summary>
    /// RPC method name for shutting down the LED matrix.
    /// </summary>
    public const string MatrixEndMethod = ProtocolVersion + "/matrix/end";

    /// <summary>
    /// Maximum binary payload size, in bytes, accepted by a single SPI or I2C RPC call.
    /// Larger transfers are automatically split into multiple calls.
    /// </summary>
    public const int MaxTransferBytes = 64;

    /// <summary>
    /// Exact byte length of a packed onboard 8 x 13 LED matrix frame.
    /// </summary>
    public const int LedMatrixFrameBytes = 13;

    /// <summary>
    /// Resolution, in bits, of the VENTUNO Q MCU analog-to-digital converter.
    /// Raw analog readings are in the range 0..4095.
    /// </summary>
    public const int AnalogResolutionBits = 12;

    /// <summary>
    /// Sketch application error code: pin is outside the valid logical pin range for the operation.
    /// </summary>
    public const int InvalidPinErrorCode = 1001;

    /// <summary>
    /// Sketch application error code: invalid mode, duty, speed, address, length, payload size, or frame length.
    /// </summary>
    public const int InvalidParameterErrorCode = 1002;

    /// <summary>
    /// Sketch application error code: pin is a valid header pin but is not PWM-capable on VENTUNO Q.
    /// </summary>
    public const int NotPwmCapableErrorCode = 1003;

    /// <summary>
    /// Sketch application error code: SPI bus is not configured or an SPI operation failed.
    /// </summary>
    public const int SpiErrorCode = 1004;

    /// <summary>
    /// Sketch application error code: I2C bus is not configured or an I2C operation failed.
    /// </summary>
    public const int I2cErrorCode = 1005;

    /// <summary>
    /// Sketch application error code: LED matrix is not begun or a matrix operation failed.
    /// </summary>
    public const int MatrixErrorCode = 1006;

    /// <summary>
    /// Sketch application error code: the requested SPI or I2C bus is not supported by the sketch.
    /// </summary>
    public const int UnsupportedBusErrorCode = 1007;

    /// <summary>
    /// Sketch application error code: analog read failed.
    /// </summary>
    public const int AnalogErrorCode = 1008;

    /// <summary>
    /// Sketch application error code: Bridge setup did not complete and handlers are not ready.
    /// </summary>
    public const int BridgeNotReadyErrorCode = 1009;

    /// <summary>
    /// RPC method name for writing a raw 12-bit value to a VENTUNO Q MCU DAC channel.
    /// </summary>
    public const string DacWriteMethod = ProtocolVersion + "/dac/write";

    /// <summary>
    /// RPC method name for configuring the VENTUNO Q MCU <c>Serial1</c> UART on D0/D1.
    /// </summary>
    public const string UartConfigureMethod = ProtocolVersion + "/uart/configure";

    /// <summary>
    /// RPC method name for writing bytes to the VENTUNO Q MCU <c>Serial1</c> UART.
    /// </summary>
    public const string UartWriteMethod = ProtocolVersion + "/uart/write";

    /// <summary>
    /// RPC method name for reading currently available bytes from the VENTUNO Q MCU <c>Serial1</c> UART.
    /// </summary>
    public const string UartReadMethod = ProtocolVersion + "/uart/read";

    /// <summary>
    /// RPC method name for querying the number of bytes available from the VENTUNO Q MCU <c>Serial1</c> UART.
    /// </summary>
    public const string UartAvailableMethod = ProtocolVersion + "/uart/available";

    /// <summary>
    /// RPC method name for discarding buffered data from the VENTUNO Q MCU <c>Serial1</c> UART.
    /// </summary>
    public const string UartClearMethod = ProtocolVersion + "/uart/clear";

    /// <summary>
    /// RPC method name for releasing the VENTUNO Q MCU <c>Serial1</c> UART.
    /// </summary>
    public const string UartCloseMethod = ProtocolVersion + "/uart/close";

    /// <summary>
    /// RPC method name for setting the state of one of the four active-low MCU RGB LEDs.
    /// </summary>
    public const string McLedWriteMethod = ProtocolVersion + "/mcled/write";

    /// <summary>
    /// RPC method name for configuring the VENTUNO Q LED matrix grayscale depth.
    /// </summary>
    public const string MatrixGrayscaleBitsMethod = ProtocolVersion + "/matrix/grayscale-bits";

    /// <summary>
    /// RPC method name for writing a grayscale LED matrix frame.
    /// </summary>
    public const string MatrixGrayscaleFrameMethod = ProtocolVersion + "/matrix/grayscale-frame";

    /// <summary>
    /// Sketch application error code: DAC write failed or the DAC hardware is not available.
    /// </summary>
    public const int DacErrorCode = 1010;

    /// <summary>
    /// Sketch application error code: UART is not configured or a UART transfer failed.
    /// </summary>
    public const int UartErrorCode = 1011;

    /// <summary>
    /// Sketch application error code: MCU RGB LED write failed.
    /// </summary>
    public const int McLedErrorCode = 1012;

    /// <summary>
    /// Resolution, in bits, of each VENTUNO Q MCU DAC channel.
    /// </summary>
    public const int DacResolutionBits = 12;

    /// <summary>
    /// Maximum raw value accepted by the VENTUNO Q MCU DAC (4095, 12-bit full scale).
    /// </summary>
    public const int DacMaxRawValue = 4095;

    /// <summary>
    /// Default nominal DAC reference voltage, in volts, used for documentation and conversions until measured on hardware.
    /// </summary>
    public const double DacNominalReferenceVoltage = 3.3;

    /// <summary>
    /// Logical pin number for DAC0, shared with A0.
    /// </summary>
    public const int Dac0LogicalPin = 14;

    /// <summary>
    /// Logical pin number for DAC1, shared with A1.
    /// </summary>
    public const int Dac1LogicalPin = 15;

    /// <summary>
    /// Number of MCU RGB LED groups.
    /// </summary>
    public const int McRgbLedCount = 4;

    /// <summary>
    /// Number of color channels per MCU RGB LED group.
    /// </summary>
    public const int McRgbLedChannelsPerGroup = 3;

    /// <summary>
    /// Maximum payload, in bytes, accepted by one MCU UART write or read RPC chunk.
    /// </summary>
    public const int UartMaxChunkBytes = 64;

    /// <summary>
    /// Maximum supported MCU UART baud rate accepted by companion validation.
    /// </summary>
    public const int UartMaxBaudRate = 4_000_000;

    /// <summary>
    /// Exact byte length of a grayscale LED matrix frame (8 x 13 pixels, one byte per pixel).
    /// </summary>
    public const int MatrixGrayscaleFrameBytes = 104;

    /// <summary>
    /// Maximum supported LED matrix grayscale depth in bits (3 bits = 8 gray levels).
    /// </summary>
    public const int MatrixGrayscaleMaxBits = 3;

    /// <summary>
    /// Maximum per-pixel value for the maximum 3-bit grayscale depth.
    /// </summary>
    public const int MatrixGrayscaleMaxLevel = 7;

    private int _grayscaleBits;

    /// <summary>
    /// Initializes a new instance of the <see cref="ArduinoVentunoQCompanion"/> class.
    /// </summary>
    /// <param name="client">The Arduino Router RPC client used to reach the companion sketch.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="client"/> is <c>null</c>.</exception>
    public ArduinoVentunoQCompanion(ArduinoRouterClient client)
        : base(client)
    {
    }

    /// <inheritdoc/>
    protected override string ProtocolNamespace => ProtocolVersion;

    /// <inheritdoc/>
    protected override string BoardName => "VENTUNO Q";

    /// <inheritdoc/>
    protected override void OnMatrixBegun()
    {
        _grayscaleBits = 0;
    }

    /// <inheritdoc/>
    protected override void OnMatrixEnded()
    {
        _grayscaleBits = 0;
    }

    /// <inheritdoc/>
    protected override void OnMatrixStateReset()
    {
        _grayscaleBits = 0;
    }

    /// <summary>
    /// Converts a raw 12-bit DAC value to a voltage using the supplied nominal reference voltage.
    /// </summary>
    /// <param name="rawValue">The raw DAC value (0..4095).</param>
    /// <param name="referenceVoltage">The nominal full-scale reference voltage in volts.</param>
    /// <returns>The equivalent voltage in volts.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="rawValue"/> is outside 0..4095 or <paramref name="referenceVoltage"/> is not positive and finite.</exception>
    public static double DacRawToVoltage(int rawValue, double referenceVoltage = DacNominalReferenceVoltage)
    {
        ValidateDacRawValue(rawValue);
        ValidateReferenceVoltage(referenceVoltage);
        return rawValue / (double)DacMaxRawValue * referenceVoltage;
    }

    /// <summary>
    /// Converts a voltage to the nearest raw 12-bit DAC value using the supplied nominal reference voltage.
    /// </summary>
    /// <param name="voltage">The requested output voltage in volts.</param>
    /// <param name="referenceVoltage">The nominal full-scale reference voltage in volts.</param>
    /// <returns>The nearest raw DAC value in the range 0..4095.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when the voltage is outside 0..<paramref name="referenceVoltage"/> or the reference is not positive and finite.</exception>
    public static int DacVoltageToRaw(double voltage, double referenceVoltage = DacNominalReferenceVoltage)
    {
        ValidateReferenceVoltage(referenceVoltage);
        if (double.IsNaN(voltage) || double.IsInfinity(voltage))
        {
            throw new ArgumentOutOfRangeException(nameof(voltage), voltage, "DAC voltage must be a finite value.");
        }

        if (voltage < 0d || voltage > referenceVoltage)
        {
            throw new ArgumentOutOfRangeException(
                nameof(voltage),
                voltage,
                $"DAC voltage must be between 0 and the nominal reference voltage ({referenceVoltage:0.###} V).");
        }

        var raw = (int)Math.Round(voltage / referenceVoltage * DacMaxRawValue, MidpointRounding.AwayFromZero);
        return Math.Clamp(raw, 0, DacMaxRawValue);
    }

    /// <summary>
    /// Writes a raw 12-bit value to a VENTUNO Q MCU DAC channel.
    /// </summary>
    /// <param name="pin">The DAC logical pin: A0/DAC0 (14) or A1/DAC1 (15).</param>
    /// <param name="rawValue">The raw DAC value (0..4095).</param>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when the pin is not A0/A1 or the raw value is outside 0..4095.</exception>
    /// <exception cref="BridgeRpcException">Thrown when the router or sketch returns an application-level RPC error.</exception>
    /// <exception cref="BridgeProtocolException">Thrown when the sketch result is not <c>true</c>.</exception>
    public async Task DacWriteAsync(
        int pin,
        int rawValue,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        ValidateDacPin(pin);
        ValidateDacRawValue(rawValue);
        await CallTrueAsync(DacWriteMethod, new object?[] { pin, rawValue }, timeout, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Converts a voltage to a raw 12-bit DAC value and writes it to a VENTUNO Q MCU DAC channel.
    /// </summary>
    /// <param name="pin">The DAC logical pin: A0/DAC0 (14) or A1/DAC1 (15).</param>
    /// <param name="voltage">The requested output voltage in volts.</param>
    /// <param name="referenceVoltage">The nominal full-scale reference voltage in volts. Defaults to <see cref="DacNominalReferenceVoltage"/> until measured on hardware.</param>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when the pin, voltage, or reference voltage is invalid.</exception>
    public Task DacWriteVoltageAsync(
        int pin,
        double voltage,
        double referenceVoltage = DacNominalReferenceVoltage,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        ValidateDacPin(pin);
        var raw = DacVoltageToRaw(voltage, referenceVoltage);
        return DacWriteAsync(pin, raw, timeout, cancellationToken);
    }

    /// <summary>
    /// Synchronously writes a raw 12-bit value to a VENTUNO Q MCU DAC channel.
    /// </summary>
    /// <param name="pin">The DAC logical pin: A0/DAC0 (14) or A1/DAC1 (15).</param>
    /// <param name="rawValue">The raw DAC value (0..4095).</param>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    public void DacWrite(int pin, int rawValue, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        DacWriteAsync(pin, rawValue, timeout, cancellationToken).GetAwaiter().GetResult();
    }

    /// <summary>
    /// Synchronously converts a voltage to a raw 12-bit DAC value and writes it to a VENTUNO Q MCU DAC channel.
    /// </summary>
    /// <param name="pin">The DAC logical pin: A0/DAC0 (14) or A1/DAC1 (15).</param>
    /// <param name="voltage">The requested output voltage in volts.</param>
    /// <param name="referenceVoltage">The nominal full-scale reference voltage in volts.</param>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    public void DacWriteVoltage(int pin, double voltage, double referenceVoltage = DacNominalReferenceVoltage, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        DacWriteVoltageAsync(pin, voltage, referenceVoltage, timeout, cancellationToken).GetAwaiter().GetResult();
    }

    /// <summary>
    /// Configures the VENTUNO Q MCU <c>Serial1</c> UART on D0/D1.
    /// </summary>
    /// <param name="baudRate">The baud rate (1..4,000,000).</param>
    /// <param name="dataBits">The data bits per character (5..8).</param>
    /// <param name="parity">The parity mode.</param>
    /// <param name="stopBits">The stop bits: <see cref="StopBits.One"/> or <see cref="StopBits.Two"/>.</param>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when any framing parameter is unsupported.</exception>
    public async Task UartConfigureAsync(
        int baudRate,
        int dataBits,
        Parity parity,
        StopBits stopBits,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        ValidateUartConfiguration(baudRate, dataBits, parity, stopBits);
        await CallTrueAsync(
            UartConfigureMethod,
            new object?[] { baudRate, dataBits, (int)parity, (int)stopBits },
            timeout,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Synchronously configures the VENTUNO Q MCU <c>Serial1</c> UART on D0/D1.
    /// </summary>
    /// <param name="baudRate">The baud rate (1..4,000,000).</param>
    /// <param name="dataBits">The data bits per character (5..8).</param>
    /// <param name="parity">The parity mode.</param>
    /// <param name="stopBits">The stop bits: <see cref="StopBits.One"/> or <see cref="StopBits.Two"/>.</param>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    public void UartConfigure(int baudRate, int dataBits, Parity parity, StopBits stopBits, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        UartConfigureAsync(baudRate, dataBits, parity, stopBits, timeout, cancellationToken).GetAwaiter().GetResult();
    }

    /// <summary>
    /// Writes bytes to the VENTUNO Q MCU <c>Serial1</c> UART, splitting payloads larger than 64 bytes into sequential calls.
    /// </summary>
    /// <param name="data">The bytes to write. An empty payload performs one write call with an empty payload.</param>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    /// <returns>The total number of bytes written.</returns>
    /// <exception cref="BridgeRpcException">Thrown when the router or sketch returns an application-level RPC error.</exception>
    /// <exception cref="BridgeProtocolException">Thrown when a reported byte count does not match the transmitted chunk.</exception>
    public async Task<int> UartWriteAsync(
        ReadOnlyMemory<byte> data,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        if (data.IsEmpty)
        {
            var empty = await Client.CallAsync(
                UartWriteMethod,
                new object?[] { Array.Empty<byte>() },
                timeout,
                cancellationToken).ConfigureAwait(false);
            var emptyWritten = empty.AsInt32();
            if (emptyWritten != 0)
            {
                throw new BridgeProtocolException(
                    $"Arduino {BoardName} companion method '{UartWriteMethod}' reported {emptyWritten} bytes written, expected 0 bytes for the empty payload.");
            }

            return 0;
        }

        var totalWritten = 0;
        for (var offset = 0; offset < data.Length; offset += UartMaxChunkBytes)
        {
            var chunkLength = Math.Min(UartMaxChunkBytes, data.Length - offset);
            var chunk = data.Slice(offset, chunkLength).ToArray();
            var result = await Client.CallAsync(
                UartWriteMethod,
                new object?[] { chunk },
                timeout,
                cancellationToken).ConfigureAwait(false);
            var written = result.AsInt32();
            if (written != chunkLength)
            {
                throw new BridgeProtocolException(
                    $"Arduino {BoardName} companion method '{UartWriteMethod}' reported {written} bytes written, expected {chunkLength} bytes at offset {offset}.");
            }

            totalWritten += written;
        }

        return totalWritten;
    }

    /// <summary>
    /// Synchronously writes bytes to the VENTUNO Q MCU <c>Serial1</c> UART.
    /// </summary>
    /// <param name="data">The bytes to write.</param>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    /// <returns>The total number of bytes written.</returns>
    public int UartWrite(ReadOnlyMemory<byte> data, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        return UartWriteAsync(data, timeout, cancellationToken).GetAwaiter().GetResult();
    }

    /// <summary>
    /// Reads up to <paramref name="length"/> currently available bytes from the VENTUNO Q MCU <c>Serial1</c> UART.
    /// The sketch is non-blocking: a call returns only bytes already buffered, so fewer than requested bytes may be returned.
    /// Requests larger than 64 bytes are split into sequential RPC chunks until the requested length is reached or the sketch has no more data.
    /// </summary>
    /// <param name="length">The maximum number of bytes to read; must not be negative.</param>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    /// <returns>The bytes available, up to <paramref name="length"/> bytes.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="length"/> is negative.</exception>
    public async Task<byte[]> UartReadAsync(
        int length,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        ValidateNonNegativeLocal(length, nameof(length), "MCU UART read length");

        if (length == 0)
        {
            var emptyResult = await Client.CallAsync(
                UartReadMethod,
                new object?[] { 0 },
                timeout,
                cancellationToken).ConfigureAwait(false);
            var emptyBytes = emptyResult.AsBytes();
            if (emptyBytes.Length != 0)
            {
                throw new BridgeProtocolException(
                    $"Arduino {BoardName} companion method '{UartReadMethod}' returned {emptyBytes.Length} bytes for a requested length of 0.");
            }

            return Array.Empty<byte>();
        }

        var received = new List<byte>(Math.Min(length, 256));
        while (received.Count < length)
        {
            var request = Math.Min(UartMaxChunkBytes, length - received.Count);
            var result = await Client.CallAsync(
                UartReadMethod,
                new object?[] { request },
                timeout,
                cancellationToken).ConfigureAwait(false);
            var chunk = result.AsBytes();
            if (chunk.Length > request)
            {
                throw new BridgeProtocolException(
                    $"Arduino {BoardName} companion method '{UartReadMethod}' returned {chunk.Length} bytes for a requested chunk of {request} bytes.");
            }

            if (chunk.Length == 0)
            {
                break;
            }

            received.AddRange(chunk);
            if (chunk.Length < request)
            {
                break;
            }
        }

        return received.ToArray();
    }

    /// <summary>
    /// Synchronously reads up to <paramref name="length"/> currently available bytes from the VENTUNO Q MCU <c>Serial1</c> UART.
    /// </summary>
    /// <param name="length">The maximum number of bytes to read.</param>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    /// <returns>The bytes available, up to <paramref name="length"/> bytes.</returns>
    public byte[] UartRead(int length, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        return UartReadAsync(length, timeout, cancellationToken).GetAwaiter().GetResult();
    }

    /// <summary>
    /// Queries the number of bytes currently buffered in the VENTUNO Q MCU <c>Serial1</c> UART receive buffer.
    /// </summary>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    /// <returns>The number of bytes available to read.</returns>
    public async Task<int> UartAvailableAsync(TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        var result = await Client.CallAsync(UartAvailableMethod, Array.Empty<object?>(), timeout, cancellationToken).ConfigureAwait(false);
        var available = result.AsInt32();
        if (available < 0)
        {
            throw new BridgeProtocolException(
                $"Arduino {BoardName} companion method '{UartAvailableMethod}' returned negative byte count {available}.");
        }

        return available;
    }

    /// <summary>
    /// Synchronously queries the number of bytes currently buffered in the VENTUNO Q MCU <c>Serial1</c> UART receive buffer.
    /// </summary>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    /// <returns>The number of bytes available to read.</returns>
    public int UartAvailable(TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        return UartAvailableAsync(timeout, cancellationToken).GetAwaiter().GetResult();
    }

    /// <summary>
    /// Discards buffered data from the VENTUNO Q MCU <c>Serial1</c> UART receive buffer.
    /// </summary>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    public async Task UartClearAsync(TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        await CallTrueAsync(UartClearMethod, Array.Empty<object?>(), timeout, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Synchronously discards buffered data from the VENTUNO Q MCU <c>Serial1</c> UART receive buffer.
    /// </summary>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    public void UartClear(TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        UartClearAsync(timeout, cancellationToken).GetAwaiter().GetResult();
    }

    /// <summary>
    /// Releases the VENTUNO Q MCU <c>Serial1</c> UART.
    /// </summary>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    public async Task UartCloseAsync(TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        await CallTrueAsync(UartCloseMethod, Array.Empty<object?>(), timeout, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Synchronously releases the VENTUNO Q MCU <c>Serial1</c> UART.
    /// </summary>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    public void UartClose(TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        UartCloseAsync(timeout, cancellationToken).GetAwaiter().GetResult();
    }

    /// <summary>
    /// Sets the logical on/off state of one of the four active-low MCU RGB LEDs.
    /// </summary>
    /// <param name="ledIndex">The zero-based LED group index (0..3, corresponding to LED1..LED4).</param>
    /// <param name="channel">The color channel: 0 = red, 1 = green, 2 = blue.</param>
    /// <param name="on"><c>true</c> to illuminate the LED (active-low driven); <c>false</c> to turn it off.</param>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when the LED index or channel is outside the supported range.</exception>
    public async Task McLedWriteAsync(
        int ledIndex,
        int channel,
        bool on,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        ValidateMcLedIndex(ledIndex, nameof(ledIndex));
        ValidateMcLedChannel(channel, nameof(channel));
        await CallTrueAsync(McLedWriteMethod, new object?[] { ledIndex, channel, on }, timeout, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Synchronously sets the logical on/off state of one of the four active-low MCU RGB LEDs.
    /// </summary>
    /// <param name="ledIndex">The zero-based LED group index (0..3, corresponding to LED1..LED4).</param>
    /// <param name="channel">The color channel: 0 = red, 1 = green, 2 = blue.</param>
    /// <param name="on"><c>true</c> to illuminate the LED (active-low driven); <c>false</c> to turn it off.</param>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    public void McLedWrite(int ledIndex, int channel, bool on, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        McLedWriteAsync(ledIndex, channel, on, timeout, cancellationToken).GetAwaiter().GetResult();
    }

    /// <summary>
    /// Configures the grayscale depth of the onboard LED matrix. Must be called after <see cref="ArduinoBridgeCompanion{TPinMode}.MatrixBeginAsync"/>.
    /// </summary>
    /// <param name="bits">The grayscale depth in bits (1..3; 3 bits provides 8 gray levels).</param>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="bits"/> is outside 1..3.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the matrix has not been begun successfully on this wrapper.</exception>
    public async Task MatrixGrayscaleConfigureAsync(
        int bits,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        if (bits < 1 || bits > MatrixGrayscaleMaxBits)
        {
            throw new ArgumentOutOfRangeException(
                nameof(bits),
                bits,
                $"LED matrix grayscale bits must be in the range 1..{MatrixGrayscaleMaxBits} (up to 8 gray levels).");
        }

        EnsureMatrixBegun("MatrixGrayscaleConfigureAsync");
        try
        {
            await CallTrueAsync(MatrixGrayscaleBitsMethod, new object?[] { bits }, timeout, cancellationToken).ConfigureAwait(false);
            _grayscaleBits = bits;
        }
        catch (BridgeRpcException ex) when (ex.Code == MatrixErrorCode)
        {
            ResetMatrixBegun();
            throw;
        }
    }

    /// <summary>
    /// Synchronously configures the grayscale depth of the onboard LED matrix.
    /// </summary>
    /// <param name="bits">The grayscale depth in bits (1..3).</param>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    public void MatrixGrayscaleConfigure(int bits, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        MatrixGrayscaleConfigureAsync(bits, timeout, cancellationToken).GetAwaiter().GetResult();
    }

    /// <summary>
    /// Writes a 104-byte grayscale frame (8 x 13 pixels, one byte per pixel) to the onboard LED matrix.
    /// The matrix must be begun and configured with <see cref="MatrixGrayscaleConfigureAsync"/> first.
    /// </summary>
    /// <param name="frame">The grayscale frame; must be exactly 104 bytes with each value within the configured bit depth.</param>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    /// <exception cref="ArgumentException">Thrown when the frame is not 104 bytes or contains a value above the configured grayscale maximum.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the matrix is not begun or grayscale depth has not been configured.</exception>
    public async Task MatrixGrayscaleFrameAsync(
        ReadOnlyMemory<byte> frame,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        if (frame.Length != MatrixGrayscaleFrameBytes)
        {
            throw new ArgumentException(
                $"LED matrix grayscale frame must be exactly {MatrixGrayscaleFrameBytes} bytes; received {frame.Length} bytes.",
                nameof(frame));
        }

        EnsureMatrixBegun("MatrixGrayscaleFrameAsync");
        if (_grayscaleBits == 0)
        {
            throw new InvalidOperationException(
                $"LED matrix grayscale depth has not been configured for this companion wrapper; call {nameof(MatrixGrayscaleConfigureAsync)} successfully before {nameof(MatrixGrayscaleFrameAsync)}.");
        }

        var maxLevel = (1 << _grayscaleBits) - 1;
        for (var i = 0; i < frame.Length; i++)
        {
            if (frame.Span[i] > maxLevel)
            {
                throw new ArgumentException(
                    $"LED matrix grayscale frame pixel at index {i} has value {frame.Span[i]}, which exceeds the configured {_grayscaleBits}-bit maximum of {maxLevel}.",
                    nameof(frame));
            }
        }

        var frameBytes = frame.ToArray();
        try
        {
            await CallTrueAsync(MatrixGrayscaleFrameMethod, new object?[] { frameBytes }, timeout, cancellationToken).ConfigureAwait(false);
        }
        catch (BridgeRpcException ex) when (ex.Code == MatrixErrorCode)
        {
            ResetMatrixBegun();
            throw;
        }
    }

    /// <summary>
    /// Synchronously writes a 104-byte grayscale frame to the onboard LED matrix.
    /// </summary>
    /// <param name="frame">The grayscale frame; must be exactly 104 bytes.</param>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    public void MatrixGrayscaleFrame(ReadOnlyMemory<byte> frame, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        MatrixGrayscaleFrameAsync(frame, timeout, cancellationToken).GetAwaiter().GetResult();
    }

    /// <summary>
    /// Clears the onboard LED matrix while in grayscale mode by writing an all-zero 104-byte grayscale frame.
    /// </summary>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the matrix is not begun or grayscale depth has not been configured.</exception>
    public async Task MatrixGrayscaleClearAsync(TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        EnsureMatrixBegun("MatrixGrayscaleClearAsync");
        if (_grayscaleBits == 0)
        {
            throw new InvalidOperationException(
                $"LED matrix grayscale depth has not been configured for this companion wrapper; call {nameof(MatrixGrayscaleConfigureAsync)} successfully before {nameof(MatrixGrayscaleClearAsync)}.");
        }

        try
        {
            await CallTrueAsync(
                MatrixGrayscaleFrameMethod,
                new object?[] { new byte[MatrixGrayscaleFrameBytes] },
                timeout,
                cancellationToken).ConfigureAwait(false);
        }
        catch (BridgeRpcException ex) when (ex.Code == MatrixErrorCode)
        {
            ResetMatrixBegun();
            throw;
        }
    }

    /// <summary>
    /// Synchronously clears the onboard LED matrix while in grayscale mode.
    /// </summary>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    public void MatrixGrayscaleClear(TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        MatrixGrayscaleClearAsync(timeout, cancellationToken).GetAwaiter().GetResult();
    }

    private async Task CallTrueAsync(
        string method,
        object?[] parameters,
        TimeSpan? timeout,
        CancellationToken cancellationToken)
    {
        var result = await Client.CallAsync(method, parameters, timeout, cancellationToken).ConfigureAwait(false);
        if (!result.AsBoolean())
        {
            throw new BridgeProtocolException($"Arduino {BoardName} companion method '{method}' returned false instead of true.");
        }
    }

    private void EnsureMatrixBegun(string operation)
    {
        if (!IsMatrixBegun)
        {
            throw new InvalidOperationException(
                $"LED matrix has not been begun for this companion wrapper; call {nameof(MatrixBeginAsync)} successfully before {operation}.");
        }
    }

    private static void ValidateDacPin(int pin)
    {
        if (pin != Dac0LogicalPin && pin != Dac1LogicalPin)
        {
            throw new ArgumentOutOfRangeException(
                nameof(pin),
                pin,
                "VENTUNO Q DAC pins are A0/DAC0 (logical pin 14) and A1/DAC1 (logical pin 15).");
        }
    }

    private static void ValidateDacRawValue(int rawValue)
    {
        if (rawValue < 0 || rawValue > DacMaxRawValue)
        {
            throw new ArgumentOutOfRangeException(
                nameof(rawValue),
                rawValue,
                $"VENTUNO Q DAC raw value must be in the range 0..{DacMaxRawValue} (12-bit).");
        }
    }

    private static void ValidateReferenceVoltage(double referenceVoltage)
    {
        if (double.IsNaN(referenceVoltage) || double.IsInfinity(referenceVoltage) || referenceVoltage <= 0d)
        {
            throw new ArgumentOutOfRangeException(
                nameof(referenceVoltage),
                referenceVoltage,
                "DAC reference voltage must be a positive finite value.");
        }
    }

    private static void ValidateUartConfiguration(int baudRate, int dataBits, Parity parity, StopBits stopBits)
    {
        if (baudRate <= 0 || baudRate > UartMaxBaudRate)
        {
            throw new ArgumentOutOfRangeException(
                nameof(baudRate),
                baudRate,
                $"VENTUNO Q MCU UART baud rate must be in the range 1..{UartMaxBaudRate}.");
        }

        if (dataBits < 5 || dataBits > 8)
        {
            throw new ArgumentOutOfRangeException(
                nameof(dataBits),
                dataBits,
                "VENTUNO Q MCU UART data bits must be in the range 5..8.");
        }

        if (!Enum.IsDefined(typeof(Parity), parity))
        {
            throw new ArgumentOutOfRangeException(nameof(parity), parity, "MCU UART parity must be None, Odd, or Even.");
        }

        if (stopBits != StopBits.One && stopBits != StopBits.Two)
        {
            throw new ArgumentOutOfRangeException(
                nameof(stopBits),
                stopBits,
                "VENTUNO Q MCU UART stop bits must be StopBits.One or StopBits.Two.");
        }
    }

    private static void ValidateMcLedIndex(int ledIndex, string paramName)
    {
        if (ledIndex < 0 || ledIndex >= McRgbLedCount)
        {
            throw new ArgumentOutOfRangeException(
                paramName,
                ledIndex,
                $"VENTUNO Q MCU RGB LED index must be in the range 0..{McRgbLedCount - 1} (LED1..LED4).");
        }
    }

    private static void ValidateMcLedChannel(int channel, string paramName)
    {
        if (channel < 0 || channel >= McRgbLedChannelsPerGroup)
        {
            throw new ArgumentOutOfRangeException(
                paramName,
                channel,
                $"VENTUNO Q MCU RGB LED channel must be 0 (red), 1 (green), or 2 (blue).");
        }
    }

    private static void ValidateNonNegativeLocal(int value, string paramName, string description)
    {
        if (value < 0)
        {
            throw new ArgumentOutOfRangeException(paramName, value, $"{description} must not be negative.");
        }
    }
}
