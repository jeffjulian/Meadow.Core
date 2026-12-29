using Meadow.Bridge;
using Meadow.Hardware;
using System;
using System.Threading;

namespace Meadow;

/// <summary>
/// Provides shared Arduino Bridge lifecycle, probing, and availability handling for Arduino Linux
/// MPU platforms.
/// </summary>
/// <typeparam name="TPinMode">The board-specific enum type used for digital pin modes.</typeparam>
/// <typeparam name="TCompanion">The board-specific Bridge companion wrapper type.</typeparam>
/// <typeparam name="TBridgeStatus">The board-specific immutable Bridge availability snapshot type.</typeparam>
public abstract class ArduinoBridgePlatform<TPinMode, TCompanion, TBridgeStatus> : Linux
    where TPinMode : struct, Enum
    where TCompanion : ArduinoBridgeCompanion<TPinMode>
    where TBridgeStatus : class
{
    /// <summary>
    /// The maximum time, in seconds, that the initial Bridge availability probe waits for the companion
    /// sketch's <c>info</c> response. Individual port operations use the configured client timeout.
    /// </summary>
    private static readonly TimeSpan BridgeProbeTimeout = TimeSpan.FromSeconds(2);

    private readonly Func<TCompanion?>? _bridgeProbeFactory;
    private readonly object _bridgeLock = new();
    private TCompanion? _companion;
    private TBridgeStatus? _bridgeStatus;
    private bool _bridgeInitialized;
    private bool _bridgeAvailable;
    private string? _unavailableReason;

    /// <summary>
    /// Initializes a new instance of the <see cref="ArduinoBridgePlatform{TPinMode, TCompanion, TBridgeStatus}"/> class.
    /// </summary>
    /// <param name="information">The device information for the platform.</param>
    /// <param name="initializeHostResources">When false, skips host network adapter discovery and uses the supplied platform OS as-is.</param>
    /// <param name="platformOS">The board platform OS implementation.</param>
    /// <param name="bridgeProbeFactory">Factory used by <see cref="TryInitializeBridge"/> to create a companion wrapper, or <c>null</c> to leave Bridge probing disabled.</param>
    /// <param name="initialBridgeStatus">The initial immutable Bridge status snapshot.</param>
    protected ArduinoBridgePlatform(
        IDeviceInformation information,
        bool initializeHostResources,
        IPlatformOS? platformOS,
        Func<TCompanion?>? bridgeProbeFactory,
        TBridgeStatus initialBridgeStatus)
        : base(information, initializeHostResources, platformOS)
    {
        _bridgeProbeFactory = bridgeProbeFactory;
        _bridgeStatus = initialBridgeStatus ?? throw new ArgumentNullException(nameof(initialBridgeStatus));
    }

    /// <summary>
    /// Gets the short board name used in diagnostic messages (for example <c>UNO Q</c> or <c>VENTUNO Q</c>).
    /// </summary>
    protected abstract string BoardName { get; }

    /// <summary>
    /// Gets the companion protocol namespace implemented by this board's companion sketch.
    /// </summary>
    protected abstract string CompanionProtocolVersion { get; }

    /// <summary>
    /// Gets the companion protocol <c>info</c> RPC method name implemented by this board's companion sketch.
    /// </summary>
    protected abstract string CompanionInfoMethod { get; }

    /// <summary>
    /// Gets the verified companion sketch wrapper when Bridge support is available; otherwise <c>null</c>.
    /// </summary>
    /// <remarks>
    /// All header GPIO, ADC, PWM, SPI, I2C, and LED matrix operations through this wrapper are synchronous
    /// MessagePack-RPC round trips over the Arduino Router socket. Failures propagate as
    /// <see cref="BridgeException"/> subtypes and never fall back to Linux gpiod, sysfs GPIO, spidev, or
    /// internal Linux I2C buses.
    /// </remarks>
    public TCompanion? BridgeCompanion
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
    /// Gets the Arduino Bridge / MCU companion availability status for this board.
    /// </summary>
    /// <remarks>
    /// This is separate from <see cref="Linux.Capabilities"/>, which describes Linux MPU-owned resources only.
    /// Each read returns an immutable snapshot published atomically whenever Bridge availability changes.
    /// </remarks>
    public TBridgeStatus BridgeStatus => Volatile.Read(ref _bridgeStatus) ?? throw new InvalidOperationException("Bridge status has not been initialized.");

    /// <summary>
    /// Attempts to initialize and verify Arduino Bridge / MCU companion support by querying the board's
    /// versioned companion <c>info</c> RPC method through the Arduino Router Unix socket.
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
    /// disabled; this method returns <c>false</c> and leaves <see cref="BridgeStatus"/> in its initial state.
    /// </para>
    /// </remarks>
    public bool TryInitializeBridge()
    {
        lock (_bridgeLock)
        {
            if (Volatile.Read(ref _bridgeAvailable) && _companion != null)
            {
                return true;
            }

            if (_bridgeProbeFactory == null)
            {
                return false;
            }

            TCompanion? companion = null;
            try
            {
                companion = _bridgeProbeFactory();
                if (companion == null)
                {
                    SetBridgeUnavailable(
                        $"The Arduino {BoardName} Bridge companion factory returned null.",
                        ArduinoRouterClient.DefaultSocketPath);
                    return false;
                }

                var socketPath = companion.Client.SocketPath ?? ArduinoRouterClient.DefaultSocketPath;
                var version = companion.Info(BridgeProbeTimeout);

                _companion = companion;
                SetPinoutBridgeAvailable(true);
                Volatile.Write(ref _unavailableReason, null);
                Volatile.Write(ref _bridgeInitialized, true);
                Volatile.Write(ref _bridgeAvailable, true);
                Volatile.Write(ref _bridgeStatus, CreateAvailableBridgeStatus(version, socketPath));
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

    /// <summary>
    /// Sets whether the board pinout exposes Bridge-backed logical header pins.
    /// </summary>
    /// <param name="available">True when Bridge support is available; otherwise false.</param>
    protected abstract void SetPinoutBridgeAvailable(bool available);

    /// <summary>
    /// Creates the board-specific immutable Bridge status snapshot for an available companion.
    /// </summary>
    /// <param name="protocolVersion">The negotiated companion protocol version.</param>
    /// <param name="socketPath">The Arduino Router socket path used for probing.</param>
    /// <returns>The board-specific available status snapshot.</returns>
    protected abstract TBridgeStatus CreateAvailableBridgeStatus(string protocolVersion, string socketPath);

    /// <summary>
    /// Creates the board-specific immutable Bridge status snapshot for an unavailable companion.
    /// </summary>
    /// <param name="reason">A human-readable reason the Bridge is unavailable.</param>
    /// <param name="socketPath">The Arduino Router socket path used for probing.</param>
    /// <returns>The board-specific unavailable status snapshot.</returns>
    protected abstract TBridgeStatus CreateUnavailableBridgeStatus(string reason, string socketPath);

    /// <summary>
    /// Creates the board-specific exception used when an operation requires an initialized Bridge companion.
    /// </summary>
    /// <param name="operation">The operation that requires Bridge support.</param>
    /// <returns>The platform-specific exception describing why Bridge support is required.</returns>
    protected abstract PlatformNotSupportedException CreateBridgeUnavailableException(string operation);

    /// <summary>
    /// Gets the verified companion or throws when Bridge support requires initialization or is unavailable.
    /// </summary>
    /// <param name="operation">The operation that requires Bridge support.</param>
    /// <returns>The available companion wrapper.</returns>
    protected TCompanion RequireCompanion(string operation)
    {
        lock (_bridgeLock)
        {
            var companion = _companion;
            if (companion != null && Volatile.Read(ref _bridgeAvailable))
            {
                return companion;
            }
        }

        throw CreateBridgeUnavailableException(operation);
    }

    /// <summary>
    /// Formats a suffix describing a recorded Bridge unavailability reason, if any.
    /// </summary>
    /// <returns>A suffix beginning with a space when a reason is available; otherwise an empty string.</returns>
    protected string FormatBridgeUnavailableSuffix()
    {
        var initialized = Volatile.Read(ref _bridgeInitialized);
        var available = Volatile.Read(ref _bridgeAvailable);
        var reason = Volatile.Read(ref _unavailableReason);
        if (initialized && !available && !string.IsNullOrWhiteSpace(reason))
        {
            return $" Bridge status: {reason}";
        }

        return string.Empty;
    }

    private void SetBridgeUnavailable(string reason, string socketPath)
    {
        _companion = null;
        SetPinoutBridgeAvailable(false);
        Volatile.Write(ref _unavailableReason, reason);
        Volatile.Write(ref _bridgeInitialized, true);
        Volatile.Write(ref _bridgeAvailable, false);
        Volatile.Write(ref _bridgeStatus, CreateUnavailableBridgeStatus(reason, socketPath));
    }

    private string DescribeBridgeProbeFailure(Exception ex)
    {
        if (ex is BridgeRpcException rpc && rpc.IsMethodNotAvailable)
        {
            return
                $"The Arduino {BoardName} companion sketch protocol '{CompanionProtocolVersion}' is not registered on the Arduino Router " +
                $"(method '{rpc.Method ?? CompanionInfoMethod}' is not available). Deploy and start the companion sketch, then call " +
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
}
