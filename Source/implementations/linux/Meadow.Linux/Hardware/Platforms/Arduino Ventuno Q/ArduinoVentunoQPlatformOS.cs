namespace Meadow;

/// <summary>
/// Provides platform OS services for the Arduino VENTUNO Q Linux MPU.
/// </summary>
internal sealed class ArduinoVentunoQPlatformOS : ArduinoPlatformOS
{
    /// <inheritdoc/>
    protected override bool IsReservedSerialPort(string? systemName)
    {
        return ArduinoVentunoQ.IsReservedSerialPort(systemName);
    }
}
