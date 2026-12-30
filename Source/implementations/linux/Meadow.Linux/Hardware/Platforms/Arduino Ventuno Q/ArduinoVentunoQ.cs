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
/// <c>TryInitializeBridge</c> verifies that the router socket and companion sketch are available.
/// <see cref="DeviceCapabilities"/> describes the Linux MPU path, not the full MCU-capable board; use
/// <c>BridgeStatus</c> for Bridge availability.
/// </summary>
public partial class ArduinoVentunoQ :
    ArduinoBridgePlatform<ArduinoVentunoQPinMode, ArduinoVentunoQCompanion, ArduinoVentunoQBridgeStatus>,
    IAnalogOutputController,
    ICanController
{
    private const string ReservedSerialPortPath = "/dev/ttySTM0";
    private const int MaxSupportedI2cBus = 2;

    private readonly DeviceCapabilities _capabilities;
    private readonly object _pinUsageLock = new();
    private readonly Dictionary<int, int> _analogInputReservations = new();
    private readonly Dictionary<int, int> _dacReservations = new();
    private readonly Dictionary<int, int> _uartGpioReservations = new();
    private bool _mcuUartSessionActive;
    private readonly object _userButtonGpiodLock = new();
    private readonly Func<Gpiod?>? _userButtonGpiodFactory;
    private Gpiod? _userButtonGpiod;
    private readonly Func<ISocketCanTransport> _socketCanTransportFactory;

    /// <inheritdoc/>
    public ArduinoVentunoQPinout Pins { get; }

    /// <inheritdoc/>
    public override DeviceCapabilities Capabilities => _capabilities;

    /// <summary>
    /// Initializes a new instance of the <see cref="ArduinoVentunoQ"/> class.
    /// </summary>
    /// <exception cref="PlatformNotSupportedException">Thrown when the current device is not an Arduino VENTUNO Q.</exception>
    public ArduinoVentunoQ()
        : base(
            CreateValidatedDeviceInformation(),
            initializeHostResources: true,
            platformOS: new ArduinoVentunoQPlatformOS(),
            bridgeProbeFactory: CreateDefaultBridgeCompanion,
            initialBridgeStatus: CreateInitialBridgeStatus())
    {
        Pins = new ArduinoVentunoQPinout { Controller = this };
        _capabilities = CreateCapabilities();
        _userButtonGpiodFactory = null;
        _socketCanTransportFactory = static () => new LinuxSocketCanTransport();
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
    /// <param name="bridgeProbeFactory">Factory used by <c>Initialize</c> / <c>TryInitializeBridge</c> to create a companion wrapper, or <c>null</c> to leave Bridge probing disabled.</param>
    internal ArduinoVentunoQ(string? compatible, string? model, Func<ArduinoVentunoQCompanion?>? bridgeProbeFactory)
        : this(compatible, model, bridgeProbeFactory, gpiodFactory: null, socketCanTransportFactory: null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ArduinoVentunoQ"/> class using explicit hardware seams.
    /// Intended for hardware-free unit tests of the Linux user button and SocketCAN transport.
    /// </summary>
    internal ArduinoVentunoQ(
        string? compatible,
        string? model,
        Func<ArduinoVentunoQCompanion?>? bridgeProbeFactory,
        Func<Gpiod?>? gpiodFactory = null,
        Func<ISocketCanTransport>? socketCanTransportFactory = null)
        : base(
            CreateValidatedDeviceInformation(compatible, model, loadHostInfo: false),
            initializeHostResources: false,
            platformOS: new ArduinoVentunoQPlatformOS(),
            bridgeProbeFactory: bridgeProbeFactory,
            initialBridgeStatus: CreateInitialBridgeStatus())
    {
        Pins = new ArduinoVentunoQPinout { Controller = this };
        _capabilities = CreateCapabilities();
        _userButtonGpiodFactory = gpiodFactory;
        _socketCanTransportFactory = socketCanTransportFactory ?? (static () => new LinuxSocketCanTransport());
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

    private static ArduinoVentunoQBridgeStatus CreateInitialBridgeStatus()
    {
        return new ArduinoVentunoQBridgeStatus(
            ArduinoVentunoQBridgeState.NotInitialized,
            protocolVersion: null,
            socketPath: null,
            unavailableReason: null);
    }

    /// <inheritdoc/>
    protected override string BoardName => "VENTUNO Q";

    /// <inheritdoc/>
    protected override string CompanionProtocolVersion => ArduinoVentunoQCompanion.ProtocolVersion;

    /// <inheritdoc/>
    protected override string CompanionInfoMethod => ArduinoVentunoQCompanion.InfoMethod;

    /// <inheritdoc/>
    protected override void SetPinoutBridgeAvailable(bool available)
    {
        Pins.SetBridgeAvailable(available);
    }

    /// <inheritdoc/>
    protected override ArduinoVentunoQBridgeStatus CreateAvailableBridgeStatus(string protocolVersion, string socketPath)
    {
        return new ArduinoVentunoQBridgeStatus(
            ArduinoVentunoQBridgeState.Available,
            protocolVersion: protocolVersion,
            socketPath: socketPath,
            unavailableReason: null);
    }

    /// <inheritdoc/>
    protected override ArduinoVentunoQBridgeStatus CreateUnavailableBridgeStatus(string reason, string socketPath)
    {
        return new ArduinoVentunoQBridgeStatus(
            ArduinoVentunoQBridgeState.Unavailable,
            protocolVersion: null,
            socketPath: socketPath,
            unavailableReason: reason);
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
            var extendedPin = Pins.ResolveExtendedPin(pinName);
            if (extendedPin != null)
            {
                return extendedPin;
            }

            if (HatHeader.TryParseHatPinName(pinName, out var hatPinNumber))
            {
                HatHeader.ValidateFunction(hatPinNumber, HatPinFunction.Gpio);
            }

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

        if (pin is ArduinoVentunoQ.McLedPin mcLedPin)
        {
            if (initialOutputType != OutputType.PushPull)
            {
                throw new PlatformNotSupportedException(
                    $"Arduino VENTUNO Q MCU RGB LED pin '{mcLedPin.Name}' supports push-pull output only; " +
                    $"requested output type '{initialOutputType}' is not supported.");
            }

            ValidateMcLedPin(mcLedPin);
            var mcCompanion = RequireCompanion("MCU RGB LED output");
            return new ArduinoVentunoQ.McLedOutputPort(mcLedPin, mcCompanion, initialState, initialOutputType);
        }

        if (pin is ArduinoVentunoQ.UserButtonPin userButtonPin)
        {
            throw new PlatformNotSupportedException(
                $"Pin '{userButtonPin.Name}' is the Linux-owned VENTUNO Q user button and is input-only; digital output is not supported.");
        }

        if (pin is ArduinoVentunoQ.BridgePin bridgePin)
        {
            if (initialOutputType != OutputType.PushPull)
            {
                throw new PlatformNotSupportedException(
                    $"Arduino VENTUNO Q Bridge digital output on pin '{bridgePin.Name}' supports push-pull output only; " +
                    $"requested output type '{initialOutputType}' is not supported by the companion sketch.");
            }

            ThrowIfMcuUartConflictForGpio(bridgePin, "Digital output");
            var companion = RequireCompanion("Digital output");

            Action? onDispose = null;
            if (IsMcuUartGpioPin(bridgePin.LogicalPin))
            {
                ReserveUartGpioPin(bridgePin, "Digital output");
                onDispose = () => ReleaseUartGpioPin(bridgePin.LogicalPin);
            }

            try
            {
                return new ArduinoVentunoQ.BridgeDigitalOutputPort(
                    bridgePin,
                    companion,
                    initialState,
                    initialOutputType,
                    onDispose);
            }
            catch
            {
                if (IsMcuUartGpioPin(bridgePin.LogicalPin))
                {
                    ReleaseUartGpioPin(bridgePin.LogicalPin);
                }

                throw;
            }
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
        if (pin is ArduinoVentunoQ.UserButtonPin userButtonPin)
        {
            _ = ArduinoVentunoQ.UserButtonInputPort.NormalizeResistorMode(resistorMode);
            if (!string.Equals(userButtonPin.Chip, UserButtonGpioChip, StringComparison.Ordinal) ||
                userButtonPin.Offset != UserButtonGpioOffset)
            {
                throw new PlatformNotSupportedException(
                    $"Pin '{userButtonPin.Name}' is not the verified Arduino VENTUNO Q user button mapping " +
                    $"('{UserButtonGpioChip}' line {UserButtonGpioOffset}); using other GPIO chips/lines is not supported.");
            }

            var gpiod = GetUserButtonGpiod();
            return new ArduinoVentunoQ.UserButtonInputPort(gpiod, userButtonPin, resistorMode);
        }

        if (pin is ArduinoVentunoQ.McLedPin mcLedPin)
        {
            throw new PlatformNotSupportedException(
                $"Pin '{mcLedPin.Name}' is an active-low MCU RGB LED output channel and supports digital output only; " +
                "digital input is not supported and never falls back to Linux sysfs/gpiod.");
        }

        if (pin is ArduinoVentunoQ.BridgePin bridgePin)
        {
            _ = ArduinoVentunoQ.BridgeDigitalInputPort.MapResistorMode(resistorMode);
            ThrowIfMcuUartConflictForGpio(bridgePin, "Digital input");
            var companion = RequireCompanion("Digital input");

            Action? onDispose = null;
            if (IsMcuUartGpioPin(bridgePin.LogicalPin))
            {
                ReserveUartGpioPin(bridgePin, "Digital input");
                onDispose = () => ReleaseUartGpioPin(bridgePin.LogicalPin);
            }

            try
            {
                return new ArduinoVentunoQ.BridgeDigitalInputPort(
                    bridgePin,
                    companion,
                    resistorMode,
                    onDispose);
            }
            catch
            {
                if (IsMcuUartGpioPin(bridgePin.LogicalPin))
                {
                    ReleaseUartGpioPin(bridgePin.LogicalPin);
                }

                throw;
            }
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
        if (portName == null)
        {
            throw new ArgumentNullException(nameof(portName));
        }

        if (IsReservedSerialPort(portName.SystemName))
        {
            throw new PlatformNotSupportedException(
                "Serial port '/dev/ttySTM0' is reserved on the Arduino VENTUNO Q: arduino-router owns /dev/ttySTM0 " +
                "(-> /dev/ttyACM0) and it must not be opened directly. Use the Arduino Bridge / MCU sketch instead.");
        }

        if (IsMcuUartPortName(portName.SystemName))
        {
            ArduinoVentunoQ.BridgeUartSerialPort.ValidateFraming(baudRate, dataBits, parity, stopBits);
            if (readBufferSize <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(readBufferSize), readBufferSize, "Receive buffer size must be greater than zero.");
            }

            ThrowIfMcuUartConflictForPort();
            var companion = RequireCompanion("MCU UART");
            return new ArduinoVentunoQ.BridgeUartSerialPort(
                companion,
                portName,
                baudRate,
                dataBits,
                parity,
                stopBits,
                readBufferSize,
                AcquireMcuUartSession,
                ReleaseMcuUartSession);
        }

        return base.CreateSerialPort(portName, baudRate, dataBits, parity, stopBits, readBufferSize);
    }

    internal static bool IsMcuUartPortName(string? systemName)
    {
        if (string.IsNullOrWhiteSpace(systemName))
        {
            return false;
        }

        var name = systemName.Trim();
        return string.Equals(name, "Serial1", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(name, "D0", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(name, "D1", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsMcuUartGpioPin(int logicalPin) => logicalPin == 0 || logicalPin == 1;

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

        if (pin is ArduinoVentunoQ.UserButtonPin userButtonPin)
        {
            return new PlatformNotSupportedException(
                $"Pin '{userButtonPin.Name}' is the Linux-owned input-only Arduino VENTUNO Q user button ('{userButtonPin.Chip}' line {userButtonPin.Offset}); " +
                $"{operation} is not supported. Interrupts, edge detection, debounce, and bi-directional use remain unsupported until hardware-verified; " +
                "poll the button through a Bridge-free Linux gpiod digital input port instead.");
        }

        if (pin is ArduinoVentunoQ.McLedPin mcLedPin)
        {
            return new PlatformNotSupportedException(
                $"Pin '{mcLedPin.Name}' is an active-low MCU RGB LED output channel on the Arduino VENTUNO Q and supports binary digital output only; " +
                $"{operation} is not supported, and brightness/PWM/color-mixing APIs are not provided by the companion sketch.");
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
        ThrowIfDacConflict(bridgePin, "Analog input");
        var companion = RequireCompanion("Analog input");
        ReserveAnalogInputPin(bridgePin);
        try
        {
            return CreateBridgeAnalogInputPort(
                bridgePin,
                companion,
                sampleCount: 1,
                sampleInterval: TimeSpan.Zero,
                reference,
                () => ReleaseAnalogInputPin(bridgePin.LogicalPin));
        }
        catch
        {
            ReleaseAnalogInputPin(bridgePin.LogicalPin);
            throw;
        }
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
        ThrowIfDacConflict(bridgePin, "Analog input");
        var companion = RequireCompanion("Analog input");
        ReserveAnalogInputPin(bridgePin);
        try
        {
            return CreateBridgeAnalogInputPort(
                bridgePin,
                companion,
                sampleCount,
                sampleInterval,
                voltageReference,
                () => ReleaseAnalogInputPin(bridgePin.LogicalPin));
        }
        catch
        {
            ReleaseAnalogInputPin(bridgePin.LogicalPin);
            throw;
        }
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

        foreach (var bridgePin in bridgePins)
        {
            ThrowIfDacConflict(bridgePin, "Analog input");
        }

        var companion = RequireCompanion("Analog input");
        var ports = new List<IAnalogInputPort>(bridgePins.Count);
        var reference = new Voltage(3.3d, Voltage.UnitType.Volts);
        foreach (var bridgePin in bridgePins)
        {
            ReserveAnalogInputPin(bridgePin);
            try
            {
                var port = CreateBridgeAnalogInputPort(
                    bridgePin,
                    companion,
                    sampleCount: 1,
                    sampleInterval: TimeSpan.Zero,
                    reference,
                    () => ReleaseAnalogInputPin(bridgePin.LogicalPin));
                ports.Add(port);
            }
            catch
            {
                ReleaseAnalogInputPin(bridgePin.LogicalPin);
                foreach (var created in ports)
                {
                    (created as IDisposable)?.Dispose();
                }

                throw;
            }
        }

        return new ArduinoVentunoQ.BridgeAnalogInputArray(ports);
    }

    /// <inheritdoc/>
    public IAnalogOutputPort CreateAnalogOutputPort(IPin pin)
    {
        if (pin == null)
        {
            throw new ArgumentNullException(nameof(pin));
        }

        if (pin is LinuxLedPin ledPin)
        {
            throw new PlatformNotSupportedException(
                $"Pin '{ledPin.Name}' is a Linux LED class device ('{ledPin.LedClassName}') and supports digital output only; " +
                "analog output is not supported for LED pins.");
        }

        if (pin is ArduinoVentunoQ.UserButtonPin userButtonPin)
        {
            throw new PlatformNotSupportedException(
                $"Pin '{userButtonPin.Name}' is the Linux-owned input-only Arduino VENTUNO Q user button and is not a DAC-capable pin.");
        }

        if (pin is ArduinoVentunoQ.McLedPin mcLedPin)
        {
            throw new PlatformNotSupportedException(
                $"Pin '{mcLedPin.Name}' is an MCU RGB LED output channel and is not a DAC-capable pin; " +
                "DAC outputs are limited to A0/DAC0 (logical pin 14) and A1/DAC1 (logical pin 15).");
        }

        if (pin is not ArduinoVentunoQ.BridgePin bridgePin)
        {
            throw new PlatformNotSupportedException(
                $"Analog output is not supported for pin '{pin.Name}' on the Arduino VENTUNO Q. " +
                "Only A0/DAC0 (logical pin 14) and A1/DAC1 (logical pin 15) are DAC-capable MCU pins reachable through " +
                "the Arduino Bridge / MCU companion sketch; no Linux IIO/GPIO fallback is available.");
        }

        ValidateDacCapable(bridgePin);
        ThrowIfAnalogInputConflict(bridgePin, "Analog output");
        var companion = RequireCompanion("Analog output");
        ReserveDacPin(bridgePin);
        try
        {
            return new ArduinoVentunoQ.BridgeAnalogOutputPort(
                bridgePin,
                companion,
                () => ReleaseDacPin(bridgePin.LogicalPin));
        }
        catch
        {
            ReleaseDacPin(bridgePin.LogicalPin);
            throw;
        }
    }

    private static void ValidateDacCapable(BridgePin pin)
    {
        if (!ArduinoVentunoQBridgePinInfo.IsDacCapable(pin.LogicalPin))
        {
            throw new PlatformNotSupportedException(
                $"Pin '{pin.Name}' (logical pin {pin.LogicalPin}) is not DAC-capable on the Arduino VENTUNO Q. " +
                "DAC outputs are limited to A0/DAC0 (logical pin 14) and A1/DAC1 (logical pin 15).");
        }
    }

    private static void ValidateMcLedPin(ArduinoVentunoQ.McLedPin pin)
    {
        if (pin.LedIndex < 0 || pin.LedIndex >= ArduinoVentunoQCompanion.McRgbLedCount)
        {
            throw new ArgumentOutOfRangeException(
                nameof(pin),
                pin.LedIndex,
                $"VENTUNO Q MCU RGB LED index must be in the range 0..{ArduinoVentunoQCompanion.McRgbLedCount - 1}.");
        }

        if (pin.Channel < 0 || pin.Channel >= ArduinoVentunoQCompanion.McRgbLedChannelsPerGroup)
        {
            throw new ArgumentOutOfRangeException(
                nameof(pin),
                pin.Channel,
                $"VENTUNO Q MCU RGB LED channel must be in the range 0..{ArduinoVentunoQCompanion.McRgbLedChannelsPerGroup - 1} (0 = red, 1 = green, 2 = blue).");
        }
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

        if (pin is ArduinoVentunoQ.McLedPin mcLedPin)
        {
            throw new PlatformNotSupportedException(
                $"Pin '{mcLedPin.Name}' is an MCU RGB LED channel on the Arduino VENTUNO Q and supports binary active-low digital output only; " +
                "brightness/PWM control is not supported by the companion sketch.");
        }

        if (pin is ArduinoVentunoQ.UserButtonPin userButtonPin)
        {
            throw new PlatformNotSupportedException(
                $"Pin '{userButtonPin.Name}' is the Linux-owned input-only user button and does not support PWM output.");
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

    private static ArduinoVentunoQ.BridgeAnalogInputPort CreateBridgeAnalogInputPort(
        BridgePin pin,
        ArduinoVentunoQCompanion companion,
        int sampleCount,
        TimeSpan sampleInterval,
        Voltage reference,
        Action? onDispose = null)
    {
        ValidateAnalogCapable(pin);
        return new ArduinoVentunoQ.BridgeAnalogInputPort(pin, companion, sampleCount, sampleInterval, reference, onDispose);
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

    /// <inheritdoc/>
    protected override PlatformNotSupportedException CreateBridgeUnavailableException(string operation)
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
