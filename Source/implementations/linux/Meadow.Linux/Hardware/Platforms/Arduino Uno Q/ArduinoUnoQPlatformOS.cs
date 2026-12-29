namespace Meadow;

/// <summary>
/// Provides platform OS services for the Arduino UNO Q Linux MPU.
/// </summary>
internal sealed class ArduinoUnoQPlatformOS : ArduinoPlatformOS
{
    /// <inheritdoc/>
    protected override bool IsReservedSerialPort(string? systemName)
    {
        return ArduinoUnoQ.IsReservedSerialPort(systemName);
    }
}
