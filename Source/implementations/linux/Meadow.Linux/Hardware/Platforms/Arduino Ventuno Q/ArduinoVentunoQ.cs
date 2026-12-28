using Meadow.Bridge;
using Meadow.Hardware;
using Meadow.Pinouts;
using Meadow.Units;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Meadow;

/// <summary>
/// Represents an Arduino VENTUNO Q running the Linux operating system.
/// The Linux MPU owns twelve onboard RGB LED channels through the Linux LED class
/// (<c>/sys/class/leds/pca963x:*</c>, driven by a PCA9635). The Arduino headers, ADC, PWM, SPI, I2C, and onboard LED matrix are
/// owned by the STM32H5F5 MCU and are only reachable through the Arduino Bridge / MCU companion sketch
/// (<c>meadow/ventunoq/v1</c>). Bridge-backed header pins are exposed only after <see cref="Initialize"/> or
/// <see cref="TryInitializeBridge"/> verifies that the router socket and companion sketch are available.
/// <see cref="DeviceCapabilities"/> describes the Linux MPU path, not the full MCU-capable board; use
/// <see cref="BridgeStatus"/> for Bridge availability.
/// </summary>
public partial class ArduinoVentunoQ : Linux
{
    private const string ReservedSerialPortPath = "/dev/ttySTM0";
    private const int MaxSupportedI2cBus = 2;

    /// <summary>
    /// The maximum time, in seconds, that the initial Bridge availability probe waits for the companion
    /// sketch's <c>meadow/ventunoq/v1/info</c> response. Individual port operations use the configured client timeout.
    /// </summary>
    private static readonly TimeSpan BridgeProbeTimeout = TimeSpan.FromSeconds(2);

    private readonly DeviceCapabilities _capabilities;
    private readonly Func<ArduinoVentunoQCompanion?>? _bridgeProbeFactory;
    private readonly object _bridgeLock = new();
    private volatile ArduinoVentunoQCompanion? _companion;
    private volatile ArduinoVentunoQBridgeStatus _bridgeStatus = new(
        ArduinoVentunoQBridgeState.NotInitialized,
        protocolVersion: null,
        socketPath: null,
        unavailableReason: null);

    /// <inheritdoc/>
    public ArduinoVentunoQPinout Pins { get; }

    /// <inheritdoc/>
    public override DeviceCapabilities Capabilities => _capabilities;

    /// <summary>
    /// Gets the Arduino Bridge / MCU companion availability status for this board.
    /// </summary>
    /// <remarks>
    /// This is separate from <see cref="Capabilities"/>, which describes Linux MPU-owned resources only.
    /// The status is <see cref="ArduinoVentunoQBridgeState.NotInitialized"/> until <see cref="Initialize"/> or
    /// <see cref="TryInitializeBridge"/> is called. When the status is not
    /// <see cref="ArduinoVentunoQBridgeState.Available"/>, the logical header pins (<c>D0</c>-<c>D21</c> and
    /// <c>A0</c>-<c>A5</c>) are not exposed by <see cref="Pins"/>.
    /// Each read returns an immutable snapshot from a volatile publication point, and a new snapshot is
    /// published atomically whenever Bridge availability changes.
    /// </remarks>
    public ArduinoVentunoQBridgeStatus BridgeStatus => _bridgeStatus;

