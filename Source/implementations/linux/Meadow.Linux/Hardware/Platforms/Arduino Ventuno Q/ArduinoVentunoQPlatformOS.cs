using Meadow.Hardware;
using System.Linq;

namespace Meadow;

/// <summary>
/// Provides platform OS services for the Arduino VENTUNO Q Linux MPU.
/// </summary>
internal sealed class ArduinoVentunoQPlatformOS : LinuxPlatformOS
{
    /// <inheritdoc/>
    public override SerialPortName[] GetSerialPortNames()
    {
        return base.GetSerialPortNames()
            .Where(port => !ArduinoVentunoQ.IsReservedSerialPort(port.SystemName))
            .ToArray();
    }
}
