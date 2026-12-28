namespace Meadow;

/// <summary>
/// Describes whether Arduino Bridge / MCU companion support is initialized and available for an Arduino VENTUNO Q.
/// </summary>
/// <remarks>
/// <see cref="DeviceCapabilities"/> on the Arduino VENTUNO Q describes only the Linux MPU-owned resources
/// (Wi-Fi, storage, and Linux LED outputs). Arduino header pins, ADC, PWM, SPI, and I2C remain STM32H5F5
/// MCU-owned resources; this status reports whether the router socket and the Meadow companion sketch
/// (<c>meadow/ventunoq/v1</c>) are reachable. It never implies the Linux MPU directly owns those headers.
/// Instances are immutable snapshots; the owning platform replaces its published snapshot atomically when
/// Bridge availability changes.
/// </remarks>
public sealed class ArduinoVentunoQBridgeStatus
{
    internal ArduinoVentunoQBridgeStatus(
        ArduinoVentunoQBridgeState state,
        string? protocolVersion,
        string? socketPath,
        string? unavailableReason)
    {
        State = state;
        ProtocolVersion = protocolVersion;
        SocketPath = socketPath;
        UnavailableReason = unavailableReason;
    }

    /// <summary>
    /// Gets the current Bridge availability state.
    /// </summary>
    public ArduinoVentunoQBridgeState State { get; }

    /// <summary>
    /// Gets a value indicating whether Bridge initialization has been attempted.
    /// </summary>
    public bool IsInitialized => State != ArduinoVentunoQBridgeState.NotInitialized;

    /// <summary>
    /// Gets a value indicating whether the router socket and the companion sketch are both available.
    /// </summary>
    public bool IsAvailable => State == ArduinoVentunoQBridgeState.Available;

    /// <summary>
    /// Gets the negotiated companion protocol version (for example <c>meadow/ventunoq/v1</c>) when available.
    /// </summary>
    public string? ProtocolVersion { get; }

    /// <summary>
    /// Gets the configured Arduino Router Unix socket path, when Bridge probing is enabled.
    /// </summary>
    public string? SocketPath { get; }

    /// <summary>
    /// Gets a human-readable reason the Bridge is unavailable, or <c>null</c> when it is available or not yet probed.
    /// </summary>
    public string? UnavailableReason { get; }
}

/// <summary>
/// Represents the lifecycle/availability state of the Arduino VENTUNO Q Bridge connection.
/// </summary>
public enum ArduinoVentunoQBridgeState
{
    /// <summary>
    /// Bridge probing has not been attempted (for example on the test-only uninitialized constructor or before <c>Initialize</c>).
    /// </summary>
    NotInitialized = 0,

    /// <summary>
    /// Bridge probing failed or the router socket / companion sketch is not reachable.
    /// </summary>
    Unavailable = 1,

    /// <summary>
    /// The router socket and Meadow companion sketch are reachable and initialized.
    /// </summary>
    Available = 2,
}