    /// <summary>
    /// Gets the verified companion sketch wrapper when Bridge support is available; otherwise <c>null</c>.
    /// </summary>
    /// <remarks>
    /// All header GPIO, ADC, PWM, SPI, I2C, and LED matrix operations through this wrapper are synchronous
    /// MessagePack-RPC round trips over the Arduino Router socket. Failures propagate as
    /// <see cref="BridgeException"/> subtypes and never fall back to Linux gpiod, sysfs GPIO, spidev, or
    /// internal Linux I2C buses.
    /// </remarks>
    public ArduinoVentunoQCompanion? BridgeCompanion
    {
        get
        {
            lock (_bridgeLock)
            {
                return _companion;
            }
        }
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ArduinoVentunoQ"/> class.
    /// </summary>
    /// <exception cref="PlatformNotSupportedException">Thrown when the current device is not an Arduino VENTUNO Q.</exception>
    public ArduinoVentunoQ()
        : base(CreateValidatedDeviceInformation(), platformOS: new ArduinoVentunoQPlatformOS())
    {
        Pins = new ArduinoVentunoQPinout { Controller = this };
        _capabilities = CreateCapabilities();
        _bridgeProbeFactory = CreateDefaultBridgeCompanion;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ArduinoVentunoQ"/> class using an explicit board identity.
    /// Intended for unit tests; no host device files or Bridge sockets are accessed.
    /// </summary>
    /// <param name="compatible">The device-tree compatible string to validate.</param>
    /// <param name="model">The device-tree model string to validate.</param>
    internal ArduinoVentunoQ(string? compatible, string? model)
        : this(compatible, model, bridgeProbeFactory: null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ArduinoVentunoQ"/> class using an explicit board identity and
    /// an optional Bridge companion factory. Intended for hardware-free unit tests with mock transports.
    /// </summary>
    /// <param name="compatible">The device-tree compatible string to validate.</param>
    /// <param name="model">The device-tree model string to validate.</param>
    /// <param name="bridgeProbeFactory">Factory used by <see cref="Initialize"/> / <see cref="TryInitializeBridge"/> to create a companion wrapper, or <c>null</c> to leave Bridge probing disabled.</param>
    internal ArduinoVentunoQ(string? compatible, string? model, Func<ArduinoVentunoQCompanion?>? bridgeProbeFactory)
        : base(
            CreateValidatedDeviceInformation(compatible, model, loadHostInfo: false),
            initializeHostResources: false,
            platformOS: new ArduinoVentunoQPlatformOS())
    {
        Pins = new ArduinoVentunoQPinout { Controller = this };
        _capabilities = CreateCapabilities();
        _bridgeProbeFactory = bridgeProbeFactory;
    }

    private static ArduinoVentunoQDeviceInfo CreateValidatedDeviceInformation()
    {
        var (compatible, model) = ArduinoVentunoQBoard.ReadBoardIdentity();
        return CreateValidatedDeviceInformation(compatible, model, loadHostInfo: true);
    }

    internal static ArduinoVentunoQDeviceInfo CreateValidatedDeviceInformation(string? compatible, string? model, bool loadHostInfo)
    {
        if (!ArduinoVentunoQBoard.IsArduinoVentunoQ(compatible, model))
        {
            throw new PlatformNotSupportedException(
                "The current device is not an Arduino VENTUNO Q. " +
                $"Detected compatible: '{FormatBoardValue(compatible)}', model: '{FormatBoardValue(model)}'. " +
                $"Expected compatible token '{ArduinoVentunoQBoard.Compatible}' when compatible is present, " +
                $"or model containing '{ArduinoVentunoQBoard.Model}', 'Ventuno Q', or 'Monaco Monza' only when compatible is absent or empty.");
        }

        return new ArduinoVentunoQDeviceInfo(loadHostInfo);
    }

    internal static DeviceCapabilities CreateCapabilities()
    {
        return new DeviceCapabilities(
            new AnalogCapabilities(false, null),
            new NetworkCapabilities(hasWifi: true, hasEthernet: true),
            new StorageCapabilities(true));
    }

    private static string FormatBoardValue(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return "<not available>";
        }

        return value.Replace('\0', ' ').Trim();
    }

    private static ArduinoVentunoQCompanion CreateDefaultBridgeCompanion()
    {
        return new ArduinoVentunoQCompanion(new ArduinoRouterClient());
    }

    /// <summary>
    /// Attempts to initialize and verify Arduino Bridge / MCU companion support by querying the versioned
    /// <c>meadow/ventunoq/v1/info</c> RPC method through the Arduino Router Unix socket.
    /// </summary>
    /// <returns><c>true</c> when the companion protocol is available and the logical header pins are exposed; otherwise <c>false</c>.</returns>
    /// <remarks>
    /// <para>
    /// This method is synchronous and performs one request/response round trip with a two-second probe timeout
    /// when probing is enabled and Bridge support is not already available. If the router socket is missing or
    /// the companion method is not registered, the failure is recorded in <see cref="BridgeStatus"/> with an
    /// actionable reason and this method returns <c>false</c>; it does not throw for expected Bridge failures
    /// and never falls back to local gpiod or Linux buses.
    /// </para>
    /// <para>
    /// When the platform was constructed through the test-only constructors without a bridge factory, probing is
    /// disabled; this method returns <c>false</c> and leaves <see cref="BridgeStatus"/> in the
    /// <see cref="ArduinoVentunoQBridgeState.NotInitialized"/> state.
    /// </para>
    /// </remarks>
    public bool TryInitializeBridge()
    {
        lock (_bridgeLock)
        {
            if (_bridgeStatus.IsAvailable && _companion != null)
            {
                return true;
            }

            if (_bridgeProbeFactory == null)
            {
                return false;
            }

            ArduinoVentunoQCompanion? companion = null;
            try
            {
                companion = _bridgeProbeFactory();
                if (companion == null)
                {
                    SetBridgeUnavailable(
                        "The Arduino VENTUNO Q Bridge companion factory returned null.",
                        ArduinoRouterClient.DefaultSocketPath);
                    return false;
                }

                var socketPath = companion.Client.SocketPath ?? ArduinoRouterClient.DefaultSocketPath;
                var version = companion.Info(BridgeProbeTimeout);

                _companion = companion;
                Pins.SetBridgeAvailable(true);
                _bridgeStatus = new ArduinoVentunoQBridgeStatus(
                    ArduinoVentunoQBridgeState.Available,
                    protocolVersion: version,
                    socketPath: socketPath,
                    unavailableReason: null);
                return true;
            }
            catch (Exception ex)
            {
                if (companion != null)
                {
                    try
                    {
                        companion.Client.DisposeAsync().AsTask().GetAwaiter().GetResult();
                    }
                    catch
                    {
                        // Disposal failures while recording an unavailable Bridge must not hide the probe failure.
                    }
                }

                var socketPath = companion?.Client.SocketPath ?? ArduinoRouterClient.DefaultSocketPath;
                SetBridgeUnavailable(DescribeBridgeProbeFailure(ex), socketPath);
                return false;
            }
        }
    }

    private void SetBridgeUnavailable(string reason, string socketPath)
    {
        _companion = null;
        Pins.SetBridgeAvailable(false);
        _bridgeStatus = new ArduinoVentunoQBridgeStatus(
            ArduinoVentunoQBridgeState.Unavailable,
            protocolVersion: null,
            socketPath: socketPath,
            unavailableReason: reason);
    }

    private static string DescribeBridgeProbeFailure(Exception ex)
    {
        if (ex is BridgeRpcException rpc && rpc.IsMethodNotAvailable)
        {
            return
                $"The Arduino VENTUNO Q companion sketch protocol '{ArduinoVentunoQCompanion.ProtocolVersion}' is not registered on the Arduino Router " +
                $"(method '{rpc.Method ?? ArduinoVentunoQCompanion.InfoMethod}' is not available). Deploy and start the companion sketch, then call " +
                $"TryInitializeBridge. Detail: {ex.Message}";
        }

        if (ex is BridgeTransportException)
        {
            return
                "Unable to reach the Arduino Router socket. Ensure arduino-router is running and the current process has permission to access " +
                $"the socket. Bridge-backed MCU headers are unavailable. Detail: {ex.Message}";
        }

        return $"{ex.GetType().Name}: {ex.Message}";
    }

    /// <inheritdoc/>
    public override IPin GetPin(string pinName)
    {
        if (string.IsNullOrWhiteSpace(pinName))
        {
            throw new ArgumentException("Pin name must not be null or whitespace.", nameof(pinName));
        }

        try
        {
            return Pins[pinName];
        }
        catch (KeyNotFoundException ex)
        {
            var available = string.Join(", ", Pins.AllPins.Select(p => p.Name));
            var status = BridgeStatus;
            var bridgeState = status.State switch
            {
                ArduinoVentunoQBridgeState.Available => string.Empty,
                ArduinoVentunoQBridgeState.Unavailable => $" Bridge support is unavailable: {status.UnavailableReason}",
                _ => " Bridge support has not been initialized."
            };

            var availableLabel = status.IsAvailable ? "Available pins" : "Available LED pins";
            throw new KeyNotFoundException(
                $"Pin '{pinName}' was not found on the Arduino VENTUNO Q. {availableLabel}: {available}.{bridgeState}",
                ex);
        }
    }

    /// <inheritdoc/>
    public override void Initialize(MeadowPlatform detectedPlatform)
    {
        // The Linux MPU path exposes only kernel-owned LED class devices, so no gpiod/sysfs GPIO discovery is performed.
        // Attempt Bridge probing for the MCU-owned headers; failure leaves the LED-only Phase 1 surface intact.
        TryInitializeBridge();
    }

    /// <inheritdoc/>
    public override IDigitalOutputPort CreateDigitalOutputPort(IPin pin, bool initialState = false, OutputType initialOutputType = OutputType.PushPull)
    {
        if (pin is ArduinoVentunoQ.LedPin ledPin)
        {
            return ledPin.CreateOutputPort(initialState);
        }

        if (pin is ArduinoVentunoQ.BridgePin bridgePin)
        {
            if (initialOutputType != OutputType.PushPull)
            {
                throw new PlatformNotSupportedException(
                    $"Arduino VENTUNO Q Bridge digital output on pin '{bridgePin.Name}' supports push-pull output only; " +
                    $"requested output type '{initialOutputType}' is not supported by the companion sketch.");
            }

            return new ArduinoVentunoQ.BridgeDigitalOutputPort(
                bridgePin,
                RequireCompanion("Digital output"),
                initialState,
                initialOutputType);
        }

        throw new PlatformNotSupportedException(
            $"Digital output is not supported for pin '{pin?.Name ?? "<null>"}' on the Arduino VENTUNO Q Linux MPU. " +
            "Only the twelve onboard PCA9635 LED outputs (Pins.Led1Red through Pins.Led4Blue) are Linux-owned; " +
            "general GPIO and Arduino header pins are owned by the STM32H5F5 MCU and " +
            "require initialized Arduino Bridge / MCU sketch support." + FormatBridgeUnavailableSuffix());
    }

    /// <inheritdoc/>
    public override IDigitalInputPort CreateDigitalInputPort(IPin pin)
    {
        return CreateDigitalInputPort(pin, ResistorMode.Disabled);
    }

    /// <inheritdoc/>
    public override IDigitalInputPort CreateDigitalInputPort(IPin pin, ResistorMode resistorMode)
    {
        if (pin is ArduinoVentunoQ.BridgePin bridgePin)
        {
            _ = ArduinoVentunoQ.BridgeDigitalInputPort.MapResistorMode(resistorMode);
            var companion = RequireCompanion("Digital input");
            return new ArduinoVentunoQ.BridgeDigitalInputPort(
                bridgePin,
                companion,
                resistorMode);
        }

        throw CreateGpioNotSupportedException(pin, "Digital input");
    }

    /// <inheritdoc/>
    public override IDigitalInterruptPort CreateDigitalInterruptPort(IPin pin, InterruptMode interruptMode, ResistorMode resistorMode)
    {
        throw CreateGpioNotSupportedException(pin, "Digital interrupt");
    }

    /// <inheritdoc/>
    public override IDigitalInterruptPort CreateDigitalInterruptPort(IPin pin, InterruptMode interruptMode, ResistorMode resistorMode, TimeSpan debounceDuration, TimeSpan glitchDuration)
    {
        throw CreateGpioNotSupportedException(pin, "Digital interrupt");
    }

    /// <inheritdoc/>
    public override IBiDirectionalPort CreateBiDirectionalPort(IPin pin, bool initialState = false, InterruptMode interruptMode = InterruptMode.None, ResistorMode resistorMode = ResistorMode.Disabled, PortDirectionType initialDirection = PortDirectionType.Input, double debounceDuration = 0, double glitchDuration = 0, OutputType output = OutputType.PushPull)
    {
        throw CreateGpioNotSupportedException(pin, "Bi-directional port");
    }

    /// <inheritdoc/>
    public override IBiDirectionalPort CreateBiDirectionalPort(IPin pin, bool initialState, InterruptMode interruptMode, ResistorMode resistorMode, PortDirectionType initialDirection, TimeSpan debounceDuration, TimeSpan glitchDuration, OutputType output = OutputType.PushPull)
    {
        throw CreateGpioNotSupportedException(pin, "Bi-directional port");
    }

    /// <inheritdoc/>
    public override IBiDirectionalPort CreateBiDirectionalPort(IPin pin, bool initialState)
    {
        throw CreateGpioNotSupportedException(pin, "Bi-directional port");
    }

    /// <inheritdoc/>
    public override IBiDirectionalInterruptPort CreateBiDirectionalInterruptPort(IPin pin, bool initialState, InterruptMode interruptMode, ResistorMode resistorMode, PortDirectionType initialDirection, TimeSpan debounceDuration, TimeSpan glitchDuration, OutputType output = OutputType.PushPull)
    {
        throw CreateGpioNotSupportedException(pin, "Bi-directional interrupt port");
    }

    /// <inheritdoc/>
    public override ICounter CreateCounter(IPin pin, InterruptMode edge)
    {
        throw CreateGpioNotSupportedException(pin, "Counter");
    }

    /// <inheritdoc/>
    public override IDigitalSignalAnalyzer CreateDigitalSignalAnalyzer(IPin pin, bool captureDutyCycle)
    {
        throw CreateGpioNotSupportedException(pin, "Digital signal analyzer");
    }

    /// <inheritdoc/>
    public override ISerialPort CreateSerialPort(SerialPortName portName, int baudRate = 9600, int dataBits = 8, Parity parity = Parity.None, StopBits stopBits = StopBits.One, int readBufferSize = 1024)
    {
        if (IsReservedSerialPort(portName.SystemName))
        {
            throw new PlatformNotSupportedException(
                "Serial port '/dev/ttySTM0' is reserved on the Arduino VENTUNO Q: arduino-router owns /dev/ttySTM0 " +
                "(-> /dev/ttyACM0) and it must not be opened directly. Use the Arduino Bridge / MCU sketch instead.");
        }

        return base.CreateSerialPort(portName, baudRate, dataBits, parity, stopBits, readBufferSize);
    }

    internal static bool IsReservedSerialPort(string? systemName)
    {
        if (string.IsNullOrWhiteSpace(systemName))
        {
            return false;
        }

        var path = systemName.StartsWith("/", StringComparison.Ordinal)
            ? systemName
            : "/dev/" + systemName;

        var segments = new List<string>();
        foreach (var segment in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment == ".")
            {
                continue;
            }

            if (segment == "..")
            {
                if (segments.Count > 0)
                {
                    segments.RemoveAt(segments.Count - 1);
                }
                continue;
            }

            segments.Add(segment);
        }

        var normalized = "/" + string.Join("/", segments);
        return string.Equals(normalized, ReservedSerialPortPath, StringComparison.OrdinalIgnoreCase);
    }

    private PlatformNotSupportedException CreateGpioNotSupportedException(IPin pin, string operation)
    {
        if (pin is ArduinoVentunoQ.BridgePin bridgePin)
        {
            return new PlatformNotSupportedException(
                $"{operation} is not supported for Bridge-backed pin '{bridgePin.Name}' on the Arduino VENTUNO Q. " +
                "The companion sketch exposes synchronous digital configure/read/write, analog, PWM, SPI, I2C, and LED matrix RPCs only; " +
                "interrupts, bi-directional ports, counters, and signal analyzers are not available over this Bridge protocol. " +
                "Poll the pin state explicitly through a Bridge digital input port instead.");
        }

        if (pin is LinuxLedPin ledPin)
        {
            return new PlatformNotSupportedException(
                $"Pin '{ledPin.Name}' is a Linux LED class device ('{ledPin.LedClassName}') on the Arduino VENTUNO Q and supports digital output only; " +
                $"{operation} is not supported for LED pins.");
        }

        return new PlatformNotSupportedException(
            $"{operation} is not available on the Arduino VENTUNO Q Linux MPU for pin '{pin?.Name ?? "<null>"}'. " +
            "Only the twelve onboard PCA9635 LED outputs are Linux-owned; general GPIO, interrupts, counters, and signal analysis for Arduino header pins " +
            "are owned by the STM32H5F5 MCU and require initialized Arduino Bridge / MCU sketch support." + FormatBridgeUnavailableSuffix());
    }

    /// <inheritdoc/>
    public override II2cBus CreateI2cBus(int busNumber = 1)
    {
        return CreateI2cBus(busNumber, II2cController.DefaultI2cBusSpeed);
    }

    /// <inheritdoc/>
    public override II2cBus CreateI2cBus(int busNumber, I2cBusSpeed busSpeed)
    {
        ValidateI2cBusNumber(busNumber);
        ArduinoVentunoQ.BridgeI2cBus.ValidateBusSpeed(busSpeed);
        var companion = RequireCompanion("I2C");
        return new ArduinoVentunoQ.BridgeI2cBus(companion, busNumber, busSpeed);
    }

    /// <inheritdoc/>
    public override II2cBus CreateI2cBus(IPin[] pins, I2cBusSpeed busSpeed)
    {
        if (pins == null)
        {
            throw new ArgumentNullException(nameof(pins));
        }

        if (pins.Length < 2)
        {
            throw new ArgumentException("An I2C bus requires both a clock pin and a data pin.", nameof(pins));
        }

        return CreateI2cBus(pins[0], pins[1], busSpeed);
    }

    /// <inheritdoc/>
    public override II2cBus CreateI2cBus(IPin clock, IPin data, I2cBusSpeed busSpeed)
    {
        if (clock == null)
        {
            throw new ArgumentNullException(nameof(clock));
        }

        if (data == null)
        {
            throw new ArgumentNullException(nameof(data));
        }

        ThrowIfLedPinForBus(clock, "I2C bus");
        ThrowIfLedPinForBus(data, "I2C bus");

        if (clock is not ArduinoVentunoQ.BridgePin clockPin || !ArduinoVentunoQBridgePinInfo.IsI2c0Clock(clockPin.LogicalPin))
        {
            throw new ArgumentException($"Pin {clock.Name} does not support I2C Clock");
        }

        if (data is not ArduinoVentunoQ.BridgePin dataPin || !ArduinoVentunoQBridgePinInfo.IsI2c0Data(dataPin.LogicalPin))
        {
            throw new ArgumentException($"Pin {data.Name} does not support I2C Data");
        }

        ArduinoVentunoQ.BridgeI2cBus.ValidateBusSpeed(busSpeed);
        var companion = RequireCompanion("I2C");
        return new ArduinoVentunoQ.BridgeI2cBus(companion, 0, busSpeed);
    }

    /// <inheritdoc/>
    public override ISpiBus CreateSpiBus(int busNumber, Frequency speed)
    {
        if (busNumber != 0)
        {
            throw new PlatformNotSupportedException(
                $"VENTUNO Q companion sketch exposes only header SPI bus 0 (SPI/spi2: SCK D13, MOSI D11, MISO D12, SS D10); requested bus {busNumber}.");
        }

        ArduinoVentunoQ.BridgeSpiBus.ValidateSpeed(speed);
        ArduinoVentunoQ.BridgeSpiBus.ValidateMode(SpiClockConfiguration.Mode.Mode0);
        var companion = RequireCompanion("SPI");
        return new ArduinoVentunoQ.BridgeSpiBus(companion, speed, SpiClockConfiguration.Mode.Mode0);
    }

    /// <inheritdoc/>
    public override ISpiBus CreateSpiBus(IPin clock, IPin mosi, IPin miso, SpiClockConfiguration.Mode mode, Frequency speed)
    {
        if (clock == null)
        {
            throw new ArgumentNullException(nameof(clock));
        }

        if (mosi == null)
        {
            throw new ArgumentNullException(nameof(mosi));
        }

        if (miso == null)
        {
            throw new ArgumentNullException(nameof(miso));
        }

        ThrowIfLedPinForBus(clock, "SPI bus");
        ThrowIfLedPinForBus(mosi, "SPI bus");
        ThrowIfLedPinForBus(miso, "SPI bus");

        if (clock is not ArduinoVentunoQ.BridgePin clockPin || !ArduinoVentunoQBridgePinInfo.IsSpi0Clock(clockPin.LogicalPin))
        {
            throw new ArgumentException($"Pin {clock.Name} does not support SPI Clock");
        }

        if (mosi is not ArduinoVentunoQ.BridgePin mosiPin || !ArduinoVentunoQBridgePinInfo.IsSpi0Mosi(mosiPin.LogicalPin))
        {
            throw new ArgumentException($"Pin {mosi.Name} does not support SPI MOSI");
        }

        if (miso is not ArduinoVentunoQ.BridgePin misoPin || !ArduinoVentunoQBridgePinInfo.IsSpi0Miso(misoPin.LogicalPin))
        {
            throw new ArgumentException($"Pin {miso.Name} does not support SPI MISO");
        }

        ArduinoVentunoQ.BridgeSpiBus.ValidateMode(mode);
        ArduinoVentunoQ.BridgeSpiBus.ValidateSpeed(speed);
        var companion = RequireCompanion("SPI");
        return new ArduinoVentunoQ.BridgeSpiBus(companion, speed, mode);
    }

    /// <inheritdoc/>
    public override IAnalogInputPort CreateAnalogInputPort(IPin pin, Voltage? voltageReference)
    {
        if (pin is LinuxLedPin)
        {
            throw CreateAnalogNotSupportedException();
        }

        if (pin is not ArduinoVentunoQ.BridgePin bridgePin)
        {
            throw CreateAnalogNotSupportedException();
        }

        ValidateAnalogCapable(bridgePin);
        var reference = voltageReference ?? new Voltage(3.3d, Voltage.UnitType.Volts);
        ValidateAnalogReference(reference);
        var companion = RequireCompanion("Analog input");
        return CreateBridgeAnalogInputPort(bridgePin, companion, sampleCount: 1, sampleInterval: TimeSpan.Zero, reference);
    }

    /// <inheritdoc/>
    public override IObservableAnalogInputPort CreateAnalogInputPort(IPin pin, int sampleCount, TimeSpan sampleInterval, Voltage voltageReference)
    {
        if (pin is LinuxLedPin)
        {
            throw CreateAnalogNotSupportedException();
        }

        if (pin is not ArduinoVentunoQ.BridgePin bridgePin)
        {
            throw CreateAnalogNotSupportedException();
        }

        ValidateAnalogCapable(bridgePin);
        if (sampleCount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleCount), sampleCount, "Analog sample count must be greater than zero.");
        }

