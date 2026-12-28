using System;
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
public sealed class ArduinoVentunoQCompanion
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

    private const int MaxDigitalPin = 21;
    private const int MinAnalogPin = 14;
    private const int MaxAnalogPin = 19;
    private const int MaxPwmDuty = 255;
    private const int MaxI2cAddress = 127;
    private volatile bool _matrixBegun;

    /// <summary>
    /// Initializes a new instance of the <see cref="ArduinoVentunoQCompanion"/> class.
    /// </summary>
    /// <param name="client">The Arduino Router RPC client used to reach the companion sketch.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="client"/> is <c>null</c>.</exception>
    public ArduinoVentunoQCompanion(ArduinoRouterClient client)
    {
        Client = client ?? throw new ArgumentNullException(nameof(client));
    }

    /// <summary>
    /// Gets the underlying Arduino Router RPC client.
    /// </summary>
    public ArduinoRouterClient Client { get; }

    /// <summary>
    /// Queries the companion sketch protocol version and verifies that it matches <see cref="ProtocolVersion"/>.
    /// </summary>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    /// <returns>The verified protocol version string (<see cref="ProtocolVersion"/>).</returns>
    /// <exception cref="BridgeRpcException">Thrown when the router or sketch returns an application-level RPC error.</exception>
    /// <exception cref="BridgeProtocolException">Thrown when the result is not a string or does not match <see cref="ProtocolVersion"/>.</exception>
    public async Task<string> InfoAsync(TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        var result = await Client.CallAsync(InfoMethod, Array.Empty<object?>(), timeout, cancellationToken).ConfigureAwait(false);
        var version = result.AsString();
        if (!string.Equals(version, ProtocolVersion, StringComparison.Ordinal))
        {
            throw new BridgeProtocolException(
                $"Arduino VENTUNO Q companion method '{InfoMethod}' returned protocol version '{version}', expected '{ProtocolVersion}'.");
        }

        return version;
    }

    /// <summary>
    /// Configures a digital header pin direction and pull mode.
    /// </summary>
    /// <param name="pin">The logical header pin (0..21, where 14..19 are A0..A5).</param>
    /// <param name="mode">The pin mode to apply.</param>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="pin"/> is outside 0..21.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="mode"/> is not a defined <see cref="ArduinoVentunoQPinMode"/> value.</exception>
    /// <exception cref="BridgeRpcException">Thrown when the router or sketch returns an application-level RPC error.</exception>
    /// <exception cref="BridgeProtocolException">Thrown when the sketch result is not <c>true</c>.</exception>
    public async Task DigitalConfigureAsync(
        int pin,
        ArduinoVentunoQPinMode mode,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        ValidateDigitalPin(pin);
        ValidatePinMode(mode);
        await CallExpectingTrueAsync(DigitalConfigureMethod, new object?[] { pin, (int)mode }, timeout, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Writes a digital output state to a header pin.
    /// </summary>
    /// <param name="pin">The logical header pin (0..21).</param>
    /// <param name="state"><c>true</c> for HIGH; <c>false</c> for LOW.</param>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="pin"/> is outside 0..21.</exception>
    /// <exception cref="BridgeRpcException">Thrown when the router or sketch returns an application-level RPC error.</exception>
    /// <exception cref="BridgeProtocolException">Thrown when the sketch result is not <c>true</c>.</exception>
    public async Task DigitalWriteAsync(
        int pin,
        bool state,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        ValidateDigitalPin(pin);
        await CallExpectingTrueAsync(DigitalWriteMethod, new object?[] { pin, state }, timeout, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Reads a digital header pin state.
    /// </summary>
    /// <param name="pin">The logical header pin (0..21).</param>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    /// <returns><c>true</c> when the pin reads HIGH; <c>false</c> when it reads LOW.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="pin"/> is outside 0..21.</exception>
    /// <exception cref="BridgeRpcException">Thrown when the router or sketch returns an application-level RPC error.</exception>
    /// <exception cref="BridgeProtocolException">Thrown when the sketch result is not a boolean.</exception>
    public async Task<bool> DigitalReadAsync(
        int pin,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        ValidateDigitalPin(pin);
        var result = await Client.CallAsync(DigitalReadMethod, new object?[] { pin }, timeout, cancellationToken).ConfigureAwait(false);
        return result.AsBoolean();
    }

    /// <summary>
    /// Reads a raw 12-bit analog value from a logical analog pin.
    /// </summary>
    /// <param name="pin">The logical analog pin (14..19, corresponding to A0..A5).</param>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    /// <returns>The raw 12-bit ADC reading (0..4095).</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="pin"/> is outside 14..19.</exception>
    /// <exception cref="BridgeRpcException">Thrown when the router or sketch returns an application-level RPC error.</exception>
    /// <exception cref="BridgeProtocolException">Thrown when the sketch result is not an integer.</exception>
    public async Task<int> AnalogReadAsync(
        int pin,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        ValidateAnalogPin(pin);
        var result = await Client.CallAsync(AnalogReadMethod, new object?[] { pin }, timeout, cancellationToken).ConfigureAwait(false);
        return result.AsInt32();
    }

    /// <summary>
    /// Writes an 8-bit PWM duty cycle to a PWM-capable header pin.
    /// </summary>
    /// <param name="pin">The logical header pin (0..21). PWM capability is validated by the sketch.</param>
    /// <param name="duty">The PWM duty cycle (0..255).</param>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="pin"/> is outside 0..21 or <paramref name="duty"/> is outside 0..255.</exception>
    /// <exception cref="BridgeRpcException">Thrown when the router or sketch returns an application-level RPC error.</exception>
    /// <exception cref="BridgeProtocolException">Thrown when the sketch result is <c>false</c> or not a boolean.</exception>
    public async Task PwmWriteAsync(
        int pin,
        int duty,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        ValidateDigitalPin(pin);
        ValidatePwmDuty(duty);
        await CallExpectingTrueAsync(PwmWriteMethod, new object?[] { pin, duty }, timeout, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Configures the SPI bus speed and clock mode.
    /// </summary>
    /// <param name="bus">The SPI bus number. Bus support is validated by the sketch (only bus 0 is supported).</param>
    /// <param name="mode">The SPI clock mode (Mode0..Mode3).</param>
    /// <param name="speedHz">The SPI clock speed in hertz; must be greater than zero.</param>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="mode"/> is outside Mode0..Mode3 or <paramref name="speedHz"/> is not greater than zero.</exception>
    /// <exception cref="BridgeRpcException">Thrown when the router or sketch returns an application-level RPC error (for example 1007 for an unsupported bus).</exception>
    /// <exception cref="BridgeProtocolException">Thrown when the sketch result is <c>false</c> or not a boolean.</exception>
    public async Task SpiConfigureAsync(
        int bus,
        SpiClockConfiguration.Mode mode,
        int speedHz,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        ValidateSpiMode(mode);
        ValidateSpeedHz(speedHz, nameof(speedHz), "SPI");
        await CallExpectingTrueAsync(
            SpiConfigureMethod,
            new object?[] { bus, (int)mode, speedHz },
            timeout,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Performs a full-duplex SPI transfer, automatically splitting payloads larger than 64 bytes into sequential calls.
    /// </summary>
    /// <param name="bus">The SPI bus number. Bus support is validated by the sketch; it is not rejected locally.</param>
    /// <param name="tx">The bytes to transmit. An empty payload still sends one transfer call with an empty binary value so the sketch can validate bus and configuration.</param>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    /// <returns>The received bytes, concatenated across all chunks.</returns>
    /// <exception cref="BridgeRpcException">Thrown when the router or sketch returns an application-level RPC error.</exception>
    /// <exception cref="BridgeProtocolException">Thrown when a sketch result is not binary or a returned chunk length differs from the transmitted chunk length, including a non-empty response to an empty transfer.</exception>
    public async Task<byte[]> SpiTransferAsync(
        int bus,
        ReadOnlyMemory<byte> tx,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        if (tx.IsEmpty)
        {
            var rawEmpty = await Client.CallAsync(
                SpiTransferMethod,
                new object?[] { bus, Array.Empty<byte>() },
                timeout,
                cancellationToken).ConfigureAwait(false);
            var emptyRx = rawEmpty.AsBytes();
            if (emptyRx.Length != 0)
            {
                throw new BridgeProtocolException(
                    $"Arduino VENTUNO Q companion method '{SpiTransferMethod}' returned {emptyRx.Length} bytes, expected 0 bytes for the transmitted chunk at offset 0.");
            }

            return Array.Empty<byte>();
        }

        var result = new byte[tx.Length];
        for (var offset = 0; offset < tx.Length; offset += MaxTransferBytes)
        {
            var chunkLength = Math.Min(MaxTransferBytes, tx.Length - offset);
            var chunk = tx.Slice(offset, chunkLength).ToArray();
            var raw = await Client.CallAsync(
                SpiTransferMethod,
                new object?[] { bus, chunk },
                timeout,
                cancellationToken).ConfigureAwait(false);
            var rx = raw.AsBytes();
            if (rx.Length != chunkLength)
            {
                throw new BridgeProtocolException(
                    $"Arduino VENTUNO Q companion method '{SpiTransferMethod}' returned {rx.Length} bytes, expected {chunkLength} bytes for the transmitted chunk at offset {offset}.");
            }

            Buffer.BlockCopy(rx, 0, result, offset, chunkLength);
        }

        return result;
    }

    /// <summary>
    /// Configures an I2C bus clock speed.
    /// </summary>
    /// <param name="bus">The I2C bus number. Bus support is validated by the sketch.</param>
    /// <param name="speedHz">The I2C clock speed in hertz; must be greater than zero.</param>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="speedHz"/> is not greater than zero.</exception>
    /// <exception cref="BridgeRpcException">Thrown when the router or sketch returns an application-level RPC error (for example 1007 for an unsupported bus).</exception>
    /// <exception cref="BridgeProtocolException">Thrown when the sketch result is <c>false</c> or not a boolean.</exception>
    public async Task I2cConfigureAsync(
        int bus,
        int speedHz,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        ValidateSpeedHz(speedHz, nameof(speedHz), "I2C");
        await CallExpectingTrueAsync(
            I2cConfigureMethod,
            new object?[] { bus, speedHz },
            timeout,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Writes data to a 7-bit I2C target address, automatically splitting payloads larger than 64 bytes into sequential calls.
    /// </summary>
    /// <param name="bus">The I2C bus number. Bus support is validated by the sketch.</param>
    /// <param name="address">The 7-bit I2C target address (0..127).</param>
    /// <param name="data">The bytes to write. An empty payload still sends one write call with an empty binary value, which must report 0 bytes written.</param>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    /// <returns>The sum of the validated byte counts reported by the sketch across all chunks.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="address"/> is outside 0..127.</exception>
    /// <exception cref="BridgeRpcException">Thrown when the router or sketch returns an application-level RPC error.</exception>
    /// <exception cref="BridgeProtocolException">Thrown when a sketch result is not an integer or a reported byte count does not match the transmitted chunk length (or is not 0 for an empty payload).</exception>
    public async Task<int> I2cWriteAsync(
        int bus,
        byte address,
        ReadOnlyMemory<byte> data,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        ValidateI2cAddress(address);
        return await WriteI2cChunksAsync(bus, address, data, timeout, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Reads data from a 7-bit I2C target address, automatically splitting lengths larger than 64 bytes into sequential calls.
    /// </summary>
    /// <param name="bus">The I2C bus number. Bus support is validated by the sketch.</param>
    /// <param name="address">The 7-bit I2C target address (0..127).</param>
    /// <param name="length">The number of bytes to read; must not be negative. Zero still performs one read call with length 0.</param>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    /// <returns>The received bytes, concatenated across all chunks.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="address"/> is outside 0..127 or <paramref name="length"/> is negative.</exception>
    /// <exception cref="BridgeRpcException">Thrown when the router or sketch returns an application-level RPC error.</exception>
    /// <exception cref="BridgeProtocolException">Thrown when a sketch result is not binary or a returned chunk length differs from the requested chunk length.</exception>
    public async Task<byte[]> I2cReadAsync(
        int bus,
        byte address,
        int length,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        ValidateI2cAddress(address);
        ValidateNonNegative(length, nameof(length), "I2C read length");
        return await ReadI2cChunksAsync(bus, address, length, timeout, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Writes to and then reads from a 7-bit I2C target address.
    /// </summary>
    /// <param name="bus">The I2C bus number. Bus support is validated by the sketch.</param>
    /// <param name="address">The 7-bit I2C target address (0..127).</param>
    /// <param name="writeData">The bytes to write before reading.</param>
    /// <param name="readLength">The number of bytes to read; must not be negative.</param>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    /// <returns>The bytes read from the target, concatenated across all read chunks.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="address"/> is outside 0..127 or <paramref name="readLength"/> is negative.</exception>
    /// <exception cref="BridgeRpcException">Thrown when the router or sketch returns an application-level RPC error.</exception>
    /// <exception cref="BridgeProtocolException">Thrown when a sketch result is not binary, a returned read chunk length differs from the requested chunk length, or a write result in the split path does not match the transmitted chunk length.</exception>
    /// <remarks>
    /// <para>
    /// When <paramref name="writeData"/> is at most 64 bytes and <paramref name="readLength"/> is at most 64 bytes,
    /// a single <c>meadow/ventunoq/v1/i2c/exchange</c> call is issued. If either exceeds 64 bytes, the envelope
    /// cannot fit the sketch request/response limits, so the operation is split into one or more
    /// <c>meadow/ventunoq/v1/i2c/write</c> calls (up to 64 bytes each, each using a stop condition) followed by one
    /// or more <c>meadow/ventunoq/v1/i2c/read</c> calls (up to 64 bytes each). An empty write payload in the split
    /// path emits no write calls. If the split path has a read length of zero, only the write chunks are sent
    /// and an empty array is returned without issuing an <c>i2c/read</c> call.
    /// </para>
    /// <para>
    /// <b>Chunking caveat:</b> the split path is not equivalent to a single repeated-start exchange. Each write
    /// chunk ends the transaction with a stop condition, and the reads occur in separate transactions afterward.
    /// On MCU cores where the sketch's stop-bit flag is honored this may be observable by the target device;
    /// devices that require an atomic repeated-start write-then-read must keep both payloads within 64 bytes.
    /// </para>
    /// </remarks>
    public async Task<byte[]> I2cExchangeAsync(
        int bus,
        byte address,
        ReadOnlyMemory<byte> writeData,
        int readLength,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        ValidateI2cAddress(address);
        ValidateNonNegative(readLength, nameof(readLength), "I2C exchange read length");

        if (writeData.Length <= MaxTransferBytes && readLength <= MaxTransferBytes)
        {
            var writeBytes = writeData.ToArray();
            var raw = await Client.CallAsync(
                I2cExchangeMethod,
                new object?[] { bus, (int)address, writeBytes, readLength },
                timeout,
                cancellationToken).ConfigureAwait(false);
            var rx = raw.AsBytes();
            if (rx.Length != readLength)
            {
                throw new BridgeProtocolException(
                    $"Arduino VENTUNO Q companion method '{I2cExchangeMethod}' returned {rx.Length} bytes, expected {readLength} bytes.");
            }

            return rx;
        }

        if (!writeData.IsEmpty)
        {
            await WriteI2cChunksAsync(bus, address, writeData, timeout, cancellationToken).ConfigureAwait(false);
        }

        if (readLength == 0)
        {
            return Array.Empty<byte>();
        }

        return await ReadI2cChunksAsync(bus, address, readLength, timeout, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Initializes the onboard 8 x 13 LED matrix and marks the wrapper's local matrix session as begun.
    /// </summary>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    /// <exception cref="BridgeRpcException">Thrown when the router or sketch returns an application-level RPC error.</exception>
    /// <exception cref="BridgeProtocolException">Thrown when the sketch result is <c>false</c> or not a boolean.</exception>
    public async Task MatrixBeginAsync(TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        await CallExpectingTrueAsync(MatrixBeginMethod, Array.Empty<object?>(), timeout, cancellationToken).ConfigureAwait(false);
        _matrixBegun = true;
    }

    /// <summary>
    /// Writes a packed 13-byte frame to the onboard LED matrix.
    /// </summary>
    /// <param name="frame">The packed LED frame; must be exactly <see cref="LedMatrixFrameBytes"/> (13) bytes.</param>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="frame"/> is not exactly 13 bytes long.</exception>
    /// <exception cref="InvalidOperationException">Thrown when <see cref="MatrixBeginAsync"/> has not completed successfully for this wrapper instance.</exception>
    /// <exception cref="BridgeRpcException">Thrown when the router or sketch returns an application-level RPC error (including sketch error <c>1006</c> if the sketch's matrix state is not begun).</exception>
    /// <exception cref="BridgeProtocolException">Thrown when the sketch result is <c>false</c> or not a boolean.</exception>
    public async Task MatrixFrameAsync(
        ReadOnlyMemory<byte> frame,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        if (frame.Length != LedMatrixFrameBytes)
        {
            throw new ArgumentException(
                $"LED matrix frame must be exactly {LedMatrixFrameBytes} bytes; received {frame.Length} bytes.",
                nameof(frame));
        }

        EnsureMatrixBegun(nameof(MatrixFrameAsync));
        var frameBytes = frame.ToArray();
        try
        {
            await CallExpectingTrueAsync(MatrixFrameMethod, new object?[] { frameBytes }, timeout, cancellationToken).ConfigureAwait(false);
        }
        catch (BridgeRpcException ex) when (ex.Code == MatrixErrorCode)
        {
            _matrixBegun = false;
            throw;
        }
    }

    /// <summary>
    /// Clears the onboard LED matrix with an all-zero frame.
    /// </summary>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    /// <exception cref="InvalidOperationException">Thrown when <see cref="MatrixBeginAsync"/> has not completed successfully for this wrapper instance.</exception>
    /// <exception cref="BridgeRpcException">Thrown when the router or sketch returns an application-level RPC error (including sketch error <c>1006</c> if the sketch's matrix state is not begun).</exception>
    /// <exception cref="BridgeProtocolException">Thrown when the sketch result is <c>false</c> or not a boolean.</exception>
    public async Task MatrixClearAsync(TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        EnsureMatrixBegun(nameof(MatrixClearAsync));
        try
        {
            await CallExpectingTrueAsync(MatrixClearMethod, Array.Empty<object?>(), timeout, cancellationToken).ConfigureAwait(false);
        }
        catch (BridgeRpcException ex) when (ex.Code == MatrixErrorCode)
        {
            _matrixBegun = false;
            throw;
        }
    }

    /// <summary>
    /// Shuts down the onboard LED matrix and clears the wrapper's local matrix session state.
    /// </summary>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    /// <exception cref="BridgeRpcException">Thrown when the router or sketch returns an application-level RPC error.</exception>
    /// <exception cref="BridgeProtocolException">Thrown when the sketch result is <c>false</c> or not a boolean.</exception>
    public async Task MatrixEndAsync(TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        await CallExpectingTrueAsync(MatrixEndMethod, Array.Empty<object?>(), timeout, cancellationToken).ConfigureAwait(false);
        _matrixBegun = false;
    }

    private void EnsureMatrixBegun(string operation)
    {
        if (!_matrixBegun)
        {
            throw new InvalidOperationException(
                $"LED matrix has not been begun for this companion wrapper; call {nameof(MatrixBeginAsync)} successfully before {operation}.");
        }
    }

    /// <summary>
    /// Synchronously queries the companion protocol version and verifies it matches <see cref="ProtocolVersion"/>.
    /// </summary>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    /// <returns>The verified protocol version string (<see cref="ProtocolVersion"/>).</returns>
    public string Info(TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        return InfoAsync(timeout, cancellationToken).GetAwaiter().GetResult();
    }

    /// <summary>
    /// Synchronously configures a digital header pin direction and pull mode.
    /// </summary>
    /// <param name="pin">The logical header pin (0..21).</param>
    /// <param name="mode">The pin mode to apply.</param>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    public void DigitalConfigure(int pin, ArduinoVentunoQPinMode mode, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        DigitalConfigureAsync(pin, mode, timeout, cancellationToken).GetAwaiter().GetResult();
    }

    /// <summary>
    /// Synchronously writes a digital output state to a header pin.
    /// </summary>
    /// <param name="pin">The logical header pin (0..21).</param>
    /// <param name="state"><c>true</c> for HIGH; <c>false</c> for LOW.</param>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    public void DigitalWrite(int pin, bool state, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        DigitalWriteAsync(pin, state, timeout, cancellationToken).GetAwaiter().GetResult();
    }

    /// <summary>
    /// Synchronously reads a digital header pin state.
    /// </summary>
    /// <param name="pin">The logical header pin (0..21).</param>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    /// <returns><c>true</c> when the pin reads HIGH; <c>false</c> when it reads LOW.</returns>
    public bool DigitalRead(int pin, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        return DigitalReadAsync(pin, timeout, cancellationToken).GetAwaiter().GetResult();
    }

    /// <summary>
    /// Synchronously reads a raw 12-bit analog value from a logical analog pin.
    /// </summary>
    /// <param name="pin">The logical analog pin (14..19, corresponding to A0..A5).</param>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    /// <returns>The raw 12-bit ADC reading (0..4095).</returns>
    public int AnalogRead(int pin, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        return AnalogReadAsync(pin, timeout, cancellationToken).GetAwaiter().GetResult();
    }

    /// <summary>
    /// Synchronously writes an 8-bit PWM duty cycle to a PWM-capable header pin.
    /// </summary>
    /// <param name="pin">The logical header pin (0..21).</param>
    /// <param name="duty">The PWM duty cycle (0..255).</param>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    public void PwmWrite(int pin, int duty, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        PwmWriteAsync(pin, duty, timeout, cancellationToken).GetAwaiter().GetResult();
    }

    /// <summary>
    /// Synchronously configures the SPI bus speed and clock mode.
    /// </summary>
    /// <param name="bus">The SPI bus number.</param>
    /// <param name="mode">The SPI clock mode (Mode0..Mode3).</param>
    /// <param name="speedHz">The SPI clock speed in hertz; must be greater than zero.</param>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    public void SpiConfigure(int bus, SpiClockConfiguration.Mode mode, int speedHz, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        SpiConfigureAsync(bus, mode, speedHz, timeout, cancellationToken).GetAwaiter().GetResult();
    }

    /// <summary>
    /// Synchronously performs a full-duplex SPI transfer, splitting payloads larger than 64 bytes into sequential calls.
    /// </summary>
    /// <param name="bus">The SPI bus number.</param>
    /// <param name="tx">The bytes to transmit. An empty payload still sends one transfer call with an empty binary value so the sketch can validate bus and configuration.</param>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    /// <returns>The received bytes, concatenated across all chunks.</returns>
    public byte[] SpiTransfer(int bus, ReadOnlyMemory<byte> tx, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        return SpiTransferAsync(bus, tx, timeout, cancellationToken).GetAwaiter().GetResult();
    }

    /// <summary>
    /// Synchronously configures an I2C bus clock speed.
    /// </summary>
    /// <param name="bus">The I2C bus number.</param>
    /// <param name="speedHz">The I2C clock speed in hertz; must be greater than zero.</param>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    public void I2cConfigure(int bus, int speedHz, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        I2cConfigureAsync(bus, speedHz, timeout, cancellationToken).GetAwaiter().GetResult();
    }

    /// <summary>
    /// Synchronously writes data to a 7-bit I2C target address, splitting payloads larger than 64 bytes into sequential calls.
    /// </summary>
    /// <param name="bus">The I2C bus number.</param>
    /// <param name="address">The 7-bit I2C target address (0..127).</param>
    /// <param name="data">The bytes to write. An empty payload still sends one write call with an empty binary value, which must report 0 bytes written.</param>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    /// <returns>The sum of the validated byte counts reported by the sketch across all chunks.</returns>
    public int I2cWrite(int bus, byte address, ReadOnlyMemory<byte> data, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        return I2cWriteAsync(bus, address, data, timeout, cancellationToken).GetAwaiter().GetResult();
    }

    /// <summary>
    /// Synchronously reads data from a 7-bit I2C target address, splitting lengths larger than 64 bytes into sequential calls.
    /// </summary>
    /// <param name="bus">The I2C bus number.</param>
    /// <param name="address">The 7-bit I2C target address (0..127).</param>
    /// <param name="length">The number of bytes to read; must not be negative.</param>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    /// <returns>The received bytes, concatenated across all chunks.</returns>
    public byte[] I2cRead(int bus, byte address, int length, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        return I2cReadAsync(bus, address, length, timeout, cancellationToken).GetAwaiter().GetResult();
    }

    /// <summary>
    /// Synchronously writes to and then reads from a 7-bit I2C target address.
    /// </summary>
    /// <param name="bus">The I2C bus number.</param>
    /// <param name="address">The 7-bit I2C target address (0..127).</param>
    /// <param name="writeData">The bytes to write before reading.</param>
    /// <param name="readLength">The number of bytes to read; must not be negative.</param>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    /// <returns>The bytes read from the target, concatenated across all read chunks.</returns>
    /// <remarks>
    /// Payloads that fit within 64 bytes for both write and read use a single <c>i2c/exchange</c> call;
    /// larger exchanges fall back to sequential chunked <c>i2c/write</c> and <c>i2c/read</c> calls as described
    /// on <see cref="I2cExchangeAsync"/>.
    /// </remarks>
    public byte[] I2cExchange(int bus, byte address, ReadOnlyMemory<byte> writeData, int readLength, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        return I2cExchangeAsync(bus, address, writeData, readLength, timeout, cancellationToken).GetAwaiter().GetResult();
    }

    /// <summary>
    /// Synchronously initializes the onboard LED matrix.
    /// </summary>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    public void MatrixBegin(TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        MatrixBeginAsync(timeout, cancellationToken).GetAwaiter().GetResult();
    }

    /// <summary>
    /// Synchronously writes a packed 13-byte frame to the onboard LED matrix.
    /// </summary>
    /// <param name="frame">The packed LED frame; must be exactly <see cref="LedMatrixFrameBytes"/> (13) bytes.</param>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    public void MatrixFrame(ReadOnlyMemory<byte> frame, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        MatrixFrameAsync(frame, timeout, cancellationToken).GetAwaiter().GetResult();
    }

    /// <summary>
    /// Synchronously clears the onboard LED matrix with an all-zero frame.
    /// </summary>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    public void MatrixClear(TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        MatrixClearAsync(timeout, cancellationToken).GetAwaiter().GetResult();
    }

    /// <summary>
    /// Synchronously shuts down the onboard LED matrix.
    /// </summary>
    /// <param name="timeout">The per-call timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for no timeout. Defaults to the client timeout.</param>
    /// <param name="cancellationToken">A cancellation token for the call.</param>
    public void MatrixEnd(TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        MatrixEndAsync(timeout, cancellationToken).GetAwaiter().GetResult();
    }

    private async Task CallExpectingTrueAsync(
        string method,
        object?[] parameters,
        TimeSpan? timeout,
        CancellationToken cancellationToken)
    {
        var result = await Client.CallAsync(method, parameters, timeout, cancellationToken).ConfigureAwait(false);
        ExpectTrue(result, method);
    }

    private async Task<int> WriteI2cChunksAsync(
        int bus,
        byte address,
        ReadOnlyMemory<byte> data,
        TimeSpan? timeout,
        CancellationToken cancellationToken)
    {
        if (data.IsEmpty)
        {
            var emptyResult = await Client.CallAsync(
                I2cWriteMethod,
                new object?[] { bus, (int)address, Array.Empty<byte>() },
                timeout,
                cancellationToken).ConfigureAwait(false);
            var emptyWritten = emptyResult.AsInt32();
            if (emptyWritten != 0)
            {
                throw new BridgeProtocolException(
                    $"Arduino VENTUNO Q companion method '{I2cWriteMethod}' reported {emptyWritten} bytes written, expected 0 bytes for the empty payload at offset 0.");
            }

            return 0;
        }

        var totalWritten = 0;
        for (var offset = 0; offset < data.Length; offset += MaxTransferBytes)
        {
            var chunkLength = Math.Min(MaxTransferBytes, data.Length - offset);
            var chunk = data.Slice(offset, chunkLength).ToArray();
            var result = await Client.CallAsync(
                I2cWriteMethod,
                new object?[] { bus, (int)address, chunk },
                timeout,
                cancellationToken).ConfigureAwait(false);
            var chunkWritten = result.AsInt32();
            if (chunkWritten != chunkLength)
            {
                throw new BridgeProtocolException(
                    $"Arduino VENTUNO Q companion method '{I2cWriteMethod}' reported {chunkWritten} bytes written, expected {chunkLength} bytes for the transmitted chunk at offset {offset}.");
            }

            totalWritten += chunkWritten;
        }

        return totalWritten;
    }

    private async Task<byte[]> ReadI2cChunksAsync(
        int bus,
        byte address,
        int length,
        TimeSpan? timeout,
        CancellationToken cancellationToken)
    {
        if (length == 0)
        {
            var rawEmpty = await Client.CallAsync(
                I2cReadMethod,
                new object?[] { bus, (int)address, 0 },
                timeout,
                cancellationToken).ConfigureAwait(false);
            var emptyBytes = rawEmpty.AsBytes();
            if (emptyBytes.Length != 0)
            {
                throw new BridgeProtocolException(
                    $"Arduino VENTUNO Q companion method '{I2cReadMethod}' returned {emptyBytes.Length} bytes for a requested length of 0.");
            }

            return Array.Empty<byte>();
        }

        var result = new byte[length];
        for (var offset = 0; offset < length; offset += MaxTransferBytes)
        {
            var chunkLength = Math.Min(MaxTransferBytes, length - offset);
            var raw = await Client.CallAsync(
                I2cReadMethod,
                new object?[] { bus, (int)address, chunkLength },
                timeout,
                cancellationToken).ConfigureAwait(false);
            var rx = raw.AsBytes();
            if (rx.Length != chunkLength)
            {
                throw new BridgeProtocolException(
                    $"Arduino VENTUNO Q companion method '{I2cReadMethod}' returned {rx.Length} bytes, expected {chunkLength} bytes for the requested chunk at offset {offset}.");
            }

            Buffer.BlockCopy(rx, 0, result, offset, chunkLength);
        }

        return result;
    }

    private static void ExpectTrue(object? result, string method)
    {
        if (!result.AsBoolean())
        {
            throw new BridgeProtocolException($"Arduino VENTUNO Q companion method '{method}' returned false instead of true.");
        }
    }

    private static void ValidateDigitalPin(int pin)
    {
        if (pin < 0 || pin > MaxDigitalPin)
        {
            throw new ArgumentOutOfRangeException(
                nameof(pin),
                pin,
                $"VENTUNO Q digital pin must be in the range 0..{MaxDigitalPin} (D0..D21).");
        }
    }

    private static void ValidateAnalogPin(int pin)
    {
        if (pin < MinAnalogPin || pin > MaxAnalogPin)
        {
            throw new ArgumentOutOfRangeException(
                nameof(pin),
                pin,
                $"VENTUNO Q analog pin must be in the range {MinAnalogPin}..{MaxAnalogPin} (A0..A5).");
        }
    }

    private static void ValidatePwmDuty(int duty)
    {
        if (duty < 0 || duty > MaxPwmDuty)
        {
            throw new ArgumentOutOfRangeException(
                nameof(duty),
                duty,
                $"PWM duty must be in the range 0..{MaxPwmDuty}.");
        }
    }

    private static void ValidatePinMode(ArduinoVentunoQPinMode mode)
    {
        if (!Enum.IsDefined(typeof(ArduinoVentunoQPinMode), mode))
        {
            throw new ArgumentException(
                "Pin mode must be a defined ArduinoVentunoQPinMode value (Input=0, Output=1, InputPullUp=2, InputPullDown=3).",
                nameof(mode));
        }
    }

    private static void ValidateSpiMode(SpiClockConfiguration.Mode mode)
    {
        if ((int)mode < (int)SpiClockConfiguration.Mode.Mode0 || (int)mode > (int)SpiClockConfiguration.Mode.Mode3)
        {
            throw new ArgumentOutOfRangeException(
                nameof(mode),
                mode,
                "SPI mode must be Mode0, Mode1, Mode2, or Mode3.");
        }
    }

    private static void ValidateSpeedHz(int speedHz, string paramName, string busName)
    {
        if (speedHz <= 0)
        {
            throw new ArgumentOutOfRangeException(paramName, speedHz, $"{busName} speedHz must be greater than 0.");
        }
    }

    private static void ValidateI2cAddress(byte address)
    {
        if (address > MaxI2cAddress)
        {
            throw new ArgumentOutOfRangeException(
                nameof(address),
                address,
                $"I2C address must be in the range 0..{MaxI2cAddress} (7-bit address).");
        }
    }

    private static void ValidateNonNegative(int value, string paramName, string description)
    {
        if (value < 0)
        {
            throw new ArgumentOutOfRangeException(paramName, value, $"{description} must not be negative.");
        }
    }
}
