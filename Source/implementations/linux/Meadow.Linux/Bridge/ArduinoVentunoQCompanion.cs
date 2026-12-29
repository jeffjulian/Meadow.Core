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
}