        if (sampleInterval < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleInterval), sampleInterval, "Analog sample interval must not be negative.");
        }

        ValidateAnalogReference(voltageReference);
        var companion = RequireCompanion("Analog input");
        return CreateBridgeAnalogInputPort(bridgePin, companion, sampleCount, sampleInterval, voltageReference);
    }

    /// <inheritdoc/>
    public override IAnalogInputArray CreateAnalogInputArray(params IPin[] pins)
    {
        if (pins == null)
        {
            throw new ArgumentNullException(nameof(pins));
        }

        if (pins.Length == 0)
        {
            throw new ArgumentException("At least one analog input pin is required.", nameof(pins));
        }

        var bridgePins = new List<ArduinoVentunoQ.BridgePin>(pins.Length);
        foreach (var pin in pins)
        {
            if (pin == null)
            {
                throw new ArgumentException("Analog input pins must not contain null entries.", nameof(pins));
            }

            if (pin is LinuxLedPin)
            {
                throw CreateAnalogNotSupportedException();
            }

            if (pin is not ArduinoVentunoQ.BridgePin bridgePin)
            {
                throw new PlatformNotSupportedException(
                    $"Pin '{pin.Name}' is not a Bridge-backed analog-capable pin on the Arduino VENTUNO Q. " +
                    "Analog-capable header pins are A0-A5 (logical pins 14-19, aliased as D14-D19).");
            }

            ValidateAnalogCapable(bridgePin);
            bridgePins.Add(bridgePin);
        }

        var companion = RequireCompanion("Analog input");
        var ports = new List<IAnalogInputPort>(bridgePins.Count);
        var reference = new Voltage(3.3d, Voltage.UnitType.Volts);
        foreach (var bridgePin in bridgePins)
        {
            var port = CreateBridgeAnalogInputPort(bridgePin, companion, sampleCount: 1, sampleInterval: TimeSpan.Zero, reference);
            ports.Add(port);
        }

        return new ArduinoVentunoQ.BridgeAnalogInputArray(ports);
    }

    /// <inheritdoc/>
    public override IPwmPort CreatePwmPort(IPin pin, Frequency frequency, float dutyCycle = 0.5F, bool invert = false)
    {
        if (pin is LinuxLedPin ledPin)
        {
            throw new PlatformNotSupportedException(
                $"Pin '{ledPin.Name}' is a Linux LED class device ('{ledPin.LedClassName}') and supports digital output only; " +
                "PWM output is owned by the STM32H5F5 MCU and requires initialized Arduino Bridge / MCU sketch support." + FormatBridgeUnavailableSuffix());
        }

        if (pin is ArduinoVentunoQ.BridgePin bridgePin)
        {
            if (!bridgePin.IsPwmCapable)
            {
                throw new PlatformNotSupportedException(
                    $"Pin '{bridgePin.Name}' (logical pin {bridgePin.LogicalPin}) is not PWM-capable on the Arduino VENTUNO Q MCU. " +
                    "PWM-capable header pins verified in the VENTUNO Q device-tree overlay are D3, D5, D6, D9, and D11.");
            }

            ArduinoVentunoQ.BridgePwmPort.ValidateFrequency(frequency);
            ArduinoVentunoQ.BridgePwmPort.ValidateDutyCycle(dutyCycle);
            var companion = RequireCompanion("PWM");
            return new ArduinoVentunoQ.BridgePwmPort(bridgePin, companion, frequency, dutyCycle, invert);
        }

        throw CreatePwmNotSupportedException();
    }

    private ArduinoVentunoQCompanion RequireCompanion(string operation)
    {
        lock (_bridgeLock)
        {
            var companion = _companion;
            if (companion != null && _bridgeStatus.IsAvailable)
            {
                return companion;
            }
        }

        throw CreateBridgeUnavailableException(operation);
    }

    private static ArduinoVentunoQ.BridgeAnalogInputPort CreateBridgeAnalogInputPort(BridgePin pin, ArduinoVentunoQCompanion companion, int sampleCount, TimeSpan sampleInterval, Voltage reference)
    {
        ValidateAnalogCapable(pin);
        return new ArduinoVentunoQ.BridgeAnalogInputPort(pin, companion, sampleCount, sampleInterval, reference);
    }

    private static void ValidateAnalogCapable(BridgePin pin)
    {
        if (!pin.IsAnalogCapable)
        {
            throw new PlatformNotSupportedException(
                $"Pin '{pin.Name}' (logical pin {pin.LogicalPin}) is not analog input capable on the Arduino VENTUNO Q. " +
                "Analog-capable header pins are A0-A5 (logical pins 14-19, aliased as D14-D19).");
        }
    }

    private static void ValidateAnalogReference(Voltage reference)
    {
        var volts = reference.Volts;
        if (double.IsNaN(volts) || double.IsInfinity(volts) || volts <= 0d)
        {
            throw new ArgumentOutOfRangeException(nameof(reference), reference, "Analog reference voltage must be a positive finite value.");
        }
    }

    private static void ValidateI2cBusNumber(int busNumber)
    {
        if (busNumber < 0 || busNumber > MaxSupportedI2cBus)
        {
            throw new PlatformNotSupportedException(
                $"VENTUNO Q companion supports I2C bus 0 (header Wire / i2c4, D20 SCL / D21 SDA), bus 1 (Qwiic Wire1 / i2c3), and bus 2 (Wire2 / i2c2) only; requested bus {busNumber}.");
        }
    }

    private static void ThrowIfLedPinForBus(IPin pin, string operation)
    {
        if (pin is LinuxLedPin ledPin)
        {
            throw new PlatformNotSupportedException(
                $"Pin '{ledPin.Name}' is a Linux LED class device ('{ledPin.LedClassName}') and supports digital output only; " +
                $"{operation} is not supported for LED pins. Arduino header buses are STM32H5F5 MCU resources reachable only through the " +
                "Arduino Bridge / MCU sketch.");
        }
    }

    private PlatformNotSupportedException CreateBridgeUnavailableException(string operation)
    {
        var status = BridgeStatus;
        if (status.IsInitialized && !string.IsNullOrWhiteSpace(status.UnavailableReason))
        {
            return new PlatformNotSupportedException(
                $"{operation} is unavailable on the Arduino VENTUNO Q because the Arduino Bridge / MCU companion sketch is not available. " +
                "The Linux MPU does not own Arduino header GPIO, ADC, PWM, SPI, or I2C resources and will not fall back to gpiod or " +
                $"internal Linux buses. Bridge status: {status.UnavailableReason}");
        }

        return new PlatformNotSupportedException(
            $"{operation} requires initialized Arduino Bridge / MCU sketch support on the Arduino VENTUNO Q. " +
            "Bridge support has not been initialized or verified; call Initialize or TryInitializeBridge after ensuring arduino-router " +
            "and the meadow/ventunoq/v1 companion sketch are running. The Linux MPU will not fall back to gpiod or internal Linux buses.");
    }

    private string FormatBridgeUnavailableSuffix()
    {
        var status = BridgeStatus;
        if (status.IsInitialized && !status.IsAvailable && !string.IsNullOrWhiteSpace(status.UnavailableReason))
        {
            return $" Bridge status: {status.UnavailableReason}";
        }

        return string.Empty;
    }

    private static PlatformNotSupportedException CreateAnalogNotSupportedException()
    {
        return new PlatformNotSupportedException(
            "Analog inputs are not available to the Arduino VENTUNO Q Linux MPU without Arduino Bridge / MCU sketch support. The A0-A5 ADC inputs are owned by the " +
            "STM32H5F5 MCU and require initialized Arduino Bridge / MCU sketch support.");
    }

    private static PlatformNotSupportedException CreatePwmNotSupportedException()
    {
        return new PlatformNotSupportedException(
            "PWM is not available to the Arduino VENTUNO Q Linux MPU without Arduino Bridge / MCU sketch support. PWM outputs are owned by the STM32H5F5 MCU and " +
            "require initialized Arduino Bridge / MCU sketch support.");
    }
}
